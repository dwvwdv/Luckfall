using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>
/// 對局特效：由快照與事件產生，不影響規則。圖格由 tools/make_fx.py 產生。
/// 所有位置都取整到世界像素，2 倍縮放下才會和場景的像素對齊。
/// </summary>
public sealed class Effects
{
    private const int BlastFrames = 8, BlastFireFrames = 3, PuffFrames = 6, PulseFrames = 6, TaijiFrames = 16, WardFrames = 9, WardLoop = 4;
    /// <summary>同時存在的碎屑上限，超過時先丟最舊的。</summary>
    private const int MaxBits = 180;
    /// <summary>離自己超過這個距離就在畫面外，不必產生碎屑。</summary>
    private const float Nearby = 420;
    /// <summary>別人之間的傷害數字只顯示這個距離內的。</summary>
    private const float OthersRange = 230;
    /// <summary>同一人在這段時間內再受擊，數字累加而不另開一個。</summary>
    private const float MergeWindow = .6f;
    /// <summary>相隔不到這麼久的命中算同一串。</summary>
    private const float ChainWindow = .7f;
    /// <summary>一串炸到兩人、三人、四人以上的喝采。</summary>
    private static readonly string[] Praises = ["一石二鳥！", "三陽開泰！", "滿堂紅！"];

    private static readonly Texture2D Blast = Load("blast"), Reach = Load("reach"), BigReach = Load("reach_big"), Zone = Load("zone"), Taiji = Load("taiji"),
        Ward = Load("ward"), Puff = Load("puff"), Pulse = Load("pulse"), Talisman = Load("talisman"), Spark = Load("spark"),
        Star = Load("star"), Crown = Load("crown"), Foot = Load("foot"), Badge = Load("badge"), Gu = Load("gu");
    private static readonly Color LossColor = Palette.Cinnabar, DealtColor = new("c25a14"), GainColor = new("a86a00");

    private enum BitKind { Paper, Spark, Dust, Talisman, Bubble, Flourish }

    private sealed class Bit
    {
        public required BitKind Kind;
        public required Vector2 Pos, Vel;
        public required float Life;
        public required Color Color;
        public float Age, Seed;
        /// <summary><see cref="Client.Flourish"/> 的第幾格。</summary>
        public int Frame;
    }

    private sealed class Clip
    {
        public required Texture2D Sheet;
        public required int First, Count, Frames;
        public required Vector2 Pos;
        public required float Life;
        public bool Flip, Above;
        public float Age;
    }

    private sealed class Number
    {
        public required int PlayerId, Size;
        public required Vector2 Pos;
        public required Color Color;
        public required float Life;
        public string? Text;
        public int Amount;
        public float Age;
        public string Shown => Text ?? (Amount > 0 ? $"+{Amount}" : $"{Amount}");
    }

    /// <summary>一名玩家接連炸到的人，相隔太久就重新算。</summary>
    private sealed class Chain
    {
        public readonly HashSet<int> Victims = [];
        public float Last = float.MinValue;
        public Number? Praise;
    }

    private readonly record struct Ghost(PlayerView Player, float Rolled, float Born);

    /// <summary>大爆竹或連炸命中多人時的擴散震波環。</summary>
    private sealed class Shock
    {
        public Vector2 Pos;
        public float MaxRadius, Age, Life;
        public Color Color;
    }

    /// <summary>剛被撿走的東西，跳一下再收進那個人懷裡。</summary>
    private readonly record struct Grab(Art.Item? Item, Vector2 From, int Owner, float Born);
    private const float GrabSeconds = .18f;

    private readonly List<Grab> _grabs = [];
    private readonly List<Bit> _bits = [];
    private readonly List<Clip> _clips = [];
    private readonly List<Number> _numbers = [];
    private readonly List<Ghost> _ghosts = [];
    private readonly List<Shock> _shocks = [];
    private readonly Dictionary<int, float> _rolls = [];
    private readonly Dictionary<int, Chain> _chains = [];
    private float _time;

    /// <summary>自己被炸時寫出是誰炸的；展示與重播裡沒有「自己」，不寫。</summary>
    public bool NameCulprit { get; set; } = true;
    /// <summary>這個位置在不在水裡；水裡沒有煙與灰塵，改冒氣泡。</summary>
    public Func<Vector2, bool> Wet { get; set; } = _ => false;
    /// <summary>這個人戴著的稱號，決定他的爆竹炸出什麼花樣。</summary>
    public Func<int, string> TitleOf { get; set; } = _ => "";
    /// <summary>花樣飛出去多快停住；初速除以它就是飛多遠。</summary>
    private const float FlourishDrag = 8, BloomReach = 64;
    /// <summary>水裡的人平均每個 tick 吐泡的機會，約兩秒一次。</summary>
    private const float Breath = 1f / 60;

    /// <summary>畫面震動幅度（世界像素）。</summary>
    public float Shake { get; private set; }

    private static Texture2D Load(string name) => GD.Load<Texture2D>($"res://assets/fx/{name}.png");

    /// <summary>幾個人看著這個畫面；不只一個時，編號從 0 起都是。</summary>
    public int[] Us { private get; set; } = [];
    private bool Ours(int id, int localId) => id == localId || Us.Contains(id);
    /// <summary>正在看全場，離得再遠的也要畫。</summary>
    public bool Everywhere { private get; set; }

    /// <summary>坐在這台電腦前的人離那裡多遠；多人同機時算最近的那個。</summary>
    private float Far(Vector2 at, MatchSnapshot now, int localId)
    {
        float far = at.DistanceTo(V(now.Players[localId].Pos));
        foreach (int i in Us) far = Mathf.Min(far, at.DistanceTo(V(now.Players[i].Pos)));
        return far;
    }

    /// <summary>同一刻炸到的人相隔多遠以上就算不同處：比大爆竹炸得到的範圍（半徑 80）的直徑再寬一點。</summary>
    private const float ShockApart = 170;

    public void Advance(MatchSnapshot prev, MatchSnapshot now, IReadOnlyList<GameEvent> events, int localId)
    {
        ChainGrew = 0;
        foreach (GameEvent e in events) Spawn(e, now, localId);
        foreach (GameEvent e in events)
            if (e.Kind == EventKind.PlayerHit && e.OtherId >= 0 && e.OtherId != e.PlayerId) Extend(e, now, localId);
        if (MatchView.ShakeOn)
            foreach (IGrouping<int, GameEvent> multi in events.Where(e => e.Kind == EventKind.PlayerHit && e.OtherId >= 0 && e.OtherId != e.PlayerId).GroupBy(e => e.OtherId))
            {
                // 同一個人同一刻在兩頭各炸到人（催符一起引爆）時是兩處，各算各的，不能把圈畫在兩處中間沒東西的地方
                var spots = new List<List<Vector2>>();
                foreach (GameEvent h in multi)
                {
                    Vector2 at = V(h.Pos);
                    if (spots.FirstOrDefault(c => c[0].DistanceTo(at) < ShockApart) is { } near) near.Add(at);
                    else spots.Add([at]);
                }
                foreach (List<Vector2> hits in spots.Where(c => c.Count >= 2))
                {
                    Vector2 center = hits.Aggregate(Vector2.Zero, (sum, h) => sum + h) / hits.Count;
                    if (Everywhere || Far(center, now, localId) < Nearby)
                        _shocks.Add(new() { Pos = center, MaxRadius = 62f, Life = .30f, Color = Palette.Cinnabar.Lerp(Palette.Gold, .5f) });
                }
            }
        for (int i = 0; i < now.Players.Length; i++)
        {
            PlayerView p = now.Players[i];
            Vector2 feet = V(p.Pos);
            if (!Everywhere && Far(feet, now, localId) > Nearby) continue;
            Vector2 mouth = feet - new Vector2(-p.Facing * 5, PlayerMotion.Height - 6);
            if (GD.Randf() < Breath && Wet(mouth)) Bubbles(mouth, 2, 8);
            if (p.Rolling)
            {
                if (!prev.Players[i].Rolling) _rolls[p.Id] = _time;
                _ghosts.Add(new(p, RollTime(p.Id), _time));
                if (p.OnGround) Dust(feet, -p.Facing * 40);
            }
            if (!prev.Players[i].OnGround && p.OnGround && Hard(feet, prev.Players[i].Vel.Y)) Land(feet);
        }
        // 分身也要吐泡、揚塵，不然看腳邊就知道是假的
        foreach (DecoyView d in now.Decoys)
        {
            Vector2 feet = V(d.Pos), mouth = feet - new Vector2(-d.Facing * 5, PlayerMotion.Height - 6);
            if (!Everywhere && Far(feet, now, localId) > Nearby) continue;
            if (GD.Randf() < Breath && Wet(mouth)) Bubbles(mouth, 2, 8);
            if (d.OnGround && Array.Find(prev.Decoys, o => o.Id == d.Id) is { Id: > 0, OnGround: false } was && Hard(feet, was.Vel.Y)) Land(feet);
        }
    }

