using Luckfall.Shared;

namespace Luckfall.Tests;

public class TeamTests
{
    private static readonly ArenaMap Room = new("分隊",
    [
        "##############################",
        .. Enumerable.Repeat("#............................#", 10),
        "#P..........................P#",
        "##############################",
    ]);
    private const float Floor = 12 * ArenaMap.TileSize;
    private const int R = Teams.Red, B = Teams.Blue;

    private static MatchSim Start(int[] teams, float[] x, Profession job = Profession.Commoner)
    {
        var sim = new MatchSim(Room, [.. x.Select((_, i) => $"{i}")], 1, new() { CountdownTicks = 1, BagTicksPerPlayer = 0 }, [.. x.Select(_ => job)], teams);
        for (int i = 0; i < x.Length; i++) sim.Players[i].Motion.Pos = new(x[i], Floor);
        sim.Step([]);
        return sim;
    }

    [Fact]
    public void Bomb_hits_foes_and_its_owner_but_not_teammates()
    {
        MatchSim sim = Start([R, R, B], [200, 210, 190]);
        for (int t = 0; t < sim.Config.BombFuseTicks + 2; t++) sim.Step([t == 0 ? Buttons.Bomb : Buttons.None]);
        Assert.Equal([1, 0, 1], sim.Players.Select(p => p.HitsTaken));
        Assert.Equal(1, sim.Players[0].HitsLanded);
    }

    [Fact]
    public void Without_teams_everyone_is_hit()
    {
        MatchSim sim = Start([0, 0, 0], [200, 210, 190]);
        for (int t = 0; t < sim.Config.BombFuseTicks + 2; t++) sim.Step([t == 0 ? Buttons.Bomb : Buttons.None]);
        Assert.Equal([1, 1, 1], sim.Players.Select(p => p.HitsTaken));
    }

    [Fact]
    public void Rocket_flies_past_teammates_and_stops_at_foes()
    {
        MatchSim sim = Start([R, R, B], [60, 160, 330]);
        (sim.Players[0].Trick, sim.Players[0].Motion.Facing) = (Trick.Rocket, 1);
        Vec2 at = default;
        for (int t = 0; t < 60; t++)
        {
            sim.Step([t == 0 ? Buttons.Bomb : Buttons.None]);
            foreach (GameEvent e in sim.Events) if (e.Kind == EventKind.Exploded) at = e.Pos;
        }
        Assert.InRange(at.X, 280, 340);
        Assert.Equal([0, 0, 1], sim.Players.Select(p => p.HitsTaken));
    }

    [Fact]
    public void Formation_slows_foes_but_not_teammates()
    {
        MatchSim sim = Start([R, R, B], [200, 220, 180], Profession.FormationMaster);
        sim.Step([Buttons.Skill]);
        sim.Step([]);
        Assert.Equal([100, 100, Professions.ZoneSpeedPercent], sim.Players.Select(p => (int)p.Motion.SpeedPercent));
    }

    [Theory]
    [InlineData(new[] { R }, 4, 4)]
    [InlineData(new[] { R, R, R }, 4, 6)] // 一隊三個真人，另一隊也要補到三人
    [InlineData(new[] { R, B, B }, 5, 6)]
    [InlineData(new[] { R, R, R, R, R, B }, 4, 8)] // 上限八人，補不齊也只能這樣
    [InlineData(new[] { R, B }, 8, 8)]
    public void Bots_even_out_the_sides(int[] humans, int wanted, int total) => Assert.Equal(total, Teams.Total(humans, wanted));

    /// <summary>電腦知道隊友的爆竹傷不到自己，也不會去炸隊友。兩隊人數相同時誰都可能贏。</summary>
    [Fact]
    public void Bots_fight_the_other_side_and_neither_side_is_favoured()
    {
        const int games = 80;
        int red = 0, blue = 0, foes = 0, friends = 0;
        var nav = new NavGraph(Maps.All[0]);
        for (int k = 0; k < nav.Count; k++) nav.CostTo(0, k);
        Parallel.For(0, games, g =>
        {
            int[] teams = [R, R, R, B, B, B];
            var sim = new MatchSim(Maps.All[0], [.. teams.Select((_, i) => $"{i}")], (ulong)g + 1, new() { MatchTicks = 60 * MatchConfig.TickRate },
                [.. teams.Select((_, i) => (Profession)((i % 3 + g) % 4))], teams);
            BotBrain[] bots = [.. teams.Select((_, i) => new BotBrain(i, nav, (ulong)(g * 31 + i)))];
            while (sim.Phase != MatchPhase.Finished)
            {
                sim.Step([.. bots.Select(b => b.Think(sim))]);
                foreach (GameEvent e in sim.Events)
                    if (e.Kind == EventKind.PlayerHit && e.PlayerId != e.OtherId) Interlocked.Increment(ref teams[e.PlayerId] == teams[e.OtherId] ? ref friends : ref foes);
            }
            int lead = sim.Players.Sum(p => p.Team == R ? p.Luck : -p.Luck);
            if (lead > 0) Interlocked.Increment(ref red); else if (lead < 0) Interlocked.Increment(ref blue);
        });
        Assert.Equal(0, friends);
        Assert.True(foes / (float)games > 6, $"平均只命中 {foes / (float)games:F1} 次");
        Assert.InRange(red / (float)(red + blue), .3f, .7f);
    }

