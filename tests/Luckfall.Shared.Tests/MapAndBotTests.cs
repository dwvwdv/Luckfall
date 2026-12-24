using System.Text;
using Luckfall.Shared;
using Xunit.Abstractions;

namespace Luckfall.Tests;

public class MapAndBotTests(ITestOutputHelper output)
{
    public static TheoryData<string> MapNames => [.. Maps.All.Select(m => m.Name)];
    private static ArenaMap Find(string name) => Maps.All.First(m => m.Name == name);
    private static readonly Dictionary<string, NavGraph> Navs = Maps.All.ToDictionary(m => m.Name, m => new NavGraph(m));

    [Theory, MemberData(nameof(MapNames))]
    public void Every_spawn_and_luck_point_is_reachable(string name)
    {
        ArenaMap map = Find(name);
        NavGraph nav = Navs[name];
        Assert.True(map.PlayerSpawns.Count >= MatchSim.MaxPlayers);
        Assert.True(map.LuckSpawns.Count >= 4);
        int[] spawns = [.. map.PlayerSpawns.Select(nav.NodeUnder)];
        int[] goals = [.. spawns, .. map.LuckSpawns.Select(nav.NodeBelow)];
        Assert.DoesNotContain(-1, goals);
        foreach (int a in spawns)
            foreach (int b in goals)
                Assert.True(nav.CostTo(a, b) < 30 * 25, $"{nav.Feet(a)} → {nav.Feet(b)} 花費 {nav.CostTo(a, b)}");
    }

    [Theory, MemberData(nameof(MapNames))]
    public void Nobody_can_be_trapped_anywhere(string name)
    {
        NavGraph nav = Navs[name];
        int exit = nav.NodeUnder(Find(name).PlayerSpawns[0]);
        for (int n = 0; n < nav.Count; n++)
            if (nav.CanStand(n)) Assert.True(nav.CostTo(n, exit) != int.MaxValue, $"{nav.Feet(n)} 走不出來");
    }

    private static (MatchSim sim, string log) Play(ArenaMap map, NavGraph nav, ulong seed, Action<MatchSim>? check = null)
    {
        var sim = new MatchSim(map, Enumerable.Range(0, 8).Select(i => $"B{i}").ToArray(), seed);
        BotBrain[] bots = [.. Enumerable.Range(0, 8).Select(i => new BotBrain(i, nav, seed * 100 + (ulong)i))];
        var inputs = new Buttons[8];
        var log = new StringBuilder();
        while (sim.Phase != MatchPhase.Finished)
        {
            for (int i = 0; i < 8; i++) inputs[i] = bots[i].Think(sim);
            sim.Step(inputs);
            check?.Invoke(sim);
            foreach (GameEvent e in sim.Events) log.Append(sim.Tick).Append(e).Append('\n');
        }
        return (sim, log.ToString());
    }

    [Theory]
    [InlineData(1ul)] [InlineData(2ul)] [InlineData(3ul)] [InlineData(4ul)]
    public void Full_bot_match_keeps_every_invariant(ulong seed)
    {
        foreach (ArenaMap map in Maps.All)
        {
            int total = 800, expired = 0, hits = 0, self = 0, picked = 0, leaderChanges = 0, leader = -1;
            (MatchSim sim, _) = Play(map, Navs[map.Name], seed, s =>
            {
                foreach (GameEvent e in s.Events)
                {
                    if (e.Kind == EventKind.NaturalSpawned) total += e.Amount;
                    if (e.Kind == EventKind.LuckPicked) picked += e.Amount;
                    if (e.Kind == EventKind.PlayerHit) { hits++; if (e.PlayerId == e.OtherId) self++; }
                }
                int now = s.TotalLuck;
                Assert.True(now <= total, "氣運憑空增加");
                expired += total - now;
                total = now;
                RankEntry top = s.Ranking()[0];
                if (top.PlayerId != leader) { leader = top.PlayerId; leaderChanges++; }
                foreach (PlayerState p in s.Players)
                {
                    Assert.True(p.Luck >= 0);
                    Assert.InRange(p.ActiveBombs, 0, s.BombLimit(p));
                    Assert.InRange(p.Motion.Pos.X, 16, map.PixelWidth - 16);
                    Assert.InRange(p.Motion.Pos.Y, 16, map.PixelHeight);
                    Assert.False(map.SolidAt(p.Motion.Center.X, p.Motion.Center.Y), "卡進牆裡");
                }
            });
            output.WriteLine($"{map.Name} seed={seed} hits={hits} self={self} picked={picked} expired={expired} " +
                $"leaders={leaderChanges} luck=[{string.Join(",", sim.Ranking().Select(r => r.Luck))}]");
            Assert.True(hits > 60, $"只有 {hits} 次命中，對局太冷清");
            Assert.True(self < hits / 3, $"自炸 {self}/{hits}");
            Assert.True(leaderChanges > 5);
        }
    }

    /// <summary>同場混打，難度越高的平均氣運必須越多。</summary>
    [Fact]
    public void Higher_bot_levels_win_more()
    {
        const int matches = 48; // 16 場的雜訊大到會排錯順序
        NavGraph nav = new(Maps.Courtyard);
        for (int n = 0; n < nav.Count; n++) nav.CostTo(0, n);
        var luck = new long[3];
        Parallel.For(0, matches, m =>
        {
            var sim = new MatchSim(Maps.Courtyard, ["a", "b", "c", "d", "e", "f"], (ulong)m + 7, null, new Profession[6].Select(_ => Profession.Commoner).ToArray());
            BotBrain[] bots = [.. Enumerable.Range(0, 6).Select(i => new BotBrain(i, nav, (ulong)(m * 9 + i), (BotLevel)(i % 3)))];
            var inputs = new Buttons[6];
            while (sim.Phase != MatchPhase.Finished)
            {
                for (int i = 0; i < 6; i++) inputs[i] = bots[i].Think(sim);
                sim.Step(inputs);
            }
            foreach (PlayerState p in sim.Players) Interlocked.Add(ref luck[p.Id % 3], p.Luck);
        });
        output.WriteLine($"難度平均氣運 {string.Join(" / ", luck.Select(l => l / (matches * 2)))}");
        Assert.True(luck[0] < luck[1] && luck[1] < luck[2]);
    }

    [Fact]
    public void Same_seed_replays_identically()
    {
        ArenaMap map = Maps.Courtyard;
        Assert.Equal(Play(map, Navs[map.Name], 7).log, Play(map, Navs[map.Name], 7).log);
    }
}
