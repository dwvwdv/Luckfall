namespace Luckfall.Shared;

/// <summary>
/// 一場對局的權威模擬。只吃「玩家按鍵」，其餘結果全部在這裡算出。
/// 每 tick 的固定順序：移動與技能 → 放置 → 爆炸命中 → 物件移動 → 撿取 → 自然生成與福袋 → 計時。
/// 命中早於撿取，所以同一 tick 被炸的人一定撿不到氣運。
/// </summary>
public sealed class MatchSim
{
    public const int MinPlayers = 4, MaxPlayers = 8;

    private readonly DetRandom _rng, _bagRng, _decoyRng;
    private readonly List<PlayerState> _players = [];
    private readonly List<BombState> _bombs = [];
    private readonly List<LuckOrb> _orbs = [];
    private readonly List<ZoneState> _zones = [];
    private readonly List<BagState> _bags = [];
    private readonly List<DecoyState> _decoys = [];
    private readonly List<TrapState> _traps = [];
    private readonly List<WorkState> _works = [];
    private readonly List<PlayerState> _bodies = []; // 結算撿取時用，免得每個 tick 都配置
    private readonly List<GameEvent> _events = [];
    private int _nextEntityId = 1;
    private int _naturalTimer;
    private int _naturalPoint = -1;
    private int _bagTimer, _bowlTimer;

    public MatchConfig Config { get; }
    public ArenaMap Map { get; }
    /// <summary>此刻的地形：<see cref="Map"/> 加上木匠改過的地方。會撞到、踩到、擋住的都看這一份。</summary>
    public ArenaMap Ground { get; private set; }
    /// <summary>每面屏風還要幾 tick 才立回來，0 為立著。</summary>
    private readonly int[] _screenDown;
    /// <summary>倒下的屏風，每面一個位元。</summary>
    public byte Fallen { get; private set; }
    public MatchPhase Phase { get; private set; } = MatchPhase.Countdown;
    public int Tick { get; private set; }
    public int CountdownLeft { get; private set; }
    public int TicksLeft { get; private set; }
    public IReadOnlyList<PlayerState> Players => _players;
    public IReadOnlyList<BombState> Bombs => _bombs;
    public IReadOnlyList<LuckOrb> Orbs => _orbs;
    public IReadOnlyList<ZoneState> Zones => _zones;
    public IReadOnlyList<BagState> Bags => _bags;
    /// <summary>聚寶盆；還沒出現或這局沒有時是 null。</summary>
    public BowlState? Bowl { get; private set; }
    public IReadOnlyList<DecoyState> Decoys => _decoys;
    public IReadOnlyList<TrapState> Traps => _traps;
    public IReadOnlyList<WorkState> Works => _works;
    /// <summary>最近一次 Step 產生的事件。</summary>
    public IReadOnlyList<GameEvent> Events => _events;
    /// <summary>已預告、尚未生成的自然氣運位置。預告前不對外公開。</summary>
    public Vec2? PendingNatural => _naturalPoint >= 0 && _naturalTimer <= Config.NaturalWarningTicks ? Map.LuckSpawns[_naturalPoint] : null;

    /// <summary>某位玩家此刻有權知道的自然氣運位置：算命師比其他人早。</summary>
    public Vec2? NaturalSeenBy(int playerId) =>
        _naturalPoint >= 0 && _players[playerId].Profession == Profession.FortuneTeller ? Map.LuckSpawns[_naturalPoint] : PendingNatural;