    private sealed class Lan
    {
        private readonly Dictionary<int, NetClient> _clients = [];
        public readonly List<MatchReport> Reports = [];
        public readonly MatchHost Host;

        public Lan(HostConfig config) => Host = new(config, 5)
        {
            Send = (c, packet, _) => _clients.GetValueOrDefault(c)?.Receive(packet), Kick = _ => { }, MatchEnded = r => Reports.Add(r),
        };

        public NetClient Join()
        {
            int c = _clients.Count + 1;
            var client = new NetClient($"客{c}", 0, Profession.Commoner) { Send = (p, _) => Host.Receive(c, p) };
            _clients[c] = client;
            Host.Connected(c);
            client.Connected();
            return client;
        }

        public void Tick(int n) { for (int i = 0; i < n; i++) { Host.Tick(); foreach (NetClient c in _clients.Values) c.Step(Buttons.None); } }
    }

    private static readonly HostConfig Short = new() { MapIndex = 0, Match = new() { CountdownTicks = 5, MatchTicks = 60 }, Start = LobbyStart.HostReady };

    [Fact]
    public void Lobby_splits_people_and_lets_them_switch()
    {
        var lan = new Lan(Short);
        NetClient a = lan.Join(), b = lan.Join(), c = lan.Join();
        Assert.All(a.Lobby!.Seats, s => Assert.Equal(Teams.None, s.Team));
        b.SetRoom(b.Lobby!.Settings with { Teamed = true });
        Assert.False(a.Lobby.Settings.Teamed); // 不是房主
        a.SetRoom(a.Lobby.Settings with { Teamed = true, FillTo = 4 });
        Assert.Equal([R, B, R], c.Lobby!.Seats.Select(s => s.Team));
        b.SetReady(true);
        b.PickSide(R);
        Assert.Equal([R, R, R], a.Lobby.Seats.Select(s => s.Team));
        Assert.False(a.Lobby.Seats[1].Ready); // 換隊等於重新考慮

        foreach (NetClient n in (NetClient[])[a, b, c]) n.SetReady(true);
        lan.Tick(8);
        Assert.All((NetClient[])[a, b, c], n => Assert.Equal([R, R, R, B, B, B], n.Current!.Players.Select(p => p.Team)));
        Assert.Equal(300, a.Current!.TeamLuck(B));

        // 晚到的人接手電腦，就在那一隊
        NetClient late = lan.Join();
        lan.Tick(3);
        Assert.Equal(B, late.Current!.Players[late.LocalId].Team);
        lan.Tick(80);
        MatchReport report = Assert.Single(lan.Reports);
        Assert.True(report.Casual);
        Assert.Contains("分隊", report.Why);
        Assert.Equal(3, report.Players.Count(p => p.Team == B));
    }