    /// <summary>落地夠重才揚塵。水裡最快只落到 <see cref="PlayerMotion.WaterFall"/>，門檻要跟著低，不然水底落地永遠沒有氣泡。</summary>
    private bool Hard(Vector2 feet, float fall) => fall >= (Wet(feet + new Vector2(0, -4)) ? PlayerMotion.WaterFall * .9f : 150);

    private void Land(Vector2 feet)
    {
        Dust(feet + new Vector2(-4, 0), -34);
        Dust(feet + new Vector2(4, 0), 34);
    }

    /// <summary>皮影師的紙屑：靛藍的袍子與琥珀色的皮影。</summary>
    private static readonly Color Robe = new("585baa"), Amber = new("e08a2c");

    /// <summary>蠱罐的紫釉與蠱蟲的螢光綠、木匠的木色與刨花。</summary>
    private static readonly Color Venom = new("8f4fc0"), Glaze = new("6a2f7a"), Glow = new("7cc04c"), Soil = new("9c8e70"), Timber = new("a86a38"), Shaving = new("e0a868");

    /// <summary>更夫沿著剛走過的路一格一格倒退，最後在原地亮一圈。</summary>
    /// <param name="trail">走過的地方，最舊的在前面。</param>
    public void Rewind(IReadOnlyList<PlayerView> trail, PlayerView home)
    {
        const int Every = 5;
        const float Seconds = .2f;
        for (int i = trail.Count - 1; i >= 0; i -= Every) _ghosts.Add(new(trail[i], 0, _time + Seconds * (1 - (float)i / trail.Count)));
        Vector2 body = V(home.Pos) - new Vector2(0, PlayerMotion.Height / 2);
        _clips.Add(new() { Sheet = Pulse, First = 0, Count = PulseFrames, Frames = PulseFrames, Pos = body, Life = .45f });
        for (int i = 0; i < 10; i++) Scatter(BitKind.Spark, body, 130, .45f, i % 2 == 0 ? Palette.Gold : Colors.White);
    }

    /// <summary>一陣輕煙加上幾片皮影碎片，分身出現與散掉時都用。</summary>
    private void Vanish(Vector2 at, int scraps)
    {
        if (Wet(at)) Bubbles(at, 12, 90);
        else for (int i = 0; i < 9; i++) Scatter(BitKind.Dust, at + new Vector2(0, (i % 3 - 1) * 7), 75, .6f, Palette.Paper);
        for (int i = 0; i < scraps; i++) Scatter(BitKind.Paper, at, 130, 1, i % 2 == 0 ? Robe : Amber);
    }

    /// <summary>自己這一串剛剛又多炸到一人時，累計的人數；沒有就是 0。</summary>
    public int ChainGrew { get; private set; }
    /// <summary>那一串是誰炸的；平常就是自己。</summary>
    public int ChainOwner { get; private set; }

    public static string Praise(int victims) => Praises[Math.Min(victims, Praises.Length + 1) - 2];

    /// <summary>短時間內炸到兩人以上就喝采；催符接連引爆好幾顆也算同一串。</summary>
    private void Extend(GameEvent e, MatchSnapshot now, int localId)
    {
        if (!_chains.TryGetValue(e.OtherId, out Chain? chain)) _chains[e.OtherId] = chain = new();
        if (_time - chain.Last > ChainWindow) { chain.Victims.Clear(); chain.Praise = null; }
        chain.Last = _time;
        if (!chain.Victims.Add(e.PlayerId) || chain.Victims.Count < 2) return;
        // 自己的由 Hud 用大字顯示；頭上那一塊這時擠滿傷害數字，站在角落還會被牌子蓋住
        if (Ours(e.OtherId, localId)) { (ChainGrew, ChainOwner) = (chain.Victims.Count, e.OtherId); return; }
        string text = Praise(chain.Victims.Count);
        if (chain.Praise is { } open) { (open.Text, open.Age) = (text, 0); return; }
        Vector2 at = V(e.Pos) + new Vector2(0, -44);
        if (Far(at, now, localId) > OthersRange) return;
        chain.Praise = new() { PlayerId = -1, Pos = Free(at, 12, text), Size = 12, Color = Palette.Players[e.OtherId], Life = 1, Text = text };
        _numbers.Add(chain.Praise);
    }

    /// <summary>這名玩家這次翻滾已經滾了幾秒。</summary>
    public float RollTime(int id) => _time - _rolls.GetValueOrDefault(id, _time);

    /// <summary>踩上大鼓彈起的一圈鼓波。</summary>
    public void Drum(Vector2 at)
    {
        _clips.Add(new() { Sheet = Pulse, First = 0, Count = PulseFrames, Frames = PulseFrames, Pos = at, Life = .3f });
        for (int i = 0; i < 6; i++) Scatter(BitKind.Spark, at, 110, .35f, Palette.Gold);
    }

    /// <summary>乘著上升氣流，腳下帶起往下甩的風絲；每個 tick 補一點。水裡是氣泡。</summary>
    public void Lift(Vector2 feet)
    {
        if (Wet(feet)) { Bubbles(feet, 1, 30); return; }
        for (int i = 0; i < 2; i++)
            Add(new()
            {
                Kind = BitKind.Spark, Pos = feet + new Vector2((GD.Randf() - .5f) * 18, 2), Vel = new((GD.Randf() - .5f) * 50, 40 + GD.Randf() * 60),
                Life = .25f + GD.Randf() * .2f, Color = GD.Randf() < .5f ? Palette.Jade : Colors.White, Seed = GD.Randf(),
            });
    }

    /// <summary>冰上打滑，鞋邊往前濺起冰屑；每個 tick 補一點。</summary>
    public void Skid(Vector2 feet, float speed)
    {
        for (int i = 0; i < 3; i++)
            Add(new()
            {
                Kind = BitKind.Spark, Pos = feet + new Vector2(Mathf.Sign(speed) * (8 + GD.Randf() * 5), -2),
                Vel = new(speed * (.9f + GD.Randf() * .8f), -40 - GD.Randf() * 80), Life = .4f + GD.Randf() * .2f,
                Color = GD.Randf() < .7f ? Shard : Colors.White, Seed = GD.Randf(),
            });
    }

