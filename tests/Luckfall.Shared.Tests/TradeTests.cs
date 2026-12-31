using Luckfall.Shared;

namespace Luckfall.Tests;

/// <summary>更夫的倒更、蠱師的蠱罐、木匠的木作。</summary>
public class TradeTests
{
    private const Profession Watchman = Profession.NightWatchman, Witch = Profession.GuWitch, Carpenter = Profession.Carpenter, Plain = Profession.TalismanAdept;
    private const int S = ArenaMap.TileSize, FloorRow = 12;

    /// <summary>空曠的房間，左邊 (4..8, 8) 有一塊平台。</summary>
    private static readonly ArenaMap Room = new("空房",
        [.. Enumerable.Range(0, FloorRow + 1).Select(y => y switch
        {
            0 => "P" + "L" + new string('.', 28),
            8 => "#...=====" + new string('.', 20) + "#",
            FloorRow => new string('#', 30),
            _ => "#" + new string('.', 28) + "#",
        })], Maps.Courtyard);

    private static MatchSim Start(Profession[] cast, float[] columns, int[]? teams = null, int row = FloorRow)
    {
        var sim = new MatchSim(Room, [.. cast.Select((_, i) => $"{i}")], 1, new() { CountdownTicks = 1, NaturalFirstDelayTicks = 99999, BagFirstDelayTicks = 99999 }, cast, teams);
        sim.Step([]);
        for (int i = 0; i < cast.Length; i++)
        {
            ref MotionState m = ref sim.Players[i].Motion;
            (m.Pos, m.Vel, m.OnGround, m.Facing) = (new(columns[i] * S, row * S), Vec2.Zero, true, 1);
            sim.Players[i].Trail.Clear();
        }
        return sim;
    }

    private static void Run(MatchSim sim, int ticks, params Buttons[] keys)
    {
        for (int i = 0; i < ticks; i++) sim.Step(keys);
    }

    private static MatchSnapshot Read(MatchSim sim, int viewer) =>
        Wire.ReadSnapshot(Wire.Open(Wire.Snapshot(MatchSnapshot.Capture(sim, viewer), 0, sim.Players[viewer].Motion)).Body, [.. sim.Players.Select(p => new PlayerCard(p.Name, p.Profession))]).State;

    // ── 更夫 ──

    [Fact]
    public void Rewinding_returns_to_where_he_stood_three_seconds_ago()
    {
        MatchSim sim = Start([Watchman, Plain], [5, 27]);
        var walked = new List<Vec2>();
        for (int i = 0; i < 160; i++)
        {
            sim.Step([i % 40 < 25 ? Buttons.Right : Buttons.Jump]);
            walked.Add(sim.Players[0].Motion.Pos);
        }
        sim.Step([Buttons.Skill]);
        Assert.InRange(walked.IndexOf(walked.MinBy(p => p.DistanceTo(sim.Players[0].Motion.Pos))), 160 - Professions.RewindTicks - 1, 160 - Professions.RewindTicks + 1);
        Assert.True(sim.Players[0].Motion.SkillCooldown > 0);
        Assert.Equal(Vec2.Zero, sim.Players[0].Motion.Vel);
    }

    [Fact]
    public void Standing_still_does_not_waste_the_rewind()
    {
        MatchSim sim = Start([Watchman, Plain], [5, 27]);
        Run(sim, 100);
        Run(sim, 2, Buttons.Skill);
        Assert.Equal(0, sim.Players[0].Motion.SkillCooldown);
    }

    [Fact]
    public void Rewinding_escapes_a_blast_but_not_while_stunned()
    {
        MatchSim sim = Start([Watchman, Plain], [5, 27]);
        Run(sim, 40, Buttons.Right);
        sim.Players[0].Motion.Stun = 10;
        sim.Step([Buttons.Skill]);
        Assert.DoesNotContain(sim.Events, e => e.Kind == EventKind.SkillUsed);
        Run(sim, 15);
        Run(sim, 2, Buttons.Bomb);
        Run(sim, 2, Buttons.Skill);
        while (sim.Bombs.Count > 0) sim.Step([]);
        Assert.Equal(0, sim.Players[0].HitsTaken);
    }