    public MatchSim(ArenaMap map, IReadOnlyList<string> playerNames, ulong seed, MatchConfig? config = null,
        IReadOnlyList<Profession>? professions = null, IReadOnlyList<int>? teams = null)
    {
        if (playerNames.Count is < 1 or > MaxPlayers)
            throw new ArgumentOutOfRangeException(nameof(playerNames), "玩家數必須是 1–8");
        Map = Ground = map;
        _screenDown = new int[map.Screens.Count];
        Config = config ?? new();
        _rng = new(seed);
        // 另用一組亂數，福袋的有無不影響自然氣運與掉落
        _bagRng = new(seed ^ 0xBA6);
        _decoyRng = new(seed ^ 0xDEC0);
        _bagTimer = Config.BagFirstDelayTicks;
        _bowlTimer = Config.BowlFirstDelayTicks;
        CountdownLeft = Config.CountdownTicks;
        TicksLeft = Config.MatchTicks;
        _naturalTimer = Config.NaturalFirstDelayTicks;

        // 出生點洗牌，避免固定座位優勢
        int[] order = Enumerable.Range(0, map.PlayerSpawns.Count).ToArray();
        for (int i = order.Length - 1; i > 0; i--)
        {
            int j = _rng.Range(0, i);
            (order[i], order[j]) = (order[j], order[i]);
        }
        // 分隊時各站一邊：紅隊左、藍隊右。場地左右對稱，兩邊一樣好。一邊站不下才借另一邊的，全滿才重複
        var free = new List<int>();
        for (int i = 0; i < playerNames.Count; i++)
        {
            int team = teams?[i] ?? Teams.None;
            if (free.Count == 0) free.AddRange(order);
            int own = team == Teams.None ? 0 : free.FindIndex(o => map.PlayerSpawns[o].X < map.PixelWidth / 2 == (team == Teams.Red));
            int pick = Math.Max(own, 0);
            Vec2 spawn = map.PlayerSpawns[free[pick]];
            free.RemoveAt(pick);
            _players.Add(new()
            {
                Id = i,
                Name = playerNames[i],
                Team = team,
                Luck = Config.StartingLuck,
                Motion = new() { Profession = professions?[i] ?? (Profession)(i % Professions.All.Count), Pos = spawn, Facing = (sbyte)(spawn.X < map.PixelWidth / 2 ? 1 : -1), OnGround = true },
            });
        }
    }

    /// <summary>提前收尾：剩下的時間最多只留這麼多。</summary>
    public void CutShort(int ticks) => TicksLeft = Math.Min(TicksLeft, ticks);

    /// <param name="inputs">索引即玩家 Id；不足的視為沒有按鍵。</param>
    public void Step(ReadOnlySpan<Buttons> inputs)
    {
        _events.Clear();
        if (Phase == MatchPhase.Finished) return;
        Tick++;
        if (Phase == MatchPhase.Countdown)
        {
            if (--CountdownLeft > 0) return;
            Phase = MatchPhase.Playing;
            _events.Add(new(EventKind.MatchStarted, Vec2.Zero));
            return;
        }

        foreach (PlayerState p in _players)
        {
            Buttons input = p.Id < inputs.Length ? inputs[p.Id] : Buttons.None;
            StepPlayer(p, input);
        }
        StepDecoys();
        StepZones();
        StepScreens();
        StepWorks();
        StepBombs();
        StepTraps();
        StepOrbs();
        ResolvePickups();
        StepNatural();
        StepBags();
        StepBowl();

        if (--TicksLeft > 0) return;
        Phase = MatchPhase.Finished;
        _events.Add(new(EventKind.MatchEnded, Vec2.Zero));
    }

    private void StepPlayer(PlayerState p, Buttons input)
    {
        bool wasStunned = p.Stunned;
        p.Motion.SpeedPercent = InHostileZone(p) ? Professions.ZoneSpeedPercent : Bowl?.HolderId == p.Id ? BowlState.SpeedPercent : (byte)100;
        int cooling = p.Motion.SkillCooldown;
        bool bombPressed = input.HasFlag(Buttons.Bomb) && !p.Motion.Prev.HasFlag(Buttons.Bomb);
        PlayerMotion.Step(ref p.Motion, input, Ground, Tick);
        Remember(p);
        if (wasStunned && !p.Stunned) p.Protect = Config.ProtectTicks;
        else if (p.Protect > 0) p.Protect--;
        if (p.BombCooldown > 0) p.BombCooldown--;
        if (p.Ward > 0) p.Ward--;
        // 冷卻變長就是 PlayerMotion 裡剛翻滾
        if (p.Motion.SkillCooldown > cooling || p.Motion.SkillBuffer > 0 && p.Motion.SkillCooldown == 0 && !wasStunned) UseSkill(p, input);
        p.BombBuffer = bombPressed ? Config.BombBufferTicks + 1 : Math.Max(0, p.BombBuffer - 1);
        if (bombPressed) p.BombInput = input;
        if (p.BombBuffer > 0 && !wasStunned) TryPlaceBomb(p, p.BombInput);
    }

    private bool InHostileZone(PlayerState p) =>
        _zones.Exists(z => z.OwnerId != p.Id && !Teams.Allied(_players[z.OwnerId], p) && z.Pos.DistanceTo(p.Motion.Center) <= Professions.ZoneRadius);