    /// <summary>雨天踩過濕地濺起水珠，雪天踢起雪粉；落地時往兩邊散開，跑的時候每個 tick 補一點。</summary>
    public void Tread(Vector2 feet, float speed, bool snow, bool landed)
    {
        if (!landed && GD.Randf() > .35f) return;
        for (int i = 0; i < (landed ? 10 : 2); i++)
        {
            float side = landed ? GD.Randf() * 2 - 1 : -Mathf.Sign(speed) * GD.Randf();
            Add(new()
            {
                Kind = BitKind.Spark, Pos = feet + new Vector2(side * 6, -1), Vel = new(side * (landed ? 90 : 60), -(snow ? 35 : 50) - GD.Randf() * (landed ? 70 : 45)),
                Life = .25f + GD.Randf() * .2f, Color = snow ? Colors.White : GD.Randf() < .5f ? WaterView.Water : WaterView.Foam, Seed = GD.Randf(),
            });
        }
    }

    /// <summary>爆炸把地上的雪或冰屑往外掀。</summary>
    /// <param name="spots">被掀起的每一格地面。</param>
    public void Kick(Vector2 from, List<Vector2> spots, bool snow)
    {
        foreach (Vector2 spot in spots)
            for (int i = 0; i < (snow ? 4 : 2); i++)
            {
                float side = Mathf.Clamp((spot.X - from.X) / 30, -1, 1) + GD.Randf() * .6f - .3f;
                Add(new()
                {
                    Kind = BitKind.Spark, Pos = spot + new Vector2(GD.Randf() * 14 - 7, -1), Vel = new(side * 90, -70 - GD.Randf() * 90),
                    Life = .6f + GD.Randf() * .4f, Color = snow || i > 0 ? Colors.White : Shard, Seed = GD.Randf(),
                });
            }
    }

    /// <summary>雪地很亮，冰屑要深一點才看得到。</summary>
    private static readonly Color Shard = new("2f78a4");

    /// <summary>有人走過密道：進去的洞口捲起塵土，出來的洞口多一圈金光，兩邊的人都看得到他從哪裡到了哪裡。</summary>
    public void Slip(Vector2 from, Vector2 to)
    {
        // 洞口在兩側牆上，塵土都往場內噴
        float inward = Mathf.Sign(from.X - to.X);
        foreach (var (feet, side) in ((Vector2, float)[])[(from, -inward), (to, inward)])
            for (int i = 0; i < 4; i++) Dust(feet - new Vector2(0, i * 7), side * (30 + i * 25));
        Vector2 body = to - new Vector2(0, PlayerMotion.Height / 2);
        _clips.Add(new() { Sheet = Pulse, First = 0, Count = PulseFrames, Frames = PulseFrames, Pos = body, Life = .35f });
        for (int i = 0; i < 8; i++) Scatter(BitKind.Spark, body, 130, .4f, Palette.Gold);
    }

    /// <summary>沖天炮飛過留下的煙，每個 tick 補一段。</summary>
    public void Smoke(Vector2 at, Vector2 heading)
    {
        if (Wet(at)) { Bubbles(at - heading * 14, 2, 20); return; }
        for (int i = 0; i < 2; i++)
            Add(new()
            {
                Kind = BitKind.Dust, Pos = at - heading * (14 + i * 5), Vel = -heading * 30 + new Vector2(GD.Randf() - .5f, GD.Randf() - .5f) * 40,
                Life = .35f + GD.Randf() * .25f, Color = Palette.Paper, Seed = GD.Randf(),
            });
    }

    /// <summary>福袋爆竹出手的那一下，金光一閃。</summary>
    public void Fling(Vector2 at)
    {
        _clips.Add(new() { Sheet = Pulse, First = 0, Count = PulseFrames, Frames = PulseFrames, Pos = at, Life = .3f });
        for (int i = 0; i < 8; i++) Scatter(BitKind.Spark, at, 150, .4f, Palette.Gold);
    }

    /// <summary>連珠炮飛在空中時拖著火星，三道弧線看得出落在哪裡。</summary>
    public void Trail(Vector2 at)
    {
        for (int i = 0; i < 2; i++) Scatter(BitKind.Spark, at + new Vector2(0, -3), 26, .5f, i == 0 ? Palette.Gold : Palette.Cinnabar);
    }

    /// <summary>落水或出水時，水面濺起一圈水花。</summary>
    public void Splash(Vector2 surface, int drops)
    {
        for (int i = 0; i < drops; i++)
        {
            float side = (i + .5f) / drops * 2 - 1;
            Add(new()
            {
                Kind = BitKind.Spark, Pos = surface + new Vector2(side * 7, 0), Vel = new(side * 75, -(60 + GD.Randf() * 80) * (1.3f - Mathf.Abs(side) * .6f)),
                Life = .3f + GD.Randf() * .2f, Color = i % 3 == 0 ? WaterView.Water : WaterView.Foam,
            });
        }
    }

    /// <summary>爆炸把水面掀起一道水柱，中間最高。</summary>
    /// <param name="force">離水面越近越大，正好在水面上是 1。</param>
    public void Spout(Vector2 surface, float force)
    {
        int drops = 8 + (int)(force * 20);
        for (int i = 0; i < drops; i++)
        {
            float side = GD.Randf() * 2 - 1;
            Add(new()
            {
                Kind = BitKind.Spark, Pos = surface + new Vector2(side * 14, 0), Vel = new(side * 45, -(70 + 150 * force) * (1 - Mathf.Abs(side) * .6f) * (.6f + GD.Randf() * .4f)),
                Life = .7f + GD.Randf() * .4f, Color = i % 3 == 0 ? WaterView.Water : WaterView.Foam,
            });
        }
    }

    /// <summary>自己驚險跑出爆炸範圍，身後拖一道風。</summary>
    public void Dodge(Vector2 feet, Vector2 vel)
    {
        Say("閃過！", feet + new Vector2(0, -44), Palette.Jade);
        for (int i = 0; i < 7; i++)
            Add(new()
            {
                Kind = BitKind.Spark, Pos = feet + new Vector2(0, -3 - i * 4), Vel = -vel.LimitLength(160) * (.4f + GD.Randf() * .4f),
                Life = .25f + GD.Randf() * .2f, Color = i % 2 == 0 ? Palette.Jade : Palette.Paper,
            });
    }

    /// <summary>皇冠落到新榜首頭上。</summary>
    public void Crowned(Vector2 at)
    {
        for (int i = 0; i < 10; i++) Scatter(BitKind.Spark, at, 120, .45f, Palette.Gold);
    }

