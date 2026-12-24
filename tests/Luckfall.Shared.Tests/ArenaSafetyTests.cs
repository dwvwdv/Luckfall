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
                    string where = $"{map.Name} 第 {m} 場 tick {sim.Tick} 玩家 {p.Id} 在 {p.Motion.Pos}";
                    Assert.False(InsideWall(map, p.Motion.Pos), $"{where} 嵌進牆裡");
                    if (p.Motion.Vel.Y == -PlayerMotion.DrumSpeed) bounces++;
                    if (p.Motion.Vel.Y == -PlayerMotion.WindSpeed) rides++;
                }
                foreach (BombState b in sim.Bombs)
                    Assert.False(map.SolidAt(b.Body.Pos.X, b.Body.Pos.Y), $"{map.Name} 爆竹在牆裡 {b.Body.Pos}");
                foreach (LuckOrb o in sim.Orbs)
                {
                    Vec2 at = o.Body.Pos;
                    Assert.False(map.SolidAt(at.X, at.Y), $"{map.Name} 氣運在牆裡 {at}");
                    (Vec2 last, int ticks) = still.GetValueOrDefault(o.Id);
                    still[o.Id] = last.DistanceTo(at) < .05f ? (last, ticks + 1) : (at, 0);
                    // 陣法會把氣運吸在半空，散了才算數
                    if (sim.Zones.Count > 0) still.Remove(o.Id);
                    if (ticks != 30 || sim.Zones.Count > 0 || !checkedOrbs.Add(o.Id)) continue;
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
}