    private void UseSkill(PlayerState p, Buttons input)
    {
        p.Motion.SkillBuffer = 0;
        Vec2 from = p.Motion.Center;
        switch (p.Profession)
        {
            case Profession.TalismanAdept:
                List<BombState> mine = _bombs.FindAll(b => b.OwnerId == p.Id);
                if (mine.Count == 0) return; // 沒有爆竹時不浪費冷卻
                int fuse = Professions.TalismanFuseTicks(Foes(p));
                foreach (BombState b in mine) b.Fuse = Math.Min(b.Fuse, fuse);
                break;
            case Profession.FormationMaster:
                _zones.Add(new() { Id = _nextEntityId++, OwnerId = p.Id, Pos = p.Motion.Center, TicksLeft = Professions.ZoneTicks });
                break;
            case Profession.FortuneTeller:
                p.Ward = Professions.WardTicks;
                break;
            case Profession.Commoner:
                break; // 翻滾由 PlayerMotion 執行
            case Profession.ShadowPuppeteer:
                if (p.Luck < Professions.DecoyCost) return;
                p.Luck -= Professions.DecoyCost;
                Split(p);
                break;
            case Profession.NightWatchman:
                if (!Rewind(p)) return;
                break;
            case Profession.GuWitch:
                if (_traps.Count(t => t.OwnerId == p.Id) >= Professions.MaxTraps) _traps.Remove(_traps.First(t => t.OwnerId == p.Id));
                _traps.Add(new()
                {
                    Id = _nextEntityId++, OwnerId = p.Id, Growing = Professions.TrapGrowTicks, Life = Professions.TrapLifeTicks,
                    Body = new() { Pos = p.Motion.Pos - new Vec2(0, TrapState.Radius) },
                });
                break;
            case Profession.Carpenter:
                if (!Build(p, input)) return;
                break;
        }
        p.Motion.SkillCooldown = (ushort)p.Profession.Info().CooldownTicks;
        // 更夫的是原本站的地方，回到哪裡看他人在哪就知道
        _events.Add(new(EventKind.SkillUsed, from, p.Id, -1, (int)p.Profession));
    }

    private static void Remember(PlayerState p)
    {
        if (p.Profession != Profession.NightWatchman) return;
        p.Trail.Enqueue(p.Motion.Pos);
        if (p.Trail.Count > Professions.RewindTicks + 1) p.Trail.Dequeue();
    }

    /// <summary>回到幾秒前站的地方。那裡後來立了木牆時，改到之後第一個站得下的位置。</summary>
    private bool Rewind(PlayerState p)
    {
        if (p.Trail.FirstOrDefault(at => PlayerMotion.Fits(at, Ground), p.Motion.Pos) is var back && back.DistanceTo(p.Motion.Pos) < Professions.RewindLeast) return false;
        p.Motion.Pos = back;
        p.Motion.Vel = Vec2.Zero;
        p.Motion.OnGround = false;
        p.Motion.Coyote = p.Motion.DropThrough = 0;
        p.Trail.Clear();
        return true;
    }

    /// <summary>木匠動工。擋在牆的位置上的人與東西會被推到旁邊，推不開就不蓋。</summary>
    private bool Build(PlayerState p, Buttons input)
    {
        if (WorkSite.Plan(p.Motion, input, Ground) is not { } site) return false;
        if (site.Kind == WorkKind.Wall && !ClearSite(site)) return false;
        if (_works.Count(w => w.OwnerId == p.Id) >= Professions.MaxWorks) _works.Remove(_works.First(w => w.OwnerId == p.Id));
        _works.Add(new() { Id = _nextEntityId++, OwnerId = p.Id, Site = site, TicksLeft = Professions.WorkTicks });
        Reshape();
        return true;
    }

    private void Reshape() => Ground = WorkSite.Apply(Map, _works.Select(w => w.Site));