    private void Spawn(GameEvent e, MatchSnapshot now, int localId)
    {
        Vector2 at = V(e.Pos);
        float far = Far(at, now, localId);
        bool near = Everywhere || far < Nearby, own = Ours(e.PlayerId, localId);
        switch (e.Kind)
        {
            case EventKind.Exploded:
                bool wet = Wet(at);
                // 圖格的後半段是散開的煙，水裡只播到火球，接著換成氣泡
                int frames = wet ? BlastFireFrames : BlastFrames;
                void Burst(Vector2 pos, float life) => _clips.Add(new() { Sheet = Blast, First = 0, Count = frames, Frames = BlastFrames, Pos = pos, Life = wet ? life * .5f : life, Flip = GD.Randf() < .5f });
                // 大爆竹往四周多炸一圈，剛好填滿它的範圍
                if ((Trick)e.Amount == Trick.Big)
                {
                    for (int i = 0; i < 4; i++) Burst(at + Vector2.FromAngle(Mathf.Pi * (i + .5f) / 2) * 30, .5f + i * .06f);
                    if (near && MatchView.ShakeOn) _shocks.Add(new() { Pos = at, MaxRadius = 86f, Life = .32f, Color = Palette.Gold });
                }
                Burst(at, .56f);
                if (far < 260) Shake = Mathf.Max(Shake, (far < 120 ? 7 : 4) * ((Trick)e.Amount == Trick.Big ? 1.5f : 1));
                if (!near) break;
                if (wet) Bubbles(at, (Trick)e.Amount == Trick.Big ? 36 : 22, 260);
                for (int i = 0; i < 5; i++) Scatter(BitKind.Spark, at, 230, .35f, Palette.Gold);
                for (int i = 0; i < 12; i++) Scatter(BitKind.Paper, at, 270, 1.1f, i % 5 == 0 ? Palette.Gold : Palette.Cinnabar);
                if (Flourish.Of(TitleOf(e.PlayerId)) is { } frame) Bloom(at, frame, (Trick)e.Amount == Trick.Big);
                break;
            case EventKind.PlayerHit:
                bool mine = own, dealt = Ours(e.OtherId, localId);
                if (mine || dealt) Count(e.PlayerId, -e.Amount, at + new Vector2(0, -20), 24, mine ? LossColor : DealtColor, 1.1f);
                else if (far < OthersRange) Count(e.PlayerId, -e.Amount, at + new Vector2(0, -20), 12, new(LossColor, .75f), .8f);
                // 八個人亂炸時看不出是誰炸的，寫上名字才有對象可以討回來
                if (mine && NameCulprit && e.OtherId >= 0) Say(e.OtherId == e.PlayerId ? "炸到自己" : $"{now.Players[e.OtherId].Name} 炸的", at + new Vector2(0, -44), e.OtherId == e.PlayerId ? Palette.InkSoft : Palette.Players[e.OtherId], 1.4f);
                break;
            case EventKind.LuckPicked when near:
                _grabs.Add(new(e.Amount >= 5 ? Art.Item.Ingot : Art.Item.Coin, at + new Vector2(0, -4), e.PlayerId, _time));
                for (int i = 0; i < 3; i++) Scatter(BitKind.Spark, at, 70, .3f, Palette.Gold);
                // 從名字與皇冠上面開始往上飄，才不會和名字疊在一起
                // 共用畫面時寫在撿到的地方：分身替本尊撿的寫在本尊頭上，對面就看出誰是真的
                if (own) Count(e.PlayerId, e.Amount, (Us.Length <= 1 ? V(now.Players[e.PlayerId].Pos) : at) + new Vector2(0, -56), 12, GainColor, .7f);
                break;
            case EventKind.BagPicked when near:
                _grabs.Add(new(null, at + new Vector2(0, -3), e.PlayerId, _time));
                for (int i = 0; i < 8; i++) Scatter(BitKind.Spark, at, 120, .4f, Palette.Gold);
                if (own) Say(((Trick)e.Amount).Name(), at + new Vector2(0, -36), Palette.Cinnabar);
                break;
            case EventKind.BagSpawned:
                _clips.Add(new() { Sheet = Pulse, First = 0, Count = PulseFrames, Frames = PulseFrames, Pos = at, Life = .5f });
                break;
            case EventKind.SkillUsed when near:
                Profession job = (Profession)e.Amount;
                if (job == Profession.TalismanAdept) CastTalismans(e.PlayerId, at, now);
                if (job == Profession.ShadowPuppeteer)
                {
                    Vanish(at, 6);
                    if (own) Count(e.PlayerId, -Professions.DecoyCost, at + new Vector2(0, -20), 12, LossColor, .8f);
                }
                // 撥開一把土埋下蠱罐、敲出幾片木屑
                if (job == Profession.GuWitch)
                    for (int i = 0; i < 8; i++)
                    {
                        bool dirt = i % 2 == 0 && !Wet(at);
                        Scatter(dirt ? BitKind.Dust : BitKind.Spark, at, 70, .5f, dirt ? Soil : i % 4 == 1 ? Venom : Glow);
                    }
                if (job == Profession.Carpenter) for (int i = 0; i < 8; i++) Scatter(BitKind.Paper, at, 110, .7f, i % 3 == 0 ? Shaving : Timber);
                // 只標自己的招式名，八個人同時出招才不會滿畫面是字
                if (own)
                    // 更夫這一刻已經不在原處了，字跟著人
                    Say(job.Info().Skill, (job == Profession.NightWatchman ? V(now.Players[e.PlayerId].Pos) - new Vector2(0, 12) : at) + new Vector2(0, -36), job == Profession.TalismanAdept ? Palette.Cinnabar : Palette.Jade);
                break;
            case EventKind.DecoyGone when near:
                Vanish(at, 12);
                // 炸了半天是假的，要說一聲；自己的分身替自己挨了一下也值得知道
                bool fooled = Ours(e.OtherId, localId);
                if (fooled && e.PlayerId != e.OtherId) Say("是分身！", at + new Vector2(0, -32), Palette.InkSoft, 1.1f);
                else if (own && e.OtherId >= 0 && e.OtherId != e.PlayerId) Say("騙到了！", at + new Vector2(0, -32), Palette.Jade, 1.1f);
                break;
            case EventKind.TrapSprung when near:
                for (int i = 0; i < 10; i++) Scatter(Wet(at) ? BitKind.Bubble : BitKind.Dust, at + new Vector2(0, -6 - i % 3 * 5), 80, .8f, i % 3 == 0 ? Glow : Venom);
                for (int i = 0; i < 10; i++) Scatter(BitKind.Spark, at + new Vector2(0, -6), 130, .5f, i % 2 == 0 ? Glow : Venom);
                // 罐子被踩破，碎片和封口的紅布飛開
                for (int i = 0; i < 6; i++) Scatter(BitKind.Paper, at + new Vector2(0, -4), 150, .6f, i % 3 == 0 ? Palette.Cinnabar : Glaze);
                if (own) Say("中蠱了", at + new Vector2(0, -36), Venom, 1.1f);
                else if (Ours(e.OtherId, localId)) Say("踩中了！", at + new Vector2(0, -36), Palette.Jade, 1.1f);
                break;
            case EventKind.WorkBroken when near:
                for (int i = 0; i < 22; i++) Scatter(BitKind.Paper, at + new Vector2(0, (i % 5 - 2) * 8), 230, 1, i % 3 == 0 ? Shaving : Timber);
                break;
            case EventKind.Warded:
                _clips.Add(new() { Sheet = Ward, First = WardLoop, Count = WardFrames - WardLoop, Frames = WardFrames, Pos = at, Life = .4f, Above = true });
                if (near) for (int i = 0; i < 8; i++) Scatter(BitKind.Spark, at, 170, .4f, Palette.Jade);
                if (far < OthersRange) Say("化解", at + new Vector2(0, -32), Palette.Jade);
                break;
            case EventKind.NaturalSpawned:
                _clips.Add(new() { Sheet = Pulse, First = 0, Count = PulseFrames, Frames = PulseFrames, Pos = at, Life = .5f });
                break;
        }
    }