    [Fact]
    public void A_wall_built_on_the_old_spot_moves_the_landing()
    {
        MatchSim sim = Start([Watchman, Carpenter], [8, 6.5f]);
        Run(sim, 40, Buttons.Right);
        sim.Step([Buttons.None, Buttons.Skill]);
        Assert.False(PlayerMotion.Fits(new(8 * S, FloorRow * S), sim.Ground));
        sim.Step([Buttons.Skill]);
        Assert.Contains(sim.Events, e => e is { Kind: EventKind.SkillUsed, PlayerId: 0 });
        Assert.True(PlayerMotion.Fits(sim.Players[0].Motion.Pos, sim.Ground));
        Assert.InRange(sim.Players[0].Motion.Pos.X, 8 * S, 12 * S);
    }

    // ── 蠱師 ──

    [Fact]
    public void A_ready_gu_jar_slows_the_foe_who_steps_on_it()
    {
        MatchSim sim = Start([Witch, Plain], [10, 20]);
        sim.Step([Buttons.Skill]);
        Assert.Single(sim.Traps);
        Run(sim, Professions.TrapGrowTicks + 1, Buttons.Left);
        bool sprung = false;
        for (int i = 0; i < 90 && !sprung; i++)
        {
            sim.Step([Buttons.None, Buttons.Left]);
            sprung = sim.Events.Any(e => e is { Kind: EventKind.TrapSprung, PlayerId: 1, OtherId: 0 });
        }
        Assert.True(sprung);
        Assert.Empty(sim.Traps);
        Assert.True(MatchSnapshot.Capture(sim, 0).Players[1].Slowed);
        float Dash(Buttons way)
        {
            Vec2 from = sim.Players[1].Motion.Pos;
            Run(sim, 20, Buttons.None, way);
            return from.DistanceTo(sim.Players[1].Motion.Pos);
        }
        float slow = Dash(Buttons.Right);
        Run(sim, Professions.TrapSlowTicks);
        Assert.False(MatchSnapshot.Capture(sim, 0).Players[1].Slowed);
        Assert.InRange(slow / Dash(Buttons.Left), .3f, .55f);
    }

    [Fact]
    public void The_witch_and_her_teammates_walk_over_gu_jars_safely()
    {
        MatchSim sim = Start([Witch, Plain, Plain], [10, 10.5f, 27], [Teams.Red, Teams.Red, Teams.Blue]);
        sim.Step([Buttons.Skill]);
        Run(sim, 60);
        Assert.Single(sim.Traps);
        Assert.All(sim.Players, p => Assert.Equal(0, p.Motion.Slow));
    }

    [Fact]
    public void The_fourth_gu_jar_replaces_the_oldest()
    {
        MatchSim sim = Start([Witch, Plain], [5, 27]);
        var ids = new List<int>();
        for (int i = 0; i < Professions.MaxTraps + 1; i++)
        {
            Run(sim, 2, Buttons.Skill);
            ids.Add(sim.Traps[^1].Id);
            while (sim.Players[0].Motion.SkillCooldown > 0) sim.Step([]);
        }
        Assert.Equal(ids.Skip(1), sim.Traps.Select(t => t.Id));
    }

    /// <summary>看不到的蠱罐連封包裡都沒有，改客戶端也偷看不到。</summary>
    [Fact]
    public void Foes_only_receive_gu_jars_they_are_close_to()
    {
        MatchSim sim = Start([Witch, Plain, Plain], [10, 20, 26], [Teams.Red, Teams.Blue, Teams.Red]);
        sim.Step([Buttons.Skill]);
        // 剛種下時誰都看得到
        Assert.All((int[])[0, 1, 2], viewer => Assert.False(Assert.Single(Read(sim, viewer).Traps).Armed));
        Run(sim, Professions.TrapGrowTicks + 1);
        Assert.Empty(Read(sim, 1).Traps);
        Assert.True(Assert.Single(Read(sim, 0).Traps).Armed);
        Assert.Single(Read(sim, 2).Traps);
        sim.Players[1].Motion.Pos = new(sim.Traps[0].Body.Pos.X + Professions.TrapSight - 6, FloorRow * S);
        Assert.Single(Read(sim, 1).Traps);
    }