    private bool ClearSite(WorkSite site)
    {
        const float half = PlayerMotion.HalfWidth;
        ArenaMap after = WorkSite.Apply(Ground, [site]);
        float left = site.X * ArenaMap.TileSize, right = left + ArenaMap.TileSize;
        var moves = new List<(PlayerState Who, Vec2 To)>();
        foreach (PlayerState b in _players.Concat(_decoys.Select(d => d.Body)))
        {
            Vec2 at = b.Motion.Pos;
            if (PlayerMotion.Fits(at, after)) continue;
            Vec2 near = at with { X = left - half }, far = at with { X = right + half };
            if (at.X > (left + right) / 2) (near, far) = (far, near);
            if (!PlayerMotion.Fits(near, after)) near = far;
            if (!PlayerMotion.Fits(near, after)) return false;
            moves.Add((b, near));
        }
        foreach ((PlayerState who, Vec2 to) in moves) who.Motion.Pos = to;
        foreach (BombState b in _bombs) Nudge(ref b.Body, BombState.Radius);
        foreach (LuckOrb o in _orbs) Nudge(ref o.Body, LuckOrb.Radius);
        foreach (BagState b in _bags) Nudge(ref b.Body, BagState.Radius);
        if (Bowl != null) Nudge(ref Bowl.Body, BowlState.Radius);
        foreach (TrapState t in _traps) Nudge(ref t.Body, TrapState.Radius);
        return true;

        void Nudge(ref Body body, float radius)
        {
            Vec2 at = body.Pos;
            if (at.X + radius <= left || at.X - radius >= right || !site.Tiles().Any(c => c.Y == ArenaMap.ToTile(at.Y))) return;
            float near = left - radius, far = right + radius;
            if (at.X > (left + right) / 2) (near, far) = (far, near);
            // 兩邊都是牆時留在原地，牆倒了就會掉出來
            foreach (float x in (float[])[near, far])
                if (!after.SolidAt(x - radius + .01f, at.Y) && !after.SolidAt(x + radius - .01f, at.Y)) { body.Pos = at with { X = x }; return; }
        }
    }

    private void StepWorks()
    {
        foreach (WorkState w in _works) w.TicksLeft--;
        if (_works.RemoveAll(w => w.TicksLeft <= 0) > 0) Reshape();
    }

    /// <summary>爆炸碰得到的木牆與木台會垮掉，所以一面牆只擋得住一次。</summary>
    private void Smash(IReadOnlyList<BombState> due)
    {
        bool any = false;
        for (int i = _works.Count - 1; i >= 0; i--)
        {
            WorkSite site = _works[i].Site;
            if (site.Kind == WorkKind.Gap) continue;
            // 看原本的場地：木作自己不算遮蔽，否則永遠炸不到自己
            BombState? by = due.FirstOrDefault(b => site.Tiles().Any(c => WorkSite.Center(c) is var at && at.DistanceTo(b.Body.Pos) <= Config.Blast(b.Trick) && Map.BlastPasses(b.Body.Pos, at, Fallen)));
            if (by == null) continue;
            _events.Add(new(EventKind.WorkBroken, WorkSite.Center(site.At(site.Count / 2)), _works[i].OwnerId, by.OwnerId, (int)site.Kind));
            _works.RemoveAt(i);
            any = true;
        }
        if (any) Reshape();
    }

    private void StepTraps()
    {
        for (int i = _traps.Count - 1; i >= 0; i--)
        {
            TrapState t = _traps[i];
            t.Body.Step(Ground, TrapState.Radius, 0, tick: Tick);
            t.Life--;
            if (t.Growing > 0) t.Growing--;
            else if (_players.Find(p => Steps(p, t)) is { } victim) Spring(victim, t);
            // 分身踩到也會中，否則一走過去就知道是假的
            else if (_decoys.Find(d => Steps(d.Body, t)) is { } decoy) Spring(decoy.Body, t);
            if (t.Life <= 0) _traps.RemoveAt(i);
        }
    }

    private bool Steps(PlayerState p, TrapState t) =>
        p.Id != t.OwnerId && !Teams.Allied(_players[t.OwnerId], p) && DistanceToBody(p, t.Body.Pos) <= PlayerMotion.HalfWidth + TrapState.Touch;

    private void Spring(PlayerState victim, TrapState t)
    {
        victim.Motion.Slow = Professions.TrapSlowTicks;
        t.Life = 0;
        _events.Add(new(EventKind.TrapSprung, t.Body.Pos, victim.Id, t.OwnerId));
    }

    /// <summary>分身從本尊身上分出來，之後各走各的。</summary>
    private void Split(PlayerState p)
    {
        var body = new PlayerState { Id = p.Id, Name = p.Name, Team = p.Team, Motion = p.Motion, Luck = p.Luck };
        var decoy = new DecoyState { Id = _nextEntityId++, Body = body, TicksLeft = Professions.DecoyTicks };
        decoy.Shown = body;
        // 這一刻兩個身體疊在一起，換不換位子都看不出來；抱著聚寶盆的一定是本尊，不必藏
        if (Bowl?.HolderId != p.Id && _decoyRng.Range(0, 1) == 0) SwapShown(p, p, decoy);
        _decoys.Add(decoy);
    }

    /// <summary>把放著 <paramref name="body"/> 的位子和 <paramref name="with"/> 的位子對調。</summary>
    private void SwapShown(PlayerState owner, PlayerState body, DecoyState with)
    {
        if (with.Shown == body) return;
        if (owner.Shown == body) owner.Shown = with.Shown;
        else _decoys.Find(d => d.Shown == body)!.Shown = with.Shown;
        with.Shown = body;
    }