    /// <summary>符紙從符師飛向他放出的每個爆竹，看得出哪些會被引爆；另有幾張在身邊飄散。</summary>
    private void CastTalismans(int owner, Vector2 from, MatchSnapshot now)
    {
        const float flight = .18f;
        foreach (BombView b in now.Bombs)
            if (b.OwnerId == owner) Add(new() { Kind = BitKind.Talisman, Pos = from, Vel = (V(b.Pos) - from) / flight, Life = flight, Color = Colors.White });
        for (int i = 0; i < 4; i++)
        {
            Vector2 dir = Vector2.FromAngle(-Mathf.Pi * (i + .5f) / 4);
            Add(new() { Kind = BitKind.Talisman, Pos = from + dir * 8, Vel = dir * 62, Life = .5f, Color = Colors.White, Seed = i * .3f });
        }
    }

    /// <summary>花樣像煙火一樣在爆炸外緣排成一道拱，停一下再淡掉。不往下掉，才不會和地上的氣運混在一起。</summary>
    private void Bloom(Vector2 at, int frame, bool big)
    {
        int count = big ? 11 : BloomCount;
        for (int i = 0; i < count; i++)
            Add(new() { Kind = BitKind.Flourish, Pos = at, Vel = BloomAim(i, count) * (big ? 100 : BloomReach) * FlourishDrag, Life = .95f, Color = Colors.White, Frame = frame });
    }

    /// <summary>平常的爆竹排出幾個花樣。</summary>
    public const int BloomCount = 7;

    /// <summary>只排在上半邊，貼著地面炸開時才看得到整道。</summary>
    private static Vector2 BloomAim(int i, int count) => Vector2.FromAngle(-Mathf.Pi / 2 + Mathf.DegToRad(170) * ((float)i / (count - 1) - .5f));

    /// <summary>平常的爆竹炸開 <paramref name="age"/> 秒後，第 <paramref name="i"/> 個花樣離中心多遠。</summary>
    public static Vector2 BloomOffset(int i, int count, float age) => BloomAim(i, count) * BloomReach * (1 - Mathf.Exp(-FlourishDrag * age));

    private void Dust(Vector2 feet, float speed)
    {
        Vector2 at = feet + new Vector2(0, -4);
        if (Wet(at)) Bubbles(at, 1, Mathf.Abs(speed));
        else Add(new() { Kind = BitKind.Dust, Pos = at, Vel = new(speed, -6), Life = .36f, Color = new(Palette.Paper, .95f) });
    }

    /// <summary>一團氣泡，先被推開再搖搖晃晃往上，浮出水面就破。</summary>
    private void Bubbles(Vector2 at, int count, float speed)
    {
        for (int i = 0; i < count; i++) Scatter(BitKind.Bubble, at, speed, 1.6f, WaterView.Foam);
    }

    private void Scatter(BitKind kind, Vector2 at, float speed, float life, Color color) => Add(new()
    {
        Kind = kind, Pos = at, Vel = Vector2.FromAngle(GD.Randf() * Mathf.Tau) * speed * (.35f + GD.Randf() * .65f),
        Life = life * (.6f + GD.Randf() * .4f), Color = color, Seed = GD.Randf(),
    });

    private void Add(Bit bit)
    {
        if (_bits.Count >= MaxBits) _bits.RemoveAt(0);
        _bits.Add(bit);
    }

    private void Count(int player, int amount, Vector2 at, int size, Color color, float life)
    {
        Number? open = _numbers.Find(n => n.Text == null && n.PlayerId == player && n.Age < MergeWindow && Math.Sign(n.Amount) == Math.Sign(amount));
        if (open == null) { _numbers.Add(new() { PlayerId = player, Pos = Free(at, size, $"+{amount}"), Size = size, Color = color, Life = life, Amount = amount }); return; }
        open.Amount += amount;
        open.Age = Mathf.Min(open.Age, .1f);
        if (size > open.Size) (open.Size, open.Color, open.Life) = (size, color, life);
    }

    private void Say(string text, Vector2 at, Color color, float life = .8f) =>
        _numbers.Add(new() { PlayerId = -1, Pos = Free(at, 12, text), Size = 12, Color = color, Life = life, Text = text });

    /// <summary>往上找一個不壓到其他字的位置。</summary>
    private Vector2 Free(Vector2 at, int size, string text)
    {
        // 點陣字的寬度固定：漢字一個字寬，數字與符號半個
        static float Width(string s, int size) => s.Sum(c => c < 0x2000 ? .5f : 1) * size;
        float wide = Width(text, size);
        for (int i = 0; i < 5 && _numbers.Exists(n => Mathf.Abs(n.Pos.X - at.X) < (Width(n.Shown, n.Size) + wide) / 2 + 2 && Mathf.Abs(n.Pos.Y - at.Y) < (n.Size + size) / 2f); i++) at.Y -= 12;
        return at;
    }

    public void Update(float delta)
    {
        _time += delta;
        Shake = Mathf.Max(0, Shake - delta * 24);
        foreach (Bit b in _bits)
        {
            b.Age += delta;
            b.Pos += b.Vel * delta;
            switch (b.Kind)
            {
                // 紙屑先被炸開，再慢慢飄落
                case BitKind.Paper: b.Vel = b.Vel.Lerp(new(Mathf.Sin(b.Age * 7 + b.Seed * 9) * 22, 48), 1 - Mathf.Exp(-3.5f * delta)); break;
                case BitKind.Flourish: b.Vel *= Mathf.Exp(-FlourishDrag * delta); break;
                case BitKind.Spark: b.Vel += new Vector2(0, 260) * delta; break;
                case BitKind.Dust: b.Vel *= Mathf.Exp(-5 * delta); break;
                case BitKind.Bubble:
                    b.Vel = b.Vel.Lerp(new(Mathf.Sin(b.Age * 6 + b.Seed * 9) * 14, -34 - b.Seed * 30), 1 - Mathf.Exp(-5 * delta));
                    if (!Wet(b.Pos)) b.Age = b.Life;
                    break;
            }
        }
        foreach (Clip c in _clips) c.Age += delta;
        foreach (Shock s in _shocks) s.Age += delta;
        foreach (Number n in _numbers)
        {
            n.Age += delta;
            n.Pos += new Vector2(0, -24) * delta;
        }
        _bits.RemoveAll(b => b.Age >= b.Life);
        _clips.RemoveAll(c => c.Age >= c.Life);
        _shocks.RemoveAll(s => s.Age >= s.Life);
        _numbers.RemoveAll(n => n.Age >= n.Life);
        _ghosts.RemoveAll(g => _time - g.Born > .22f);
        _grabs.RemoveAll(g => _time - g.Born >= GrabSeconds);
    }

    /// <summary>角色底下的一層：爆炸、震波環、碎屑、翻滾殘影。</summary>
    public void DrawBelow(CanvasItem c)
    {
        foreach (Shock s in _shocks)
        {
            float t = s.Age / s.Life;
            float radius = Mathf.Lerp(10, s.MaxRadius, 1 - (1 - t) * (1 - t));
            float alpha = (1 - t) * .8f;
            c.DrawArc(s.Pos, radius, 0, Mathf.Tau, 32, new Color(Palette.Ink, alpha * .55f), 3f);
            c.DrawArc(s.Pos, radius, 0, Mathf.Tau, 32, new Color(s.Color, alpha), 1.5f);
        }
        foreach (Clip k in _clips) if (!k.Above) DrawClip(c, k);
        foreach (Bit b in _bits) if (b.Kind != BitKind.Talisman) DrawBit(c, b);
        foreach (Ghost g in _ghosts)
            if (g.Born <= _time)
            Art.DrawPlayer(c, g.Player, V(g.Player.Pos), g.Born, new Color(.6f, 1.1f, .95f, .7f * (1 - (_time - g.Born) / .22f)), poseTime: g.Rolled);
    }