    [Fact]
    public void Shadows_spring_gu_jars_too()
    {
        MatchSim sim = Start([Witch, Profession.ShadowPuppeteer], [6, 14]);
        sim.Step([Buttons.Skill, Buttons.Skill]);
        Run(sim, 30);
        DecoyState d = Assert.Single(sim.Decoys);
        d.Body.Motion.Pos = new(sim.Traps[0].Body.Pos.X, FloorRow * S);
        sim.Step([]);
        Assert.Empty(sim.Traps);
        Assert.True(d.Body.Motion.Slow > 0);
        Assert.Equal(0, sim.Players[1].Motion.Slow);
    }

    // ── 木匠 ──

    [Fact]
    public void A_wall_stops_people_and_one_blast_then_shatters()
    {
        MatchSim sim = Start([Carpenter, Plain], [10, 20]);
        sim.Step([Buttons.Skill]);
        WorkState wall = Assert.Single(sim.Works);
        Assert.Equal((WorkKind.Wall, 11), (wall.Site.Kind, wall.Site.X));
        Run(sim, 80, Buttons.None, Buttons.Left);
        Assert.InRange(sim.Players[1].Motion.Pos.X, 12 * S, 13 * S);
        // 在牆邊放一顆就跑開
        Run(sim, 2, Buttons.None, Buttons.Bomb);
        Run(sim, 30, Buttons.None, Buttons.Right);
        while (sim.Bombs.Count > 0) sim.Step([]);
        Assert.Contains(sim.Events, e => e is { Kind: EventKind.WorkBroken, PlayerId: 0, OtherId: 1 });
        Assert.Equal(0, sim.Players[0].HitsTaken);
        Assert.Empty(sim.Works);
        Assert.Same(sim.Map, sim.Ground);
    }

    [Fact]
    public void Works_vanish_after_eight_seconds()
    {
        MatchSim sim = Start([Carpenter, Plain], [10, 20]);
        sim.Step([Buttons.Skill]);
        Run(sim, Professions.WorkTicks - 2);
        Assert.Single(sim.Works);
        Run(sim, 2);
        Assert.Empty(sim.Works);
    }

    [Fact]
    public void In_the_air_he_builds_a_stage_to_land_on()
    {
        MatchSim sim = Start([Carpenter, Plain], [16, 27]);
        Run(sim, 10, Buttons.Jump);
        Run(sim, 2, Buttons.Jump | Buttons.Skill);
        Assert.Equal(WorkKind.Stage, Assert.Single(sim.Works).Site.Kind);
        Run(sim, 30);
        MotionState m = sim.Players[0].Motion;
        Assert.True(m.OnGround && m.Pos.Y < (FloorRow - 2) * S, $"{m.Pos}");
        Run(sim, Professions.WorkTicks);
        Assert.Equal(FloorRow * S, sim.Players[0].Motion.Pos.Y);
    }

    [Fact]
    public void Holding_down_opens_the_platform_under_everyone_on_it()
    {
        MatchSim sim = Start([Carpenter, Plain], [6.5f, 7.5f], row: 8);
        sim.Step([Buttons.Down | Buttons.Skill]);
        Assert.Equal(WorkKind.Gap, Assert.Single(sim.Works).Site.Kind);
        Run(sim, 40);
        Assert.All(sim.Players, p => Assert.Equal(FloorRow * S, p.Motion.Pos.Y));
        Run(sim, Professions.WorkTicks);
        Assert.Equal(Tile.OneWay, sim.Ground.At(6, 8));
    }