    /// <summary>本尊做了分身做不到的事，誰都看得出是他，不必再藏。</summary>
    private void Reveal(PlayerState p)
    {
        if (p.Shown == p) return;
        _decoys.Find(d => d.Shown == p)!.Shown = p.Shown;
        p.Shown = p;
    }

    private void StepDecoys()
    {
        foreach (DecoyState d in _decoys)
        {
            PlayerState body = d.Body;
            body.Luck = _players[d.OwnerId].Luck;
            body.Motion.SpeedPercent = InHostileZone(body) ? Professions.ZoneSpeedPercent : (byte)100;
            // 只會移動：不能放爆竹，也不能再分身
            PlayerMotion.Step(ref body.Motion, d.Input & ~(Buttons.Bomb | Buttons.Skill), Ground, Tick);
            d.TicksLeft--;
        }
        for (int i = _decoys.Count - 1; i >= 0; i--)
            if (_decoys[i].TicksLeft <= 0) Vanish(_decoys[i], -1);
    }

    /// <param name="by">炸掉它的人；時間到則是 -1。</param>
    private void Vanish(DecoyState d, int by)
    {
        // 先讓它回到自己的位子，留下來的位子才都有身體
        PlayerState owner = _players[d.OwnerId];
        SwapShown(owner, d.Body, d);
        _decoys.Remove(d);
        _events.Add(new(EventKind.DecoyGone, d.Body.Motion.Center, d.OwnerId, by));
    }

    private void StepZones()
    {
        foreach (ZoneState z in _zones)
        {
            z.TicksLeft--;
            foreach (LuckOrb o in _orbs)
            {
                Vec2 to = z.Pos - o.Body.Pos;
                float d = to.Length;
                if (d > Professions.ZoneRadius || d < 4 || !Ground.HasLineOfSight(z.Pos, o.Body.Pos)) continue;
                // 抵銷這一 tick 的重力，讓氣運浮起來往陣心飄
                o.Body.Vel = to * (Professions.ZonePull / d) - new Vec2(0, PlayerMotion.Gravity * MatchConfig.Dt);
            }
        }
        _zones.RemoveAll(z => z.TicksLeft <= 0);
    }

    public int BombLimit(PlayerState p) => BombLimit(Config, p.Profession);
    public static int BombLimit(MatchConfig rules, Profession profession) =>
        rules.MaxActiveBombs + (profession == Profession.Commoner ? Professions.ExtraBombsCommoner : 0);

    private void TryPlaceBomb(PlayerState p, Buttons input)
    {
        if (p.BombCooldown > 0 || p.ActiveBombs >= BombLimit(p)) return;
        Reveal(p);
        p.BombCooldown = Config.BombCooldownTicks;
        p.BombBuffer = 0;
        Trick trick = p.Trick;
        p.Trick = Trick.None;
        foreach ((Body body, int fuse) in Tricks.Launch(trick, p.Motion, input, Ground, Config))
        {
            p.ActiveBombs++;
            _bombs.Add(new() { Id = _nextEntityId++, OwnerId = p.Id, Trick = trick, Fuse = fuse, Body = body });
            _events.Add(new(EventKind.BombPlaced, body.Pos, p.Id, -1, (int)trick));
        }
    }

    private void StepBombs()
    {
        foreach (BombState b in _bombs)
        {
            Tricks.Step(b.Trick, ref b.Body, Ground, Tick);
            b.Fuse--;
            if (b.Trick == Trick.Rocket && _players.Exists(p => p.Id != b.OwnerId && !Teams.Allied(_players[b.OwnerId], p) && p.CanBeHit && DistanceToBody(p, b.Body.Pos) <= Tricks.RocketTouch)
                || b.Trick == Trick.Rocket && _decoys.Exists(d => d.OwnerId != b.OwnerId && !Teams.Allied(_players[b.OwnerId], d.Body) && DistanceToBody(d.Body, b.Body.Pos) <= Tricks.RocketTouch)) b.Fuse = 0;
        }
        // 先取出本 tick 所有到期者，依 Id 順序結算；連鎖只縮短引信，下幾 tick 才爆
        List<BombState> due = _bombs.FindAll(b => b.Fuse <= 0);
        if (due.Count == 0) return;
        _bombs.RemoveAll(b => b.Fuse <= 0);
        foreach (BombState b in due) Explode(b);
        // 同一 tick 的爆炸都算完才倒，結果才不會隨結算順序改變
        foreach (BombState b in due) Topple(b.Body.Pos, Config.Blast(b.Trick));
        Smash(due);
    }

