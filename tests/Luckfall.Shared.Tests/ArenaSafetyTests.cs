using Luckfall.Shared;
using Xunit.Abstractions;

namespace Luckfall.Tests;

/// <summary>八個人胡亂按鍵打完整場，逐 tick 檢查每張地圖有沒有穿牆、卡點或拿不到的東西。</summary>
public class ArenaSafetyTests(ITestOutputHelper output)
{
    private const int Matches = 12;
    public static TheoryData<int> MapIndexes => [.. Enumerable.Range(0, Maps.All.Count)];

    [Theory, MemberData(nameof(MapIndexes))]
    public void Button_mashing_never_breaks_the_arena(int mapIndex)
    {
        ArenaMap map = Maps.All[mapIndex];
        var nav = new NavGraph(map);
        Vec2[] stands = [.. Enumerable.Range(0, nav.Count).Select(nav.Feet)];
        int hits = 0, bounces = 0, rides = 0, settled = 0;
        Parallel.For(0, Matches, m =>
        {
            var rng = new Random(m * 977 + mapIndex);
            var sim = new MatchSim(map, [.. Enumerable.Range(0, 8).Select(i => $"{i}")], (ulong)m + 1);
            var inputs = new Buttons[8];
            var hold = new int[8];
            var still = new Dictionary<int, (Vec2 At, int Ticks)>();
            var checkedOrbs = new HashSet<int>();
            while (sim.Phase != MatchPhase.Finished)
            {
                for (int i = 0; i < 8; i++)
                {
                    if (--hold[i] > 0) continue;
                    hold[i] = rng.Next(1, 25);
                    inputs[i] = (Buttons)rng.Next(128);
                }
                float[] before = [.. sim.Players.Select(p => p.Motion.Vel.Y)];
                sim.Step(inputs);
                hits += sim.Events.Count(e => e.Kind == EventKind.PlayerHit);
                foreach (PlayerState p in sim.Players)
                {
                    // 每格每人都會走到這裡，訊息等出錯才組，不然大半時間都花在組字串
                    if (InsideWall(map, p.Motion.Pos)) Assert.Fail($"{map.Name} 第 {m} 場 tick {sim.Tick} 玩家 {p.Id} 在 {p.Motion.Pos} 嵌進牆裡");
                    if (p.Motion.Vel.Y == -PlayerMotion.DrumSpeed) bounces++;
                    if (p.Motion.Vel.Y == -PlayerMotion.WindSpeed) rides++;
                }
                foreach (BombState b in sim.Bombs)
                    if (map.SolidAt(b.Body.Pos.X, b.Body.Pos.Y)) Assert.Fail($"{map.Name} 爆竹在牆裡 {b.Body.Pos}");
                foreach (LuckOrb o in sim.Orbs)
                {
                    Vec2 at = o.Body.Pos;
                    if (map.SolidAt(at.X, at.Y)) Assert.Fail($"{map.Name} 氣運在牆裡 {at}");
                    (Vec2 last, int ticks) = still.GetValueOrDefault(o.Id);
                    still[o.Id] = last.DistanceTo(at) < .05f ? (last, ticks + 1) : (at, 0);
                    // 陣法會把氣運吸在半空，散了才算數
                    // 停在木匠的牆頂或木台上也一樣，幾秒後木頭收走就掉下來，那時再看
                    bool propped = sim.Zones.Count > 0 || sim.Works.Any(w => w.Site.Tiles().Any(t =>
                        t.Y == ArenaMap.ToTile(at.Y + LuckOrb.Radius + 1) && MathF.Abs(WorkSite.Center(t).X - at.X) < ArenaMap.TileSize / 2 + LuckOrb.Radius + .1f));
                    if (propped) still.Remove(o.Id);
                    if (ticks != 30 || propped || !checkedOrbs.Add(o.Id)) continue;
                    settled++;
                    // 站在格子中央就要拿得到；格子半寬以內也走得過去
                    Assert.True(stands.Any(s => MathF.Abs(s.X - at.X) <= 8.1f && at.Y <= s.Y + .1f && at.Y >= s.Y - PlayerMotion.Height),
                        $"{map.Name} 氣運停在拿不到的地方 {at}");
                }
            }
        });
        output.WriteLine($"{map.Name} 命中={hits} 彈鼓={bounces} 乘風={rides} 落定的氣運={settled}");
        Assert.True(hits > 0 && settled > 0);
    }