    /// <summary>剛撿到的氣運與福袋往那個人身上收，看得出是誰撿走的。</summary>
    /// <param name="feet">玩家現在的腳底位置。</param>
    public void DrawGrabs(CanvasItem c, Func<int, Vector2, Vector2> feet)
    {
        foreach (Grab g in _grabs)
        {
            float t = (_time - g.Born) / GrabSeconds;
            // 先往上跳，後半才加速收進懷裡
            Vector2 at = g.From.Lerp(feet(g.Owner, g.From) + new Vector2(0, -10), t * t) + new Vector2(0, -7 * Mathf.Sin(t * Mathf.Pi));
            if (g.Item is { } item) Art.DrawItem(c, item, at);
            else Art.DrawTrick(c, Trick.None, at, null, Palette.Paper);
        }
    }

    /// <summary>角色上面的一層：符紙、化解、數字。</summary>
    public void DrawAbove(CanvasItem c, Font font)
    {
        foreach (Clip k in _clips) if (k.Above) DrawClip(c, k);
        foreach (Bit b in _bits) if (b.Kind == BitKind.Talisman) DrawBit(c, b);
        foreach (Number n in _numbers)
        {
            // 前段完全不透明，最後三分之一才淡出
            float alpha = Mathf.Min(1, (1 - n.Age / n.Life) * 3) * n.Color.A;
            string text = n.Shown;
            Vector2 at = (n.Pos - new Vector2(font.GetStringSize(text, HorizontalAlignment.Left, -1, n.Size).X / 2, 0)).Round();
            c.DrawStringOutline(font, at, text, HorizontalAlignment.Left, -1, n.Size, n.Size / 4, new Color(Palette.Paper, alpha));
            c.DrawString(font, at, text, HorizontalAlignment.Left, -1, n.Size, new Color(n.Color, alpha));
        }
    }

    private static void DrawClip(CanvasItem c, Clip k) =>
        Sprite(c, k.Sheet, k.Frames, k.First + Math.Min(k.Count - 1, (int)(k.Age / k.Life * k.Count)), k.Pos, null, k.Flip);

    private static void DrawBit(CanvasItem c, Bit b)
    {
        float left = 1 - b.Age / b.Life;
        switch (b.Kind)
        {
            case BitKind.Dust:
                Sprite(c, Puff, PuffFrames, (int)((1 - left) * PuffFrames), b.Pos, b.Color);
                break;
            case BitKind.Talisman:
                Sprite(c, Talisman, 4, (int)((b.Age + b.Seed) * 18) % 4, b.Pos, new Color(1, 1, 1, Mathf.Min(1, left * 4)));
                break;
            case BitKind.Paper:
                // 翻面時變窄，看起來是薄紙
                var size = new Vector2(Mathf.Abs(Mathf.Cos(b.Age * 9 + b.Seed * 5)) > .5f ? 3 : 1, 2);
                c.DrawRect(new Rect2(b.Pos.Round(), size), new Color(b.Color, Mathf.Min(1, left * 3)));
                break;
            case BitKind.Flourish:
                Flourish.Draw(c, b.Frame, b.Pos, Mathf.Min(1, left * 3));
                break;
            case BitKind.Bubble:
                WaterView.DrawBubble(c, b.Pos.Round(), 2 + (int)(b.Seed * 4), Mathf.Min(1, left * 3));
                break;
            default:
                c.DrawRect(new Rect2(b.Pos.Round(), left > .5f ? new(2, 2) : Vector2.One), b.Color);
                break;
        }
    }

    /// <summary>聚運陣：玩家色的八卦外圈，中央太極旋轉。最後一秒閃爍，提醒陣法將散。</summary>
    /// <param name="dim">背景偏暗，深色的陣要提亮才看得到範圍。</param>
    public static void DrawZone(CanvasItem c, ZoneView z, float time, bool dim)
    {
        int age = Professions.ZoneTicks - z.TicksLeft;
        float alpha = Mathf.Min(1, (age + 1) / 6f);
        if (z.TicksLeft < MatchConfig.TickRate && z.TicksLeft % 8 < 3) alpha *= .35f;
        // 剛布陣時鮮明，之後淡下來，幾個陣重疊時才不會蓋過角色與爆竹；暗處淡得少一點
        float ring = Mathf.Lerp(.9f, dim ? .72f : .62f, Mathf.Clamp((age - 10) / 20f, 0, 1));
        // 提亮太多各家的顏色都變成差不多的淺色，分不出是誰的陣，和名字一樣提亮三成五
        Sprite(c, Zone, 1, 0, V(z.Pos), new Color(Palette.Players[z.OwnerId].Lightened(dim ? .35f : 0), ring * alpha));
        Sprite(c, Taiji, TaijiFrames, (int)(time * 14) % TaijiFrames, V(z.Pos), new Color(1, 1, 1, .45f * alpha));
    }

    /// <summary>自然氣運即將降臨的位置。</summary>
    public static void DrawOmen(CanvasItem c, Vector2 at, float time)
    {
        Sprite(c, Pulse, PulseFrames, (int)(time * 8) % 4, at);
        Sprite(c, Star, 2, (int)(time * 8) % 2, at);
    }

    /// <summary>昏暗場地上朱砂色會沉進背景，改用亮橘紅。</summary>
    private static readonly Color DimReach = new("ff7a58"), HarmlessDim = new("7fd8c0");

    /// <summary>爆炸範圍：引信長時是淡虛線，快爆時變成閃爍的粗線；實際炸得到自己時加強脈衝提醒。</summary>
    /// <param name="harmless">隊友放的，炸不到自己。</param>
    /// <param name="danger">引信見底且沒被牆或屏風擋住，現在就炸得到自己。</param>
    public static void DrawReach(CanvasItem c, Vector2 at, BombView b, float time, bool dim, bool harmless, bool danger = false)
    {
        // 沖天炮一直在飛，畫圈反而誤導
        if (b.Trick == Trick.Rocket) return;
        int fuse = b.Fuse;
        float urgency = 1 - Mathf.Clamp(fuse / 48f, 0, 1);
        bool thick = !harmless && (danger ? fuse % 4 < 3 : fuse < 15 && fuse % 4 < 2);
        Texture2D ring = b.Trick == Trick.Big ? BigReach : Reach;
        int frame = thick ? 2 : (int)(time * 6) % 2;
        // 夜景裡燈籠多，線底下墊一層暗影才襯得出來
        if (dim || danger) Sprite(c, ring, 3, frame, at + new Vector2(1, 1), new Color(Palette.Ink, danger ? .75f : .6f));
        // 隊友的爆竹不用躲，淡青色一圈就好，也不跟著閃
        Color color = harmless ? new(dim ? HarmlessDim : Palette.Jade, dim ? .7f : .45f)
            : danger ? new(dim ? Palette.Gold.Lerp(DimReach, .45f) : Palette.Cinnabar.Lightened(.2f), .95f)
            : new(dim ? DimReach : Palette.Cinnabar, thick ? .9f : dim ? .75f + urgency * .15f : .3f + urgency * .4f);
        Sprite(c, ring, 3, frame, at, color);
    }