    private void Topple(Vec2 at, float radius)
    {
        for (int i = 0; i < _screenDown.Length; i++)
        {
            if (_screenDown[i] > 0 || !BlastHitsScreen(at, i, radius)) continue;
            _screenDown[i] = Config.ScreenDownTicks;
            Fallen |= (byte)(1 << i);
        }
    }

    /// <summary>屏風的上、中、下任一段在半徑內，而且中間沒有牆。</summary>
    private bool BlastHitsScreen(Vec2 at, int screen, float radius)
    {
        for (int row = -1; row <= 1; row++)
        {
            Vec2 part = Map.Screens[screen] + new Vec2(0, row * ArenaMap.TileSize);
            if (part.DistanceTo(at) <= radius && Ground.HasLineOfSight(at, part)) return true;
        }
        return false;
    }

    private void StepScreens()
    {
        for (int i = 0; i < _screenDown.Length; i++)
            if (_screenDown[i] > 0 && --_screenDown[i] == 0) Fallen &= (byte)~(1 << i);
    }

    private void Explode(BombState b)
    {
        Vec2 at = b.Body.Pos;
        PlayerState owner = _players[b.OwnerId];
        owner.ActiveBombs--;
        float radius = Config.Blast(b.Trick);
        _events.Add(new(EventKind.Exploded, at, b.OwnerId, -1, (int)b.Trick));
        foreach (BombState other in _bombs)
            if (other.Body.Pos.DistanceTo(at) <= radius && Ground.BlastPasses(at, other.Body.Pos, Fallen))
                other.Fuse = Math.Min(other.Fuse, Config.ChainFuseTicks);
        foreach (PlayerState p in _players)
            if (p.CanBeHit && !Teams.Allied(owner, p) && BlastReaches(at, p.Motion.Pos, radius))
                Hit(p, owner, at);
        // 分身只是散掉，不算命中，也掉不出氣運。自己的爆竹一樣會炸散自己的分身
        foreach (DecoyState d in _decoys.FindAll(d => !Teams.Allied(owner, _players[d.OwnerId]) && BlastReaches(at, d.Body.Motion.Pos, radius)))
            Vanish(d, b.OwnerId);
        _traps.RemoveAll(t => t.Body.Pos.DistanceTo(at) <= radius && Ground.BlastPasses(at, t.Body.Pos, Fallen));
    }

    /// <summary>爆炸是否碰得到站在 feet 的玩家：碰撞框在半徑內，且頭、胸、腳任一點沒被牆或屏風擋住。</summary>
    public bool BlastReaches(Vec2 at, Vec2 feet, float radius) => BlastReaches(Ground, at, feet, radius, Fallen);

    public static bool BlastReaches(ArenaMap map, Vec2 at, Vec2 feet, float radius, byte fallen = 0)
    {
        Vec2 nearest = new(
            Math.Clamp(at.X, feet.X - PlayerMotion.HalfWidth, feet.X + PlayerMotion.HalfWidth),
            Math.Clamp(at.Y, feet.Y - PlayerMotion.Height, feet.Y));
        if (nearest.DistanceTo(at) > radius) return false;
        for (int i = 0; i < 3; i++)
            if (map.BlastPasses(at, new(feet.X, feet.Y - 3 - i * 9), fallen)) return true;
        return false;
    }

    private void Hit(PlayerState p, PlayerState attacker, Vec2 from)
    {
        Reveal(p);
        if (p.Ward > 0)
        {
            p.Ward = 0;
            p.Protect = Config.ProtectTicks;
            _events.Add(new(EventKind.Warded, p.Motion.Center, p.Id, attacker.Id));
            return;
        }
        int drop = LuckMath.DropAmount(p.Luck, Config.DropPercent);
        p.Luck -= drop;
        p.LuckLost += drop;
        p.HitsTaken++;
        if (attacker != p) attacker.HitsLanded++;

        Vec2 center = p.Motion.Center;
        float side = center.X >= from.X ? 1 : -1;
        p.Motion.Stun = (byte)(Config.StunTicks * Professions.StunPercent(p.Profession, Foes(p)) / 100);
        p.Motion.Vel = new(side * Config.KnockbackSpeed, -Config.KnockbackSpeed * .9f);
        p.Motion.OnGround = false;
        p.Motion.JumpBuffer = p.Motion.Coyote = p.Motion.SkillBuffer = 0;

        foreach (int value in LuckMath.Split(drop, Config.MaxDropOrbs))
            _orbs.Add(new()
            {
                Id = _nextEntityId++, Value = value, Natural = false,
                PickupDelay = Config.DropPickupDelayTicks, Life = Config.DropLifeTicks,
                Body = new() { Pos = center, Vel = new(_rng.Range(-190f, 190f), _rng.Range(-300f, -120f)) },
            });
        if (p.Trick != Trick.None)
        {
            // 還沒用掉的福袋也會被炸掉，誰都能撿
            DropBag(p.Trick, center, new(_rng.Range(-120f, 120f), -260), Config.DropPickupDelayTicks);
            p.Trick = Trick.None;
        }
        if (Bowl?.HolderId == p.Id)
        {
            // 往炸過來的反方向高高拋起，抱的人僵直著，搶不回來
            Bowl.HolderId = -1;
            Bowl.PickupDelay = Config.DropPickupDelayTicks;
            Bowl.Body = new() { Pos = center, Vel = new(side * _bagRng.Range(40f, 160f), -300) };
        }
        _events.Add(new(EventKind.PlayerHit, center, p.Id, attacker.Id, drop));
    }