    /// <summary>實際發生過：氣運貼著石窟的牆角快速落下，下一步橫移就鑽進樓板裡。</summary>
    [Fact]
    public void Falling_past_a_corner_does_not_slip_into_the_wall()
    {
        var map = new ArenaMap("corner", ["#####", "#...#", "#...#", "##..#", "#...#", "#####"]);
        // 牆角在 (32, 48)；底部剛好低於牆頂，正往左飄
        var body = new Body { Pos = new(32.4f, 46.99f), Vel = new(-64.6f, 372.3f) };
        for (int i = 0; i < 30; i++)
        {
            body.Step(map, LuckOrb.Radius, .5f);
            Assert.False(map.SolidAt(body.Pos.X, body.Pos.Y), $"第 {i} 步在牆裡 {body.Pos}");
        }
    }

    /// <summary>只有一格高的縫看起來能鑽，其實過不去，還會讓氣運滾進去。</summary>
    [Theory, MemberData(nameof(MapIndexes))]
    public void No_gap_looks_passable_but_is_too_low(int mapIndex)
    {
        ArenaMap map = Maps.All[mapIndex];
        for (int y = 1; y < map.Height - 1; y++)
            for (int x = 1; x < map.Width - 1; x++)
                Assert.False(map.At(x, y) == Tile.Empty && map.At(x, y - 1) == Tile.Solid && map.At(x, y + 1) != Tile.Empty,
                    $"{map.Name} 第 {y} 列第 {x} 格只有一格高");
    }

    private static bool InsideWall(ArenaMap map, Vec2 feet)
    {
        const float e = .05f;
        for (float y = feet.Y - e; ; y = MathF.Max(y - 8, feet.Y - PlayerMotion.Height + e))
        {
            if (map.SolidAt(feet.X - PlayerMotion.HalfWidth + e, y) || map.SolidAt(feet.X + PlayerMotion.HalfWidth - e, y)) return true;
            if (y <= feet.Y - PlayerMotion.Height + e) return false;
        }
    }

    /// <summary>每個氣運點都要有人願意去、也去得了。四人局最空，最容易露出死角。</summary>
    [Theory, MemberData(nameof(MapIndexes))]
    public void Every_luck_point_gets_picked_up_in_a_four_player_match(int mapIndex)
    {
        ArenaMap map = Maps.All[mapIndex];
        var nav = new NavGraph(map);
        for (int n = 0; n < nav.Count; n++) nav.CostTo(0, n);
        var dropped = new int[map.LuckSpawns.Count];
        var taken = new int[map.LuckSpawns.Count];
        Parallel.For(0, 40, m =>
        {
            var sim = new MatchSim(map, ["a", "b", "c", "d"], (ulong)m + 500, new() { MatchTicks = 5 * 60 * MatchConfig.TickRate });
            BotBrain[] bots = [.. Enumerable.Range(0, 4).Select(i => new BotBrain(i, nav, (ulong)(m * 9 + i), BotLevel.Normal))];
            var inputs = new Buttons[4];
            var waiting = new List<(int Point, int Tick, HashSet<int> Orbs)>();
            while (sim.Phase != MatchPhase.Finished)
            {
                for (int i = 0; i < 4; i++) inputs[i] = bots[i].Think(sim);
                sim.Step(inputs);
                foreach (GameEvent e in sim.Events)
                    if (e.Kind == EventKind.NaturalSpawned)
                        waiting.Add((map.LuckSpawns.ToList().IndexOf(e.Pos), sim.Tick, [.. sim.Orbs.Where(o => o.Natural && o.Life >= sim.Config.NaturalLifeTicks - 1).Select(o => o.Id)]));
                if (waiting.Count == 0) continue;
                HashSet<int> left = [.. sim.Orbs.Select(o => o.Id)];
                waiting.RemoveAll(w =>
                {
                    bool any = w.Orbs.Overlaps(left), expired = sim.Tick - w.Tick >= sim.Config.NaturalLifeTicks / 2;
                    if (any && !expired) return false;
                    Interlocked.Increment(ref dropped[w.Point]);
                    if (!w.Orbs.IsSubsetOf(left)) Interlocked.Increment(ref taken[w.Point]);
                    return true;
                });
            }
        });
        output.WriteLine($"{map.Name} {string.Join(" ", taken.Zip(dropped, (t, d) => $"{t}/{d}"))}");
        for (int i = 0; i < taken.Length; i++)
            Assert.True(dropped[i] > 0 && taken[i] >= dropped[i] * .8, $"{map.Name} 的氣運點 {map.LuckSpawns[i]} 只有 {taken[i]}/{dropped[i]} 次在半分鐘內有人去撿");
    }
}