    [Fact]
    public void Host_deals_new_sides_for_those_who_play()
    {
        var lan = new Lan(Short);
        NetClient a = lan.Join(), b = lan.Join(), c = lan.Join(), d = lan.Join(), e = lan.Join();
        int[] Sides() => [.. a.Lobby!.Seats.Select(s => s.Team)];
        a.DealSides(); // 個人戰沒有隊伍
        Assert.All(Sides(), t => Assert.Equal(Teams.None, t));
        a.SetRoom(a.Lobby!.Settings with { Teamed = true });
        e.Rest(true);
        d.SetReady(true);
        int[] before = Sides();
        b.DealSides(); // 不是房主
        Assert.Equal(before, Sides());
        Assert.True(a.Lobby.Seats[3].Ready);

        a.DealSides();
        int[] after = Sides();
        Assert.Equal(2, after.Take(4).Count(t => t == R));
        Assert.NotEqual(before.Take(4).Select(t => t == before[0]), after.Take(4).Select(t => t == after[0]));
        Assert.Equal(before[4], after[4]); // 先觀戰的人不動
        Assert.DoesNotContain(a.Lobby.Seats, s => s.Ready);

        foreach (NetClient n in (NetClient[])[c, d]) n.Rest(true);
        a.DealSides(); // 只剩兩個人下場，怎麼分都一樣
        Assert.Equal(after, Sides());
        Assert.Equal(0, lan.Host.BadPackets);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Sides_change_after_every_match_when_asked(bool redeal)
    {
        var lan = new Lan(Short);
        NetClient[] all = [lan.Join(), lan.Join(), lan.Join(), lan.Join()];
        NetClient a = all[0];
        a.SetRoom(a.Lobby!.Settings with { Teamed = true, FillTo = 4 });
        all[1].SetReady(true);
        if (redeal) a.SetRoom(a.Lobby.Settings with { Redeal = true });
        Assert.True(a.Lobby.Seats[1].Ready); // 這一局怎麼打沒有變
        int[] sides = [.. a.Lobby.Seats.Select(s => s.Team)];
        foreach (NetClient n in all) n.SetReady(true);
        for (int round = 0; round < 6; round++)
        {
            for (int t = 0; t < 400 && a.Current?.Phase != MatchPhase.Finished; t++) lan.Tick(1);
            Assert.Equal(sides, a.Current!.Players.Select(p => p.Team)); // 結算還是這一局的隊伍
            foreach (NetClient n in all) n.SetReady(true);
            for (int t = 0; t < 60 && a.Current?.Phase != MatchPhase.Countdown; t++) lan.Tick(1); // 都按了就直接開下一局
            int[] next = [.. a.Current!.Players.Select(p => p.Team)];
            Assert.Equal(!redeal, sides.Select(t => t == sides[0]).SequenceEqual(next.Select(t => t == next[0])));
            Assert.Equal(2, next.Count(t => t == R));
            sides = next;
        }
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(7)]
    [InlineData(8)]
    public void Dealt_sides_are_even_and_reach_every_split(int people)
    {
        var rng = new DetRandom(5);
        int[] now = [.. Enumerable.Range(0, people).Select(i => i < people / 2 ? R : B)];
        var seen = new HashSet<string>();
        for (int n = 0; n < 4000; n++)
        {
            int[] next = Teams.Deal(now, rng);
            Assert.InRange(next.Count(t => t == R) * 2 - people, -1, 1);
            string split = string.Concat(next.Select(t => t == next[0] ? '同' : '異'));
            Assert.NotEqual(string.Concat(now.Select(t => t == now[0] ? '同' : '異')), split);
            seen.Add(split);
            now = next;
        }
        Assert.Equal(people switch { 3 => 3, 4 => 3, 7 => 35, _ => 35 }, seen.Count);
        // 全擠在同一隊時也分得開
        Assert.Equal(people / 2, Teams.Deal([.. Enumerable.Repeat(R, people)], rng).GroupBy(t => t).Min(g => g.Count()));
    }

    [Fact]
    public void Public_rooms_stay_free_for_all()
    {
        var lan = new Lan(Short with { LengthLocked = true });
        NetClient a = lan.Join();
        a.SetRoom(a.Lobby!.Settings with { Teamed = true });
        a.PickSide(B);
        Assert.False(a.Lobby.Settings.Teamed);
        Assert.Equal(Teams.None, a.Lobby.Seats[0].Team);
        // 每局換隊友也是配對時就定好的，房主改不了
        a.SetRoom(a.Lobby.Settings with { Redeal = true });
        Assert.False(a.Lobby.Settings.Redeal);
    }

    [Theory]
    [InlineData((byte)0)]
    [InlineData((byte)3)]
    public void Unknown_sides_are_refused(byte team)
    {
        var (_, r) = Wire.Open([(byte)MessageKind.Side, team]);
        Assert.Throws<InvalidDataException>(() => Wire.ReadSide(r));
    }

    [Fact]
    public void Red_starts_on_the_left_and_blue_on_the_right_of_every_arena()
    {
        foreach (ArenaMap map in Maps.All)
            for (ulong seed = 1; seed <= 20; seed++)
            {
                var sim = new MatchSim(map, [.. "甲乙丙丁戊己庚辛".Select(c => $"{c}")], seed, teams: [1, 2, 2, 1, 1, 2, 1, 2]);
                Assert.All(sim.Players, p => Assert.Equal(p.Team == Teams.Red, p.Motion.Pos.X < map.PixelWidth / 2));
                Assert.Equal(8, sim.Players.Select(p => p.Motion.Pos).Distinct().Count());
            }
    }

    /// <summary>沒有電腦補位時兩隊人數可以差很多，一邊站不下就借另一邊的，不會有人疊在一起。</summary>
    [Fact]
    public void A_crowded_team_borrows_spawns_from_the_other_side()
    {
        foreach (ArenaMap map in Maps.All)
        {
            var sim = new MatchSim(map, [.. "甲乙丙丁戊己庚辛".Select(c => $"{c}")], 3, teams: [2, 1, 1, 1, 1, 1, 1, 1]);
            Assert.Equal(8, sim.Players.Select(p => p.Motion.Pos).Distinct().Count());
        }
    }
}