    /// <param name="heading">沖天炮飛行的方向。</param>
    /// <param name="mine">自己放出的爆竹；以菱形底標呈現形狀差異，紅綠色弱也能與敵我及隊友圈區分。</param>
    /// <param name="detonateReady">自己是符師且「催符」已就緒，在自己爆竹上方顯示小型金色符紙提示。</param>
    public static void DrawBomb(CanvasItem c, Vector2 at, BombView b, Vector2 heading, float time, bool mine = false, bool detonateReady = false, bool dim = false)
    {
        int fuse = b.Fuse;
        bool flash = fuse < 15 && fuse % 4 < 2;
        if (b.Trick == Trick.Rocket)
        {
            // 圖本來朝上，尾巴拖一段火光
            Art.DrawTrick(c, Trick.Rocket, at, null, Palette.Paper, heading.Y < 0 ? 0 : heading.X < 0 ? -90 : 90);
            for (int i = 0; i < 3; i++) Sprite(c, Spark, 3, ((int)(time * 16) + i) % 3, at - heading * (11 + i * 6));
        }
        else if (b.Trick == Trick.Big)
        {
            Art.DrawTrick(c, Trick.Big, at + new Vector2(0, -3), flash ? new Color(3, 3, 3) : null, Palette.Paper);
            Sprite(c, Spark, 3, (int)(time * 16) % 3, at + new Vector2(2, -12));
        }
        else
        {
            // 紙白描邊讓深紅的爆竹在暗色場地也看得見
            Art.DrawItem(c, Art.Item.Firecracker, at + new Vector2(0, -3), flash ? new Color(3, 3, 3) : null, Palette.Paper);
            Sprite(c, Spark, 3, (int)(time * 16) % 3, at + new Vector2(2, -11));
        }
        if (mine)
        {
            // 自己的爆竹底下加一顆墨邊菱形標記（不單靠顏色區分，與隊友的青色圈也不混淆）
            Vector2 p = at.Round() + new Vector2(0, 6);
            c.DrawColoredPolygon([p + new Vector2(0, -3), p + new Vector2(4, 0), p + new Vector2(0, 3), p + new Vector2(-4, 0)], Palette.Ink);
            c.DrawColoredPolygon([p + new Vector2(0, -2), p + new Vector2(3, 0), p + new Vector2(0, 2), p + new Vector2(-3, 0)], Palette.Players[b.OwnerId].Lightened(dim ? .35f : 0));
            c.DrawRect(new Rect2(p, Vector2.One), Palette.Paper);
        }
        if (detonateReady)
        {
            // 符師催符就緒時，在自己每一顆活著的爆竹上方飄一張迷你金符
            Vector2 tag = at.Round() + new Vector2(0, -18 + Mathf.Round(Mathf.Sin(time * 8 + b.Id) * 1.5f));
            c.DrawRect(new Rect2(tag + new Vector2(-3, -4), 6, 8), Palette.Ink);
            c.DrawRect(new Rect2(tag + new Vector2(-2, -3), 4, 6), Palette.Gold);
            c.DrawRect(new Rect2(tag + new Vector2(-1, -2), 2, 4), Palette.Cinnabar);
        }
    }

    /// <summary>視覺危險預警：爆竹即將引爆且實際炸得到自己時顯示高對比驚嘆號，離開範圍立刻消失。</summary>
    public static void DrawDanger(CanvasItem c, Vector2 at, float time, bool shifted = false)
    {
        Vector2 top = at.Round() + new Vector2(shifted ? 5 : -2, -26 + Mathf.Round(Mathf.Sin(time * 18) * 1.5f));
        Color fill = ((int)(time * 12) & 1) == 0 ? Palette.Gold : Palette.Paper;
        // 字型的驚嘆號只有一個像素寬，混戰裡看不到，直接用方塊拼
        Rect2 stroke = new(top, new(4, 8)), dot = new(top + new Vector2(0, 10), new(4, 3));
        c.DrawRect(stroke.Grow(1), Palette.Ink);
        c.DrawRect(dot.Grow(1), Palette.Ink);
        c.DrawRect(stroke, fill);
        c.DrawRect(dot, fill);
    }

    /// <summary>蠱罐：剛埋下只露出封口，養好了封布會輕輕一跳。底下的色圈看得出是誰埋的。</summary>
    public static void DrawTrap(CanvasItem c, TrapView t, Color owner, float time)
    {
        Vector2 foot = V(t.Pos) + new Vector2(0, TrapState.Radius);
        if (t.Armed) Sprite(c, Foot, 1, 0, foot, owner);
        // 圖高 14，底邊貼地
        Sprite(c, Gu, 2, t.Armed ? 1 : 0, foot + new Vector2(0, -7 + (t.Armed && Mathf.Sin(time * 5 + t.Id) > .6f ? 1 : 0)));
    }

    /// <summary>更夫三秒前的影子：現在用倒更就會回到這裡。還在冷卻時淡一些。</summary>
    public static void DrawEcho(CanvasItem c, PlayerView then, Color owner, bool ready, float time)
    {
        float alpha = ready ? .5f + .1f * Mathf.Sin(time * 5) : .22f;
        Sprite(c, Foot, 1, 0, V(then.Pos), new Color(owner, alpha));
        Art.DrawPlayer(c, then, V(then.Pos), 0, new Color(.6f, .9f, 1.4f, alpha));
    }

    /// <summary>中蠱走不快：幾隻蠱蟲繞著腳邊爬，偶爾往腿上鑽。</summary>
    public static void DrawSlow(CanvasItem c, Vector2 feet, float time)
    {
        for (int i = 0; i < 5; i++)
        {
            float turn = time * (1.6f + i * .23f) * (i % 2 == 0 ? 1 : -1) + i * 1.26f;
            float climb = Mathf.Max(0, Mathf.Sin(time * 2.1f + i * 1.9f)) * 9;
            Vector2 at = (feet + new Vector2(Mathf.Cos(turn) * 9, Mathf.Sin(turn) * 3 - 1 - climb)).Round();
            // 身體兩格、朝爬的方向多一格頭
            Vector2 head = new(Mathf.Sin(turn) * (i % 2 == 0 ? -1 : 1) > 0 ? 2 : -1, 0);
            c.DrawRect(new Rect2(at - Vector2.One, 4, 3), new Color(Palette.Ink, .75f));
            c.DrawRect(new Rect2(at, 2, 1), i % 2 == 0 ? Glow : Venom.Lightened(.25f));
            c.DrawRect(new Rect2(at + head, 1, 1), Palette.Ink);
        }
    }

    public static void DrawFoot(CanvasItem c, Vector2 feet, Color color) => Sprite(c, Foot, 1, 0, feet, color);

    /// <summary>福袋上方的光柱，隔著半個畫面也看得到它掉在哪一層。</summary>
    public static void DrawBeam(CanvasItem c, Vector2 at, float time)
    {
        const int Bands = 11, Tall = 7;
        Vector2 foot = at.Round() + new Vector2(0, 6);
        float pulse = .8f + .2f * Mathf.Sin(time * 4);
        for (int i = 0; i < Bands; i++)
        {
            float fade = (1 - (float)i / Bands) * pulse;
            Vector2 band = foot - new Vector2(0, (i + 1) * Tall);
            c.DrawRect(new Rect2(band - new Vector2(8, 0), 16, Tall), new Color(Palette.Gold, .6f * fade));
            c.DrawRect(new Rect2(band - new Vector2(4, 0), 8, Tall), new Color(new Color("fff3c4"), .65f * fade));
        }
    }

