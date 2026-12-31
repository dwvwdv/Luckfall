using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>一段排好的示範：場地、誰站在哪裡、什麼時候按什麼。不依賴 Godot。</summary>
/// <param name="Starts">每個人站在第幾格寬、哪一列地板上；第一個是示範的人。</param>
/// <param name="Words">第幾 tick 開始換成哪句說明。</param>
public sealed record Demo(string Name, string Title, (float X, int Floor)[] Starts, Demo.Press[] Presses, (int From, string Text)[] Words, int Length)
{
    /// <param name="From">從第幾 tick 開始按。</param>
    /// <param name="Who">0 是示範的人，其他是對手，<see cref="Shadow"/> 是示範的人放出來的分身。</param>
    public readonly record struct Press(int From, int Ticks, int Who, Buttons Keys);

    private const int Wide = 25, Floor = 13;
    private const int Shadow = -1;
    private const Buttons Toss = Buttons.Up | Buttons.Bomb;

    public Profession Job { get; init; } = Profession.Commoner;
    public Trick Trick { get; init; }
    /// <summary>演到第幾 tick 再給一次特殊爆竹；0 為不給。</summary>
    public int Refill { get; init; }
    /// <summary>演到這幾個 tick 時技能提早冷卻好，才來得及演別種用法。</summary>
    public int[] Ready { get; init; } = [];
    /// <summary>場地的樣子借用哪一張。</summary>
    public ArenaMap Look { get; init; } = Maps.Courtyard;
    /// <summary>在空場地上畫的東西：從第幾欄、第幾列開始，多寬多高，哪一種圖塊。</summary>
    public (int X, int Y, int W, int H, char Tile)[] Pieces { get; init; } = [(4, 8, 4, 1, '='), (17, 8, 4, 1, '=')];
    /// <summary>開演前先空跑幾 tick，間歇泉才不用等太久。</summary>
    public int Skip { get; init; }

    /// <summary>剛好填滿示範畫面的場地。</summary>
    public ArenaMap Map()
    {
        char[][] cells = [.. Enumerable.Range(0, Floor + 1).Select(y => (y == Floor ? new string('#', Wide) : $"#{new string('.', Wide - 2)}#").ToCharArray())];
        foreach (var (x, y, w, h, tile) in Pieces)
            for (int j = y; j < y + h; j++)
                cells[j].AsSpan(x, w).Fill(tile);
        // 模擬一定要有出生點與氣運點；開演時大家會站到指定的位置，自然氣運也不會出現
        (cells[0][1], cells[0][2]) = ('P', 'L');
        return new("示範", [.. cells.Select(r => new string(r))], Look);
    }

    public MatchSim Begin()
    {
        // 不要讓自然氣運與福袋來搶戲
        var quiet = new MatchConfig { CountdownTicks = 1, NaturalFirstDelayTicks = 9999, BagFirstDelayTicks = 9999 };
        int people = Starts.Length;
        var sim = new MatchSim(Map(), ["你", .. Enumerable.Range(1, people - 1).Select(i => people == 2 ? "對手" : $"對手{i}")], 3, quiet,
            [Job, .. Enumerable.Repeat(Profession.Commoner, people - 1)]);
        for (int i = 0; i <= Skip; i++) sim.Step([]);
        for (int i = 0; i < people; i++)
        {
            ref MotionState at = ref sim.Players[i].Motion;
            (at.Pos, at.Vel, at.OnGround) = (new(Starts[i].X * ArenaMap.TileSize, Starts[i].Floor * ArenaMap.TileSize), Vec2.Zero, true);
            at.Facing = (sbyte)(i == 0 ? 1 : -1);
        }
        sim.Players[0].Trick = Trick;
        return sim;
    }

    /// <summary>從頭演一遍，人、分身與爆竹到過的範圍；畫面據此拉近，動作才看得清楚。</summary>
    public (Vec2 Min, Vec2 Max) Area()
    {
        MatchSim sim = Begin();
        float left = float.MaxValue, top = float.MaxValue, right = 0, bottom = 0;
        void Cover(Vec2 at, float around) => (left, top, right, bottom) =
            (MathF.Min(left, at.X - around), MathF.Min(top, at.Y - around), MathF.Max(right, at.X + around), MathF.Max(bottom, at.Y + around));
        for (int tick = 0; tick < Length; tick++)
        {
            Step(sim, tick);
            // 頭上還有名字與跳出來的字
            foreach (PlayerState p in sim.Players) { Cover(p.Motion.Pos, 14); Cover(p.Motion.Pos - new Vec2(0, 60), 14); }
            foreach (DecoyState d in sim.Decoys) Cover(d.Body.Motion.Pos, 14);
            foreach (BombState b in sim.Bombs) Cover(b.Body.Pos, 14);
        }
        return (new(left, top), new(right, bottom));
    }