    /// <summary>拆開雲台再搭台：搭的是木板，雲散的時候不會跟著不見；別的地方的雲照舊。</summary>
    [Fact]
    public void A_stage_over_an_opened_cloud_stays_when_the_cloud_disperses()
    {
        ArenaMap map = Maps.CloudSea;
        (int x, int y) = Enumerable.Range(0, map.Height).SelectMany(y => Enumerable.Range(0, map.Width - 10).Select(x => (x, y)))
            .First(t => Enumerable.Range(0, WorkSite.Span + 1).All(i => map.CloudAt(t.x + i, t.y)));
        int gone = Enumerable.Range(0, 2000).First(t => Cloud.Gone(t, y));
        const byte all = (1 << WorkSite.Span) - 1;
        ArenaMap ground = WorkSite.Apply(map, [new(WorkKind.Gap, x, y, all), new(WorkKind.Stage, x, y, all)]);
        Assert.True(ground.PlatformAt(x, y, gone));
        Assert.False(ground.PlatformAt(x + WorkSite.Span, y, gone));
        Assert.False(map.PlatformAt(x, y, gone));
    }

    [Fact]
    public void Solid_ground_cannot_be_opened()
    {
        MatchSim sim = Start([Carpenter, Plain], [16, 27]);
        Run(sim, 2, Buttons.Down | Buttons.Skill);
        Assert.Empty(sim.Works);
        Assert.Equal(0, sim.Players[0].Motion.SkillCooldown);
    }

    /// <summary>在每張場地上亂蓋一通：沒有人、氣運或爆竹卡在木頭裡，氣運也沒有憑空增減。</summary>
    [Fact]
    public void Building_everywhere_never_buries_anything()
    {
        var problems = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.ForEach(Maps.All, map =>
        {
            var sim = new MatchSim(map, ["0", "1", "2", "3"], 7, new() { CountdownTicks = 1, MatchTicks = 4000 }, [Carpenter, Carpenter, Watchman, Witch]);
            var rng = new DetRandom(11);
            var keys = new Buttons[4];
            int built = 0, start = sim.TotalLuck;
            for (int t = 0; t < 2400; t++)
            {
                if (t % 5 == 0) for (int i = 0; i < 4; i++) keys[i] = (Buttons)(rng.Range(0, 127) & ~(int)Buttons.Bomb);
                // 不等冷卻，蓋得越密越容易出問題
                for (int i = 0; i < 4; i++) if (t % 20 == 0) sim.Players[i].Motion.SkillCooldown = 0;
                sim.Step(keys);
                built = Math.Max(built, sim.Works.Count);
                foreach (PlayerState p in sim.Players)
                    if (!PlayerMotion.Fits(p.Motion.Pos, sim.Ground)) problems.Add($"{map.Name} {t}：{p.Id} 卡在 {p.Motion.Pos}");
                foreach (LuckOrb o in sim.Orbs)
                    if (sim.Ground.At(ArenaMap.ToTile(o.Body.Pos.X), ArenaMap.ToTile(o.Body.Pos.Y)) == Tile.Solid) problems.Add($"{map.Name} {t}：氣運埋在 {o.Body.Pos}");
            }
            if (built < 3) problems.Add($"{map.Name}：幾乎沒蓋成");
        });
        Assert.Empty(problems.Take(5));
    }

    [Fact]
    public void The_packet_carries_the_same_ground()
    {
        MatchSim sim = Start([Carpenter, Plain], [6.5f, 20], row: 8);
        sim.Step([Buttons.Down | Buttons.Skill]);
        sim.Players[0].Motion.SkillCooldown = 0;
        Run(sim, 40);
        Run(sim, 2, Buttons.Skill);
        Assert.Equal(2, sim.Works.Count);
        MatchSnapshot got = Read(sim, 1);
        ArenaMap ground = got.Ground(Room);
        for (int y = 0; y < Room.Height; y++) for (int x = 0; x < Room.Width; x++) Assert.Equal(sim.Ground.At(x, y), ground.At(x, y));
        Assert.Equal(sim.Works.Select(w => (w.Id, w.OwnerId, w.Site)), got.Works.Select(w => (w.Id, w.OwnerId, w.Site)));
    }