    private void StepOrbs()
    {
        foreach (LuckOrb o in _orbs)
        {
            o.Body.Step(Ground, LuckOrb.Radius, .5f, tick: Tick);
            if (o.PickupDelay > 0) o.PickupDelay--;
            o.Life--;
        }
        _orbs.RemoveAll(o => o.Life <= 0);
    }

    /// <summary>一顆氣運只有一個得主：最近者；等距時氣運較少者；再相同時 Id 較小者。</summary>
    private void ResolvePickups()
    {
        _bodies.Clear();
        _bodies.AddRange(_players);
        foreach (DecoyState d in _decoys) _bodies.Add(d.Body);
        for (int i = _orbs.Count - 1; i >= 0; i--)
        {
            LuckOrb orb = _orbs[i];
            if (orb.PickupDelay > 0) continue;
            PlayerState? winner = null;
            float best = float.MaxValue;
            // 分身撿到的算本尊的；對手看到誰去撿都一樣，看不出真假
            foreach (PlayerState p in _bodies)
            {
                if (p.Stunned) continue;
                float d = DistanceToBody(p, orb.Body.Pos);
                if (d > PickupRadius(p)) continue;
                if (winner == null || d < best || (d == best && p.Luck < winner.Luck)) { winner = p; best = d; }
            }
            if (winner == null) continue;
            winner = _players[winner.Id];
            winner.Luck += orb.Value;
            winner.LuckCollected += orb.Value;
            _orbs.RemoveAt(i);
            _events.Add(new(EventKind.LuckPicked, orb.Body.Pos, winner.Id, -1, orb.Value));
        }
    }

    private int Foes(PlayerState p) => _players.Count(q => q != p && !Teams.Allied(p, q));

    private float PickupRadius(PlayerState p) =>
        Config.PickupRadius * Professions.PickupPercent(p.Profession) / 100;

    /// <summary>到身體中軸線段的距離，站在旁邊與跳過上方都合理。</summary>
    private static float DistanceToBody(PlayerState p, Vec2 at)
    {
        Vec2 feet = p.Motion.Pos;
        return at.DistanceTo(new(feet.X, Math.Clamp(at.Y, feet.Y - PlayerMotion.Height, feet.Y)));
    }

    private void StepNatural()
    {
        if (Map.LuckSpawns.Count == 0) return;
        _naturalTimer--;
        if (_naturalPoint < 0 && _naturalTimer <= Math.Max(Professions.ForesightTicks, Config.NaturalWarningTicks))
            _naturalPoint = _rng.Range(0, Map.LuckSpawns.Count - 1);
        if (_naturalTimer == Config.NaturalWarningTicks)
            _events.Add(new(EventKind.NaturalWarning, Map.LuckSpawns[_naturalPoint]));
        if (_naturalTimer > 0) return;

        Vec2 at = Map.LuckSpawns[_naturalPoint];
        int amount = _rng.Range(Config.NaturalLuckMin, Config.NaturalLuckMax);
        for (int i = 0; i < amount; i++)
            _orbs.Add(new()
            {
                Id = _nextEntityId++, Value = 1, Natural = true, Life = Config.NaturalLifeTicks,
                Body = new() { Pos = at, Vel = new(_rng.Range(-90f, 90f), _rng.Range(-200f, -60f)) },
            });
        _events.Add(new(EventKind.NaturalSpawned, at, -1, -1, amount));
        _naturalPoint = -1;
        _naturalTimer = _rng.Range(Config.NaturalIntervalMinTicks, Config.NaturalIntervalMaxTicks);
    }