    /// <summary>示範的人會用到哪些操作，照出現的順序；往上加爆竹算成一種「拋」。</summary>
    public IReadOnlyList<Buttons> Uses => [.. Presses.Where(p => p.Who == 0).OrderBy(p => p.From).SelectMany(Parts).Distinct()];

    /// <summary>這一刻正按著什麼；點一下的動作多亮一會，才看得清楚。</summary>
    public bool Holding(Buttons what, int tick) =>
        Presses.Any(p => p.Who == 0 && tick >= p.From && tick < p.From + Math.Max(p.Ticks, 12) && Parts(p).Contains(what));

    private static IEnumerable<Buttons> Parts(Press p)
    {
        if (p.Keys == Toss) return [Toss];
        return new[] { Buttons.Left, Buttons.Right, Buttons.Down, Buttons.Jump, Buttons.Bomb, Buttons.Skill }.Where(b => p.Keys.HasFlag(b));
    }

    /// <param name="manual">練習模式時玩家實際送出的按鍵；為 null 時照原劇本播放。</param>
    /// <param name="puppeteer">練習模式中控制皮影師分身走位的電腦；省略時分身原地不動。</param>
    public void Step(MatchSim sim, int tick, Buttons? manual = null, Puppeteer? puppeteer = null)
    {
        if (manual is not { } player)
        {
            if (Refill > 0 && tick == Refill) sim.Players[0].Trick = Trick;
            if (Ready.Contains(tick)) sim.Players[0].Motion.SkillCooldown = 0;
            var keys = new Buttons[Starts.Length];
            var shadow = Buttons.None;
            foreach (Press p in Presses)
                if (tick < p.From || tick >= p.From + p.Ticks) continue;
                else if (p.Who == Shadow) shadow |= p.Keys;
                else keys[p.Who] |= p.Keys;
            foreach (DecoyState d in sim.Decoys) d.Input = shadow;
            sim.Step(keys);
            return;
        }
        int at = Length > 0 ? tick % Length : 0;
        // 對手劇本照原位設計：每一輪開始只把對手歸位並清掉暈眩，不動玩家自己
        if (tick > 0 && at == 0) ResetFoes(sim);
        if (Trick != Trick.None && sim.Players[0].Trick == Trick.None && sim.Players[0].ActiveBombs == 0)
            sim.Players[0].Trick = Trick;
        KeepDecoyLuck(sim.Players[0]);
        var live = new Buttons[Starts.Length];
        live[0] = player;
        foreach (Press p in Presses)
            if (p.Who > 0 && at >= p.From && at < p.From + p.Ticks) live[p.Who] |= p.Keys;
        if (puppeteer != null) puppeteer.Drive(sim);
        else foreach (DecoyState d in sim.Decoys) d.Input = Buttons.None;
        sim.Step(live);
        KeepDecoyLuck(sim.Players[0]);
    }

    private void ResetFoes(MatchSim sim)
    {
        for (int i = 1; i < Starts.Length; i++)
        {
            PlayerState foe = sim.Players[i];
            ref MotionState m = ref foe.Motion;
            Vec2 home = new(Starts[i].X * ArenaMap.TileSize, Starts[i].Floor * ArenaMap.TileSize);
            // 木匠可能剛好把牆立在對手的位置上，歸位會卡進牆裡，這一輪就留在原地
            if (PlayerMotion.Fits(home, sim.Ground)) (m.Pos, m.Vel, m.OnGround) = (home, Vec2.Zero, true);
            m.Facing = -1;
            (m.Stun, m.Roll, m.Coyote, m.JumpBuffer, m.DropThrough, m.SkillCooldown, m.SkillBuffer, m.Slow, m.Prev) = (0, 0, 0, 0, 0, 0, 0, 0, Buttons.None);
            (foe.Protect, foe.Ward, foe.BombCooldown, foe.BombBuffer, foe.BombInput) = (0, 0, 0, 0, Buttons.None);
            if (foe.Luck < 50) foe.Luck = sim.Config.StartingLuck;
        }
    }

    private static void KeepDecoyLuck(PlayerState me)
    {
        if (me.Profession == Profession.ShadowPuppeteer && me.Luck < Professions.DecoyCost) me.Luck = Professions.DecoyCost;
    }

    private static Demo Skill(Profession p, (float, int)[] starts, Press[] presses, (int, string)[] words, int length) =>
        new(p.Info().Name, $"{p.Info().Name}・{p.Info().Skill}", starts, presses, words, length) { Job = p };