    // ── 連線 ──

    /// <summary>隔著延遲用這三招：自己最後和伺服器站在同一個地方，更夫不會滑過整張場地。</summary>
    [Theory]
    [InlineData(Watchman, 0, 0)] [InlineData(Watchman, 4, 3)] [InlineData(Witch, 4, 3)] [InlineData(Carpenter, 0, 0)] [InlineData(Carpenter, 4, 3)]
    public void Skills_agree_with_the_server_over_a_slow_line(Profession job, int delay, int jitter)
    {
        var net = new FakeNetwork(new() { FillTo = 1, MapIndex = 0, LobbyTicks = 5, Match = new() { CountdownTicks = 5, MatchTicks = 60 * MatchConfig.TickRate } }) { Delay = delay, Jitter = jitter };
        NetClient me = net.Join("甲").Client;
        me.Pick(job);
        void Tick(Buttons input) { net.Tick(); me.Step(input); }
        for (int i = 0; i < 400 && me.Current?.Phase != MatchPhase.Playing; i++) Tick(Buttons.None);
        Assert.Equal(job, net.Host.Sim!.Players[0].Profession);
        var rng = new DetRandom(5);
        var keys = Buttons.None;
        int used = 0, slid = 0;
        for (int i = 0; i < 900; i++)
        {
            if (i % 9 == 0) keys = (Buttons)(rng.Range(0, 127) & ~(int)Buttons.Bomb);
            Vec2 before = me.Current!.Players[0].Pos;
            Tick(keys);
            used += me.Events.Count(e => e.Kind == EventKind.SkillUsed);
            // 比走路快，又不是一步到位
            float step = before.DistanceTo(me.Current.Players[0].Pos);
            if (job == Watchman && step > 40 && me.Current.Players[0].Pos.DistanceTo(net.Host.Sim.Players[0].Motion.Pos) > 90) slid++;
        }
        Assert.True(used >= 2, $"只用了 {used} 次");
        Assert.InRange(slid, 0, 1);
        for (int i = 0; i < 60; i++) Tick(Buttons.None);
        Assert.True(me.Current!.Players[0].Pos.DistanceTo(net.Host.Sim.Players[0].Motion.Pos) < .5f);
        Assert.Equal(net.Host.Sim.Works.Count, me.Current.Works.Length);
    }

    [Fact]
    public void A_full_room_of_the_new_trades_still_fits_in_a_packet()
    {
        var sim = new MatchSim(Maps.Courtyard, [.. Enumerable.Range(0, 8).Select(i => $"{i}")], 3, new() { CountdownTicks = 1 }, [.. Enumerable.Range(0, 8).Select(i => i % 2 == 0 ? Carpenter : Witch)]);
        var bots = Enumerable.Range(0, 8).Select(i => new BotBrain(i, new NavGraph(sim.Map), (ulong)i + 1)).ToArray();
        int most = 0;
        for (int t = 0; t < 1800; t++)
        {
            sim.Step([.. bots.Select(b => b.Think(sim))]);
            most = Math.Max(most, Wire.Snapshot(MatchSnapshot.Capture(sim, t % 8), 0, sim.Players[t % 8].Motion).Length);
        }
        Assert.InRange(most, 1, 1300);
    }

    [Theory]
    [InlineData("更夫", EventKind.SkillUsed, 1), InlineData("蠱師", EventKind.TrapSprung, 1), InlineData("木匠", EventKind.WorkBroken, 1), InlineData("木匠", EventKind.SkillUsed, 3)]
    public void The_demos_show_what_they_say(string name, EventKind kind, int times)
    {
        Client.Demo demo = Client.Demo.Chapters[0].Demos.Single(d => d.Name == name);
        MatchSim sim = demo.Begin();
        int seen = 0;
        for (int i = 0; i < demo.Length; i++)
        {
            demo.Step(sim, i);
            seen += sim.Events.Count(e => e.Kind == kind);
        }
        Assert.Equal(times, seen);
    }
}
