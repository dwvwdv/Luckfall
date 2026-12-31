using Luckfall.Shared;

namespace Luckfall.Tests;

public class DrumTests
{
    private static readonly ArenaMap Map = new("鼓",
    [
        "##########",
        "#........#",
        "#........#",
        "#.===....#",
        "#........#",
        "#........#",
        "#........#",
        "#........#",
        "#........#",
        "#........#",
        "#........#",
        "##OO######",
        "##########",
    ]);
    private const float Floor = 11 * ArenaMap.TileSize;

    private static MotionState At(float x, float y) => new() { Pos = new(x, y), Facing = 1 };

    [Fact]
    public void Drum_launches_two_storeys_without_jumping()
    {
        MotionState s = At(48, Floor - 20);
        float top = Floor;
        bool landed = false;
        for (int i = 0; i < 60 && !landed; i++)
        {
            PlayerMotion.Step(ref s, Buttons.None, Map);
            top = MathF.Min(top, s.Pos.Y);
            landed = s.OnGround;
        }
        Assert.True(landed);
        Assert.Equal(3 * ArenaMap.TileSize, s.Pos.Y);
        Assert.InRange(Floor - top, 8 * ArenaMap.TileSize, 9.5f * ArenaMap.TileSize);
    }

    [Fact]
    public void Drum_launches_even_while_stunned_or_holding_down()
    {
        foreach (Buttons held in (Buttons[])[Buttons.None, Buttons.Down, Buttons.Down | Buttons.Jump])
            foreach (byte stun in (byte[])[0, 40])
            {
                MotionState s = At(48, Floor - 20);
                s.Stun = stun;
                bool launched = false;
                for (int i = 0; i < 15; i++)
                {
                    PlayerMotion.Step(ref s, held, Map);
                    launched |= s.Vel.Y == -PlayerMotion.DrumSpeed;
                    Assert.True(s.Pos.Y <= Floor);
                }
                Assert.True(launched);
            }
    }

    [Fact]
    public void Tapping_jump_mid_flight_cuts_the_launch_short()
    {
        float Peak(bool tap)
        {
            MotionState s = At(48, Floor - 4);
            float top = Floor;
            for (int i = 0; i < 25; i++)
            {
                PlayerMotion.Step(ref s, tap && i == 6 ? Buttons.Jump : Buttons.None, Map);
                top = MathF.Min(top, s.Pos.Y);
            }
            return top;
        }
        Assert.True(Peak(true) > Peak(false) + ArenaMap.TileSize);
    }

    /// <summary>一腳在鼓上一腳在地上時，看身體中心。</summary>
    [Theory]
    [InlineData(30, false)] [InlineData(34, true)] [InlineData(62, true)] [InlineData(66, false)]
    public void Centre_decides_when_straddling_the_rim(float x, bool launches)
    {
        MotionState s = At(x, Floor - 1);
        for (int i = 0; i < 3 && !s.OnGround && s.Vel.Y >= 0; i++) PlayerMotion.Step(ref s, Buttons.None, Map);
        Assert.Equal(launches, s.Vel.Y < 0);
        Assert.Equal(!launches, s.OnGround);
    }

    [Fact]
    public void Firecrackers_and_luck_come_to_rest_on_a_drum()
    {
        foreach (float radius in (float[])[BombState.Radius, LuckOrb.Radius])
        {
            var b = new Body { Pos = new(48, Floor - 60) };
            for (int i = 0; i < 120; i++) b.Step(Map, radius, .4f);
            Assert.Equal(Floor - radius, b.Pos.Y, 1f);
            Assert.InRange(MathF.Abs(b.Vel.Y), 0, 1);
        }
    }

    /// <summary>電腦要會利用大鼓：照著尋路圖按鍵，確實落在預告的位置。</summary>
    [Fact]
    public void Bounce_edges_land_where_the_graph_says()
    {
        int bounces = 0;
        foreach (ArenaMap map in Maps.All)
        {
            var nav = new NavGraph(map);
            for (int n = 0; n < nav.Count; n++)
                foreach (NavGraph.Edge e in nav.EdgesFrom(n))
                {
                    if (e.Kind != NavGraph.Kind.Bounce) continue;
                    bounces++;
                    MotionState s = At(nav.Feet(n).X, nav.Feet(n).Y);
                    s.OnGround = true;
                    for (int t = 0; t < e.Ticks; t++) PlayerMotion.Step(ref s, e.Input(t), map);
                    Assert.True(s.OnGround && nav.CanStand(e.To));
                    Assert.Equal(e.To, nav.NodeUnder(s.Pos));
                }
        }
        Assert.True(bounces > 20, $"只有 {bounces} 條");
    }

    /// <summary>鼓面站不住；電腦把它當成避難的高處時，會在鼓的兩邊來回跳半分鐘。</summary>
    [Fact]
    public void Bots_do_not_keep_hopping_over_a_drum()
    {
        ArenaMap map = Maps.All.Single(m => m.Name == "龍舟渡");
        var nav = new NavGraph(map);
        // 路線表是用到才算，幾場一起跑時先算好，免得同時寫入
        for (int n = 0; n < nav.Count; n++) nav.CostTo(0, n);
        const int players = 8, window = 12 * MatchConfig.TickRate;
        Parallel.For(0, 6, m =>
        {
            Profession[] cast = [.. Enumerable.Range(0, players).Select(i => (Profession)((i + m) % Professions.All.Count))];
            var sim = new MatchSim(map, [.. cast.Select((_, i) => $"{i}")], (ulong)m + 7000, new() { MatchTicks = 120 * MatchConfig.TickRate }, cast);
            BotBrain[] bots = [.. Enumerable.Range(0, players).Select(i => new BotBrain(i, nav, (ulong)(m * 50 + i), BotLevel.Hard))];
            var trail = Enumerable.Range(0, players).Select(_ => new List<(float X, bool Grounded, int Luck)>()).ToArray();
            while (sim.Phase != MatchPhase.Finished)
            {
                sim.Step([.. bots.Select(b => b.Think(sim))]);
                for (int i = 0; i < players; i++) trail[i].Add((sim.Players[i].Motion.Pos.X, sim.Players[i].Motion.OnGround, sim.Players[i].Luck));
            }
            for (int i = 0; i < players; i++)
                for (int t = 0; t + window <= trail[i].Count; t += window / 4)
                {
                    var part = trail[i].GetRange(t, window);
                    bool stuck = part.Max(a => a.X) - part.Min(a => a.X) < 220 && part.Count(a => !a.Grounded) > window * .8f && part.All(a => a.Luck == part[0].Luck);
                    Assert.False(stuck, $"第 {m} 場 {i} 號電腦從 {t / MatchConfig.TickRate} 秒起一直在 x={part[0].X:0} 附近跳");
                }
        });
    }
}