    private static Demo Of(Profession p) => p switch
    {
        Profession.TalismanAdept => Skill(p, [(5, Floor), (10, Floor), (13, Floor)],
            [new(15, 2, 0, Toss), new(35, 2, 0, Toss), new(56, 2, 0, Buttons.Skill)],
            [(0, "先拋出幾顆爆竹"), (50, "按技能：不必等引信，馬上一起爆")], 150),
        Profession.FormationMaster => Skill(p, [(5, Floor), (13, Floor), (19, Floor)],
            [new(10, 2, 0, Toss), new(66, 24, 0, Buttons.Right), new(92, 2, 0, Buttons.Skill), new(100, 60, 2, Buttons.Left)],
            [(0, "先把對手的氣運炸出來"), (84, "按技能：布陣把地上的氣運吸過來，對手走進來會變慢")], 230),
        Profession.FortuneTeller => Skill(p, [(8, Floor), (13, Floor)],
            [new(10, 14, 1, Buttons.Left), new(26, 2, 1, Buttons.Bomb), new(30, 40, 1, Buttons.Right), new(66, 2, 0, Buttons.Skill)],
            [(0, "對手在旁邊放了爆竹"), (56, "快爆的時候按技能：擋下這一炸，氣運一點都不掉")], 150),
        Profession.Commoner => Skill(p, [(8, Floor), (13, Floor)],
            [new(10, 14, 1, Buttons.Left), new(26, 2, 1, Buttons.Bomb), new(30, 36, 1, Buttons.Right), new(54, 23, 0, Buttons.Left), new(56, 2, 0, Buttons.Skill)],
            [(0, "對手在旁邊放了爆竹"), (50, "按技能：往前翻滾，一下就離開爆炸範圍")], 140),
        Profession.ShadowPuppeteer => Skill(p, [(8, Floor), (19, Floor)],
            [new(25, 2, 0, Buttons.Skill), new(32, 16, 0, Buttons.Left), new(32, 18, Shadow, Buttons.Right), new(50, 2, 1, Toss)],
            [(0, "按技能：花 2 氣運放出分身，對手看不出哪個是真的"), (66, "對手的爆竹炸到分身，它散掉，你沒事")], 170),
        Profession.NightWatchman => Skill(p, [(6, Floor), (15, Floor)],
            [new(20, 36, 0, Buttons.Right), new(58, 2, 0, Buttons.Bomb), new(84, 2, 0, Buttons.Skill)],
            [(0, "淡淡的影子是三秒前的自己"), (20, "衝到對手身邊放下爆竹"), (76, "按技能：一下就回到影子那裡，炸不到自己")], 170),
        Profession.GuWitch => Skill(p, [(9, Floor), (19, Floor)],
            [new(15, 2, 0, Buttons.Skill), new(24, 28, 0, Buttons.Left), new(50, 46, 1, Buttons.Left), new(88, 2, 0, Buttons.Right), new(92, 2, 0, Toss)],
            [(0, "按技能：埋下蠱罐，養好後對手走近才看得到"), (74, "踩到的人三秒走不快，這時最好炸")], 190),
        Profession.Carpenter => Skill(p, [(9, Floor), (15, Floor)],
            [new(15, 2, 0, Buttons.Skill), new(30, 20, 1, Buttons.Left), new(54, 2, 1, Buttons.Bomb), new(58, 24, 1, Buttons.Right),
                new(144, 14, 0, Buttons.Jump), new(154, 2, 0, Buttons.Skill), new(200, 18, 0, Buttons.Left | Buttons.Jump), new(262, 3, 0, Buttons.Down | Buttons.Skill)],
            [(0, "按技能：在身前立一面木牆"), (54, "牆擋得住人，也擋得住一次爆炸"), (138, "跳到半空再按技能：腳下搭出一座台子"), (238, "站在平台上按住下再按技能：把腳下拆開")], 320) with { Ready = [140, 240] },
        _ => throw new ArgumentOutOfRangeException(nameof(p)),
    };