    private void DropBag(Trick trick, Vec2 at, Vec2 velocity, int delay) => _bags.Add(new()
    {
        Id = _nextEntityId++, Trick = trick, PickupDelay = delay, Life = Config.BagLifeTicks, Body = new() { Pos = at, Vel = velocity },
    });

    /// <summary>福袋的移動、撿取與補充。手上已經有一個的人不能再撿，留給別人。</summary>
    private void StepBags()
    {
        foreach (BagState b in _bags)
        {
            b.Body.Step(Ground, BagState.Radius, .3f, tick: Tick);
            if (b.PickupDelay > 0) b.PickupDelay--;
            b.Life--;
            if (b.PickupDelay > 0 || b.Life <= 0) continue;
            PlayerState? winner = _players.Where(p => !p.Stunned && p.Trick == Trick.None && DistanceToBody(p, b.Body.Pos) <= Config.PickupRadius)
                .MinBy(p => (DistanceToBody(p, b.Body.Pos), p.Luck, p.Id));
            if (winner == null) continue;
            Reveal(winner);
            winner.Trick = b.Trick;
            b.Life = 0;
            _events.Add(new(EventKind.BagPicked, b.Body.Pos, winner.Id, -1, (int)b.Trick));
        }
        _bags.RemoveAll(b => b.Life <= 0);

        if (Config.TrickRefillTicks > 0)
            foreach (PlayerState p in _players)
            {
                p.EmptyHanded = p.Trick == Trick.None ? p.EmptyHanded + 1 : 0;
                if (p.EmptyHanded >= Config.TrickRefillTicks) (p.Trick, p.EmptyHanded) = (RandomTrick(), 0);
            }

        if (Config.BagTicksPerPlayer <= 0 || Map.LuckSpawns.Count == 0 || --_bagTimer > 0) return;
        _bagTimer = Config.BagTicksPerPlayer / _players.Count * _bagRng.Range(80, 120) / 100;
        Vec2 at = Map.LuckSpawns[_bagRng.Range(0, Map.LuckSpawns.Count - 1)];
        Trick trick = RandomTrick();
        if (_bags.Count >= Config.MaxBags) return;
        DropBag(trick, at, Vec2.Zero, 0);
        _events.Add(new(EventKind.BagSpawned, at));
    }

    /// <summary>聚寶盆的出現、撿取與生財。生財記成撿到氣運，結算與音效都照舊。</summary>
    private void StepBowl()
    {
        if (Config.BowlPayTicks <= 0 || Map.LuckSpawns.Count == 0) return;
        if (Bowl == null)
        {
            if (--_bowlTimer <= 0) Bowl = new() { Body = new() { Pos = Map.LuckSpawns[_bagRng.Range(0, Map.LuckSpawns.Count - 1)] } };
            return;
        }
        if (Bowl.HolderId >= 0)
        {
            PlayerState holder = _players[Bowl.HolderId];
            Bowl.Body.Pos = holder.Motion.Center;
            if (++Bowl.Held % Config.BowlPayTicks > 0) return;
            holder.Luck += BowlState.Pay;
            holder.LuckCollected += BowlState.Pay;
            _events.Add(new(EventKind.LuckPicked, Bowl.Body.Pos, holder.Id, -1, BowlState.Pay));
            return;
        }
        Bowl.Body.Step(Ground, BowlState.Radius, .3f, tick: Tick);
        if (Bowl.PickupDelay > 0) { Bowl.PickupDelay--; return; }
        if (_players.Where(p => !p.Stunned && DistanceToBody(p, Bowl.Body.Pos) <= Config.PickupRadius).MinBy(p => (DistanceToBody(p, Bowl.Body.Pos), p.Luck, p.Id)) is { } taker)
        {
            Reveal(taker);
            (Bowl.HolderId, Bowl.Held, Bowl.Idle) = (taker.Id, 0, 0);
        }
        else if (++Bowl.Idle >= Config.BowlIdleTicks) (Bowl, _bowlTimer) = (null, 1);
    }

    private Trick RandomTrick() => (Trick)_bagRng.Range(1, Tricks.Names.Count - 1);

    public List<RankEntry> Ranking() => Rankings.Build(_players.Select(p => (p.Id, p.Name, p.Luck)));

    /// <summary>場上總氣運（持有加地面），用來驗證沒有憑空增減。</summary>
    public int TotalLuck => _players.Sum(p => p.Luck) + _orbs.Sum(o => o.Value);
}