    /// <summary>榜首身後的金色火光，畫在角色後面。混戰時不必找皇冠也認得出來。</summary>
    public static void DrawAura(CanvasItem c, Vector2 feet, float time)
    {
        const int Half = 7;
        Vector2 at = feet.Round();
        // 一秒換十格，和角色動畫的節奏接近
        int frame = (int)(time * 10);
        void Flames(float tall, Color color)
        {
            for (int i = -Half; i < Half; i++)
            {
                float edge = 1 - Mathf.Abs(i + .5f) / Half;
                float flick = Mathf.PosMod(Mathf.Sin(i * 12.9898f + frame * 78.233f) * 43758.547f, 1);
                float height = Mathf.Round(tall * Mathf.Sqrt(edge) * (.7f + .3f * flick) / 2) * 2;
                c.DrawRect(new Rect2(at + new Vector2(i * 2, -height), 2, height), color);
            }
        }
        Flames(40, new Color(Palette.Cinnabar, .45f));
        Flames(35, new Color(Palette.Gold, .7f));
        Flames(22, new Color("fff3c4", .6f));
        for (int i = 0; i < 4; i++)
        {
            float t = Mathf.PosMod(time * (.8f + i * .13f) + i * .377f, 1);
            Vector2 mote = new Vector2(feet.X + (i - 1.5f) * 6 + Mathf.Sin(time * 3 + i * 2) * 2, feet.Y - 24 - t * 22).Round();
            c.DrawRect(new Rect2(mote, 2, 2), new Color(Palette.Gold, 1 - t));
        }
    }

    /// <summary>自己腳下的技能冷卻條，眼睛不必離開角色去看左上角。</summary>
    /// <param name="ready">冷卻完成的比例，0 到 1。</param>
    public static void DrawCooldown(CanvasItem c, Vector2 feet, float ready)
    {
        const int Width = 20;
        Vector2 corner = feet.Round() + new Vector2(-Width / 2, 7);
        c.DrawRect(new Rect2(corner - Vector2.One, Width + 2, 4), Palette.Ink);
        c.DrawRect(new Rect2(corner, Mathf.Round(Width * ready), 2), new("8fd0b8"));
    }

    /// <summary>自己的分身還剩多久，畫在它腳下；顏色和冷卻條不同，才不會看錯。</summary>
    /// <param name="left">剩下的比例，0 到 1。</param>
    public static void DrawDecoyLife(CanvasItem c, Vector2 feet, float left)
    {
        const int Width = 14;
        Vector2 corner = feet.Round() + new Vector2(-Width / 2, 7);
        c.DrawRect(new Rect2(corner - Vector2.One, Width + 2, 3), new Color(Palette.Ink, .7f));
        c.DrawRect(new Rect2(corner, Mathf.Round(Width * left), 1), Amber);
    }

    /// <summary>技能剛好可以用：圖示從腳邊冒到身旁再淡掉。</summary>
    /// <param name="age">已經好了幾秒。</param>
    public static void DrawReady(CanvasItem c, Vector2 feet, Profession job, float age)
    {
        const float Life = .8f;
        if (age >= Life) return;
        // 先快後慢地升到定位，最後三分之一淡出
        float rise = 1 - Mathf.Pow(1 - age / Life, 4);
        Texture2D sheet = Ui.Image("skills");
        int size = sheet.GetHeight(); // 圖示原本就放大兩倍，縮回一半才和場景的像素一樣大
        Vector2 at = (feet + new Vector2(20, 4 - rise * 22)).Round();
        c.DrawTextureRectRegion(sheet, new Rect2(at - new Vector2(size / 4, size / 4), size / 2, size / 2), new Rect2((int)job * size, 0, size, size),
            new Color(1, 1, 1, Mathf.Min(1, (1 - age / Life) * 3)));
    }

    /// <summary>鏡頭切到密道另一頭時，四個角框往自己身上收，一眼找得到人。範圍圈都是圓的，用角框才不會看成爆炸範圍。</summary>
    /// <param name="age">走過密道後幾秒。</param>
    public static void DrawFound(CanvasItem c, Vector2 feet, float age)
    {
        const float Life = .7f, Close = .3f;
        const int Arm = 8;
        if (age >= Life) return;
        float far = Mathf.Lerp(60, 16, 1 - Mathf.Pow(1 - Mathf.Min(1, age / Close), 3)), alpha = Mathf.Min(1, (Life - age) / Life * 3);
        Vector2 body = feet - new Vector2(0, PlayerMotion.Height / 2);
        foreach (int x in (int[])[-1, 1])
            foreach (int y in (int[])[-1, 1])
            {
                Vector2 corner = (body + new Vector2(x, y) * far).Round();
                var across = new Rect2(corner, new(-x * Arm, y * 2));
                var down = new Rect2(corner, new(x * 2, -y * Arm));
                foreach (Rect2 bar in (Rect2[])[across, down]) c.DrawRect(bar.Abs().Grow(1), new Color(Palette.Ink, alpha));
                foreach (Rect2 bar in (Rect2[])[across, down]) c.DrawRect(bar.Abs(), new Color(Palette.Paper, alpha));
            }
    }

    public static void DrawWard(CanvasItem c, Vector2 body, float time) => Sprite(c, Ward, WardFrames, (int)(time * 14) % WardLoop, body);

    public static void DrawCrown(CanvasItem c, Vector2 at) => Sprite(c, Crown, 1, 0, at);

    public static void DrawBadge(CanvasItem c, Vector2 at) => Sprite(c, Badge, 1, 0, at);

    /// <summary>自己頭上朝下的小三角。</summary>
    public static void DrawMarker(CanvasItem c, Vector2 tip, Color color)
    {
        tip = tip.Round();
        for (int i = 0; i < 6; i++) c.DrawRect(new Rect2(tip.X - i - 1, tip.Y - i, i * 2 + 3, 1), Palette.Ink);
        for (int i = 1; i < 5; i++) c.DrawRect(new Rect2(tip.X - i + 1, tip.Y - i, i * 2 - 1, 1), color);
    }

    /// <summary>逐像素填出的箭頭，任何角度都對齊像素格。</summary>
    /// <param name="root">箭頭底邊中心，朝 <paramref name="dir"/> 伸出。</param>
    public static void DrawArrow(CanvasItem c, Vector2 root, Vector2 dir)
    {
        const int Length = 10, HalfWidth = 6;
        for (int y = -Length - 1; y <= Length + 1; y++)
            for (int x = -Length - 1; x <= Length + 1; x++)
            {
                var pixel = new Vector2(x, y);
                float along = pixel.Dot(dir), room = HalfWidth * (1 - along / Length) - Mathf.Abs(pixel.Dot(dir.Orthogonal()));
                if (along < 0 || room < 0) continue;
                c.DrawRect(new Rect2(root.Round() + pixel, Vector2.One), along < 1 || room < 1.2f ? Palette.Ink : Palette.Cinnabar);
            }
    }

    public static void DrawStars(CanvasItem c, Vector2 head, float time)
    {
        for (int i = 0; i < 3; i++)
        {
            float turn = time * 6 + i * Mathf.Tau / 3;
            // 轉到後方的星星比較小
            Sprite(c, Star, 2, Mathf.Sin(turn) < 0 ? 1 : 0, head + new Vector2(Mathf.Cos(turn) * 11, Mathf.Sin(turn) * 3));
        }
    }

    private static void Sprite(CanvasItem c, Texture2D sheet, int frames, int frame, Vector2 center, Color? tint = null, bool flip = false)
    {
        int w = sheet.GetWidth() / frames, h = sheet.GetHeight();
        Vector2 corner = center.Round() - new Vector2(w / 2, h / 2);
        // 寬度給負值即水平翻轉
        c.DrawTextureRectRegion(sheet, new Rect2(corner, flip ? -w : w, h), new Rect2(frame * w, 0, w, h), tint);
    }

    private static Vector2 V(Vec2 v) => new(v.X, v.Y);
}
