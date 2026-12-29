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
                    Assert.Equal(s.Bombs.Count(b => b.OwnerId == p.Id), p.ActiveBombs);
                    // 連珠炮一次放三顆，會暫時超過上限
                    Assert.InRange(p.ActiveBombs, 0, s.BombLimit(p) + 2);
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

    /// <summary>各種職業混在一起、每張地圖都要成立，不能只靠凡人在廟埕的結果。</summary>
    [Theory, MemberData(nameof(MapNames))]
    public void Higher_bot_levels_win_more_with_mixed_professions(string name)
    {
        const int matches = 120; // 龍舟渡普通與困難只差約 18，每場標準差 75，48 場會排錯
        ArenaMap map = Find(name);
        NavGraph nav = new(map);
        for (int n = 0; n < nav.Count; n++) nav.CostTo(0, n);
        var luck = new long[3];
        Parallel.For(0, matches, m =>
        {
            // 座位、職業與難度錯開，每種組合出現的次數相近
            var sim = new MatchSim(map, ["a", "b", "c", "d", "e", "f"], (ulong)m + 70, null, [.. Enumerable.Range(0, 6).Select(i => (Profession)((i + m) % 4))]);
            BotBrain[] bots = [.. Enumerable.Range(0, 6).Select(i => new BotBrain(i, nav, (ulong)(m * 9 + i), (BotLevel)((i + m) % 3)))];
            var inputs = new Buttons[6];
            while (sim.Phase != MatchPhase.Finished)
            {
                for (int i = 0; i < 6; i++) inputs[i] = bots[i].Think(sim);
                sim.Step(inputs);
            }
            foreach (PlayerState p in sim.Players) Interlocked.Add(ref luck[(p.Id + m) % 3], p.Luck);
        });
        output.WriteLine($"{name} 難度平均氣運 {string.Join(" / ", luck.Select(l => l / (matches * 2)))}");
        Assert.True(luck[0] < luck[1] * .6 && luck[1] < luck[2]);
    }

    /// <summary>擋下「全部擠在地面」與「站著發呆」這兩種舊毛病。</summary>
    [Theory, MemberData(nameof(MapNames))]
    public void Bots_use_the_upper_levels_and_keep_moving(string name)
    {
        ArenaMap map = Find(name);
        float top = Enumerable.Range(0, Navs[name].Count).Min(n => Navs[name].Feet(n).Y), ground = Enumerable.Range(0, Navs[name].Count).Max(n => Navs[name].Feet(n).Y);
        int samples = 0, low = 0, still = 0;
        for (ulong seed = 11; seed < 15; seed++)
        {
            var last = new Vec2[8];
            Play(map, Navs[name], seed, s =>
            {
                foreach (PlayerState p in s.Players)
                {
                    samples++;
                    if (p.Motion.Pos.Y > ground - (ground - top) / 4) low++;
                    if (!p.Stunned && p.Motion.Pos.DistanceTo(last[p.Id]) < .5f) still++;
                    last[p.Id] = p.Motion.Pos;
                }
            });
        }
        output.WriteLine($"{name} 最底層四分之一={low / (float)samples:P0} 站著不動={still / (float)samples:P0}");
        Assert.True(low < samples * .72f);
        Assert.True(still < samples * .14f);
    }

    /// <summary>四人局不能比八人局冷清太多。改版前每人每分鐘 1.6–1.9 次，八人約 2.5–3.4 次。上限是用來抓異常灌水的；最熱鬧的燈會 160 場平均 3.95，這裡場數少，留一點餘裕。</summary>
    [Theory, MemberData(nameof(MapNames))]
    public void Four_player_matches_stay_lively(string name)
    {
        (float hits, _) = HitRate(Find(name), 4);
        output.WriteLine($"{name} 四人每人每分鐘命中 {hits:F2}");
        Assert.InRange(hits, 2.1f, 4.4f);
    }

    /// <summary>石窟上層兩角是死路，電腦曾經躲進去後被自己的爆竹困住，每人每分鐘自炸約 0.63 次。</summary>
    [Fact]
    public void Bots_do_not_dodge_into_dead_ends()
    {
        (_, float self) = HitRate(Maps.Grotto, 8);
        output.WriteLine($"石窟八人每人每分鐘自炸 {self:F2}");
        Assert.True(self < .53f);
    }

    private static (float perPlayerMinute, float selfPerPlayerMinute) HitRate(ArenaMap map, int players)
    {
        const int matches = 24;
        NavGraph nav = new(map);
        for (int n = 0; n < nav.Count; n++) nav.CostTo(0, n);
        int hits = 0, self = 0;
        Parallel.For(0, matches, m =>
        {
            var sim = new MatchSim(map, [.. Enumerable.Range(0, players).Select(i => $"{i}")], (ulong)m + 300);
            BotBrain[] bots = [.. Enumerable.Range(0, players).Select(i => new BotBrain(i, nav, (ulong)(m * 9 + i)))];
            var inputs = new Buttons[players];
            while (sim.Phase != MatchPhase.Finished)
            {
                for (int i = 0; i < players; i++) inputs[i] = bots[i].Think(sim);
                sim.Step(inputs);
                foreach (GameEvent e in sim.Events)
                {
                    if (e.Kind != EventKind.PlayerHit) continue;
                    Interlocked.Increment(ref hits);
                    if (e.PlayerId == e.OtherId) Interlocked.Increment(ref self);
                }
            }
        });
        float minutes = matches * players * new MatchConfig().MatchTicks / (60f * MatchConfig.TickRate);
        return (hits / minutes, self / minutes);
    }

    /// <summary>電腦曾經互相對峙、在滾貨道上等停穩，或反覆撞同一塊天花板，最久原地 48 秒。</summary>
    [Theory, MemberData(nameof(MapNames))]
    public void Bots_never_stay_stuck(string name)
    {
        const int matches = 60, players = 4, window = 3 * MatchConfig.TickRate;
        ArenaMap map = Find(name);
        NavGraph nav = Navs[name];
        // 尋路快取不是執行緒安全的，先填滿
        for (int n = 0; n < nav.Count; n++) nav.CostTo(0, n);
        int longest = 0;
        Parallel.For(0, matches, m =>
        {
            var sim = new MatchSim(map, [.. Enumerable.Range(0, players).Select(i => $"{i}")], (ulong)m + 31000, null,
                [.. Enumerable.Range(0, players).Select(i => (Profession)((i + m) % 4))]);
            BotBrain[] bots = [.. Enumerable.Range(0, players).Select(i => new BotBrain(i, nav, (ulong)(m * 91 + i + 31007)))];
            var inputs = new Buttons[players];
            var still = new int[players];
            var low = new Vec2[players];
            var high = new Vec2[players];
            for (int t = 0; sim.Phase != MatchPhase.Finished; t++)
            {
                for (int i = 0; i < players; i++) inputs[i] = bots[i].Think(sim);
                sim.Step(inputs);
                for (int i = 0; i < players; i++)
                {
                    PlayerState p = sim.Players[i];
                    Vec2 at = p.Motion.Pos;
                    if (t % window == 0) low[i] = high[i] = at;
                    low[i] = new(MathF.Min(low[i].X, at.X), MathF.Min(low[i].Y, at.Y));
                    high[i] = new(MathF.Max(high[i].X, at.X), MathF.Max(high[i].Y, at.Y));
                    // 原地跳、在鼓上原地彈都算沒動；鼓的一彈不到 9 格
                    if (p.Stunned || high[i].X - low[i].X >= 48 || high[i].Y - low[i].Y >= 144) still[i] = -1;
                    if (t % window != window - 1) continue;
                    still[i]++;
                    int seen;
                    while (still[i] > (seen = longest) && Interlocked.CompareExchange(ref longest, still[i], seen) != seen) { }
                }
            }
        });
        output.WriteLine($"{name} 最久原地 {longest * 3} 秒");
        Assert.True(longest * 3 <= 15, $"{name} 有電腦原地 {longest * 3} 秒");
    }

    [Fact]
    public void Bot_left_on_a_drum_walks_off()
    {
        // 市集左上的鼓，頭上有平台擋著，不按鍵就會一直在原地彈
        ArenaMap map = Find("市集");
        var bot = new BotBrain(0, Navs[map.Name], 5);
        var sim = new MatchSim(map, ["0", "1", "2", "3"], 5);
        while (sim.Phase != MatchPhase.Playing) sim.Step(new Buttons[4]);
        sim.Players[0].Motion.Pos = new(62, 200);
        sim.Players[0].Motion.Vel = Vec2.Zero;
        for (int t = 0; t < 4 * MatchConfig.TickRate; t++)
        {
            sim.Step([bot.Think(sim), 0, 0, 0]);
            if (sim.Players[0].Motion.OnGround) return;
        }
        Assert.Fail($"還在鼓上 {sim.Players[0].Motion.Pos}");
    }

    [Fact]
    public void Same_seed_replays_identically()
    {
        ArenaMap map = Maps.Courtyard;
        Assert.Equal(Play(map, Navs[map.Name], 7).log, Play(map, Navs[map.Name], 7).log);
    }

    /// <summary>平台邊緣正上方是磚角，橫風又一直把人推離起跳點：每次都差一點點撞頭，以前會在原地跳上二十幾秒。</summary>
    [Fact]
    public void Wind_at_the_take_off_spot_does_not_trap_bots()
    {
        ArenaMap map = ArenaDraft.FromCode("LF1-e7Zy9ctFK7gMTbmUcQIuZT1cgO5SPsgiPshSAbh02YIBhGcLBT5EOQNuvi0cENCFrBDFjVh0BaB6GYtltnjtggM9wnbp4bALYRtQqro6oBorQPYXVMgHLlWNC6DFF8lhSF6y8cEmFUAwDDHTPE4AAA")!.Build();
        var nav = new NavGraph(map);
        int stuck = 0;
        for (int match = 0; match < 12; match++)
        {
            const int players = 8;
            var sim = new MatchSim(map, [.. Enumerable.Range(0, players).Select(i => $"{i}")], (ulong)match + 70, new() { MatchTicks = 180 * MatchConfig.TickRate });
            BotBrain[] bots = [.. Enumerable.Range(0, players).Select(i => new BotBrain(i, nav, (ulong)(match * 9 + i), BotLevel.Hard))];
            var inputs = new Buttons[players];
            var at = new Vec2[players];
            var since = new int[players];
            while (sim.Phase != MatchPhase.Finished)
            {
                for (int i = 0; i < players; i++) inputs[i] = bots[i].Think(sim);
                sim.Step(inputs);
                for (int i = 0; i < players; i++)
                {
                    Vec2 pos = sim.Players[i].Motion.Pos;
                    if (sim.Phase == MatchPhase.Playing && pos.DistanceTo(at[i]) <= 40) continue;
                    if (sim.Phase == MatchPhase.Playing && sim.Tick - since[i] > 8 * MatchConfig.TickRate) stuck++;
                    (at[i], since[i]) = (pos, sim.Tick);
                }
            }
        }
        Assert.InRange(stuck, 0, 3);
    }
}