    /// <summary>看示範那一頁的分頁，順序即顯示順序。</summary>
    public static readonly (string Name, Demo[] Demos)[] Chapters =
    [
        ("職業", [.. Enum.GetValues<Profession>().Select(Of)]),
        ("福袋",
        [
            new("大爆竹", "福袋・大爆竹", [(8, Floor), (4, Floor), (13, Floor)],
                [new(20, 2, 0, Buttons.Bomb), new(26, 60, 0, Buttons.Right | Buttons.Jump)],
                [(0, "撿到福袋，下一顆換成大爆竹"), (24, "炸得特別遠，放下就快跑")], 150) { Trick = Trick.Big },
            new("沖天炮", "福袋・沖天炮", [(5, Floor), (19, Floor), (5, 6)],
                [new(25, 2, 0, Buttons.Bomb), new(110, 2, 0, Toss)],
                [(0, "放下：筆直往前射，碰到人就爆"), (88, "拋出：往上射，打樓上的人")], 190) { Trick = Trick.Rocket, Refill = 80, Pieces = [(3, 6, 5, 1, '=')] },
            new("連珠炮", "福袋・連珠炮", [(12, Floor), (6, Floor), (18, Floor)],
                [new(20, 2, 0, Buttons.Bomb), new(30, 13, 0, Buttons.Right)],
                [(0, "一次撒出三顆：左邊、上面、右邊"), (40, "上面那顆會掉回來，記得離開")], 150) { Trick = Trick.Scatter },
        ]),
        ("機關",
        [
            new("大鼓", "機關・大鼓", [(4, Floor)], [new(15, 60, 0, Buttons.Right)],
                [(0, "踩上去就彈到樓上，布棚、染缸、竹床也一樣")], 120) { Pieces = [(9, Floor, 3, 1, 'O'), (13, 6, 7, 1, '=')] },
            new("氣流", "機關・氣流", [(5, Floor)], [new(15, 27, 0, Buttons.Right), new(50, 50, 0, Buttons.Jump), new(68, 24, 0, Buttons.Right)],
                [(0, "站進氣流裡"), (46, "按住跳躍，乘著風上樓")], 140) { Pieces = [(11, 1, 3, 12, '^'), (14, 4, 7, 1, '=')] },
            new("間歇泉", "機關・間歇泉", [(5, Floor)], [new(15, 25, 0, Buttons.Right), new(94, 24, 0, Buttons.Right)],
                [(0, "泉水冒泡，就是快噴了"), (76, "站在上面會被沖上樓")], 160) { Look = Maps.HotSpring, Skip = 100, Pieces = [(11, 2, 2, 11, '!'), (13, 4, 7, 1, '=')] },
            new("滾貨道", "機關・滾貨道", [(3, Floor), (14, Floor)], [new(12, 2, 0, Toss), new(75, 14, 0, Buttons.Right)],
                [(0, "把爆竹拋上去，它會自己滾到對手腳邊"), (72, "人站上去也會被帶著走")], 190) { Look = Maps.Teahouse, Pieces = [(5, Floor, 8, 1, '>')] },
            new("冰面", "機關・冰面", [(3, Floor)], [new(15, 35, 0, Buttons.Right), new(100, 35, 0, Buttons.Left)],
                [(0, "跑起來再放開，煞不住會往前滑"), (92, "想停在一個地方，要提早放開")], 190) { Look = Maps.FrozenRiver, Pieces = [(5, Floor, 15, 1, '~')] },
            new("橫風", "機關・橫風", [(4, Floor), (16, Floor)], [new(15, 2, 0, Toss)],
                [(0, "順著風拋，爆竹飛得更遠"), (40, "不動也會被風推著走")], 130) { Look = Maps.Beacon, Pieces = [(1, 4, 23, 9, '}')] },
            new("水裡", "機關・水裡", [(4, Floor)], [new(15, 100, 0, Buttons.Right), new(30, 25, 0, Buttons.Jump), new(85, 25, 0, Buttons.Jump)],
                [(0, "水裡走得慢，但跳得比較高")], 150) { Look = Maps.Ferry, Pieces = [(1, 4, 23, 9, 'w')] },
            new("洞口", "機關・洞口", [(5, Floor)], [new(20, 40, 0, Buttons.Left)],
                [(0, "走進牆上的洞口"), (38, "會從場地另一邊的洞口出來")], 110) { Look = Maps.Grotto, Pieces = [(0, 10, 1, 3, '@'), (24, 10, 1, 3, '@')] },
            new("屏風", "機關・屏風", [(10, Floor), (15, Floor)], [new(10, 10, 1, Buttons.Left), new(22, 2, 1, Buttons.Bomb), new(26, 45, 1, Buttons.Right)],
                [(0, "站在屏風後面，擋得住爆炸"), (76, "炸到會倒下，過一陣子才立回來")], 160) { Look = Maps.Teahouse, Pieces = [(11, 10, 1, 3, '|')] },
            new("雲台", "機關・雲台", [(9, 9), (13, 9)], [new(55, 12, 0, Buttons.Jump)],
                [(0, "雲台過一陣子就散開，上下兩層輪流"), (40, "雲在發抖就快跳走，樓上那朵正好聚起來"), (86, "來不及走，就會掉下去")], 165)
                { Look = Maps.CloudSea, Skip = 80, Pieces = [(6, 9, 10, 1, '*'), (6, 5, 10, 1, '*')] },
        ]),
    ];
}
