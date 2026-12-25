using Luckfall.Shared;

namespace Luckfall.Tests;

public class ScreenTests
{
    private static readonly MatchConfig Quick = new() { CountdownTicks = 1, BagTicksPerPlayer = 0, ScreenDownTicks = 90 };

    /// <summary>平地中央一面屏風，兩人各站一側。</summary>
    private static readonly ArenaMap Room = new("屏風",
    [
        "################",
        "#..............#",
        "#..............#",
        "#......|.......#",
        "#......|.......#",
        "#....P.|.P.....#",
        "################",
    ]);

    private static MatchSim Start(ArenaMap? map = null, float left = 104, float right = 136)
    {
        var sim = new MatchSim(map ?? Room, ["甲", "乙"], 3, Quick, [Profession.Commoner, Profession.FortuneTeller]);
        sim.Step([]);
        sim.Players[0].Motion.Pos = new(left, 96);
        sim.Players[1].Motion.Pos = new(right, 96);
        return sim;
    }

    /// <summary>甲放一顆爆竹後走開，直到爆炸那一刻為止。</summary>
    private static List<GameEvent> BlastFrom(MatchSim sim, float away = 24)
    {
        sim.Step([Buttons.Bomb]);
        sim.Players[0].Motion.Pos = new(away, 96);
        for (int t = 0; t < 80; t++)
        {
            sim.Step([]);
            if (sim.Events.Any(e => e.Kind == EventKind.Exploded)) return [.. sim.Events];
        }
        throw new Xunit.Sdk.XunitException("沒有爆炸");
    }

    [Fact]
    public void Screen_takes_the_first_blast_and_the_second_goes_through()
    {
        MatchSim sim = Start();
        Assert.DoesNotContain(BlastFrom(sim), e => e.Kind == EventKind.PlayerHit);
        Assert.Equal(1, sim.Fallen);
        sim.Players[0].Motion.Pos = new(104, 96);
        Assert.Contains(BlastFrom(sim), e => e.Kind == EventKind.PlayerHit && e.PlayerId == 1);
    }

    [Fact]
    public void Screen_stands_up_again_by_itself()
    {
        MatchSim sim = Start();
        BlastFrom(sim);
        for (int t = 0; t < Quick.ScreenDownTicks - 1; t++) sim.Step([]);
        Assert.Equal(1, sim.Fallen);
        sim.Step([]);
        Assert.Equal(0, sim.Fallen);
    }

    [Fact]
    public void People_and_firecrackers_pass_through()
    {
        MatchSim sim = Start(left: 60);
        for (int t = 0; t < 40; t++) sim.Step([Buttons.Right]);
        Assert.True(sim.Players[0].Motion.Pos.X > 140);
        sim = Start(left: 90);
        sim.Players[0].Motion.Facing = 1;
        sim.Step([Buttons.Bomb | Buttons.Up]);
        for (int t = 0; t < 30; t++) sim.Step([]);
        Assert.True(sim.Bombs[0].Body.Pos.X > 128);
    }

    [Fact]
    public void Blast_beside_the_screen_only_reaches_its_own_side()
    {
        Assert.True(Room.BlastPasses(new(116, 90), new(80, 90), 0));
        Assert.False(Room.BlastPasses(new(116, 90), new(150, 90), 0));
        Assert.True(Room.BlastPasses(new(116, 90), new(150, 90), 1));
        // 從上方越過去的不擋
        Assert.True(Room.BlastPasses(new(90, 30), new(150, 40), 0));
    }

    [Fact]
    public void Screen_blocks_chain_reactions_like_a_wall()
    {
        foreach (bool screen in new[] { true, false })
        {
            ArenaMap map = screen ? Room : new("空", [.. Enumerable.Range(0, 7).Select(y => y is 0 or 6 ? new string('#', 16) : y == 5 ? "#....P...P.....#" : "#..............#")]);
            MatchSim sim = Start(map);
            sim.Step([Buttons.Bomb]);
            for (int t = 0; t < 20; t++) sim.Step([]);
            sim.Step([Buttons.None, Buttons.Bomb]);
            for (int t = 0; t < 80 && !sim.Events.Any(e => e.Kind == EventKind.Exploded); t++) sim.Step([]);
            Assert.Equal(screen, Assert.Single(sim.Bombs).Fuse > Quick.ChainFuseTicks);
        }
    }

    [Fact]
    public void Blasts_in_the_same_tick_are_all_stopped_whatever_their_order()
    {
        // 兩側同時爆炸：不論誰先結算，兩邊的人都不會被對面那顆炸到
        MatchSim sim = Start();
        sim.Step([Buttons.Bomb, Buttons.Bomb]);
        Assert.Equal(2, sim.Bombs.Count);
        List<GameEvent> events = [];
        while (events.Count(e => e.Kind == EventKind.Exploded) < 2) { sim.Step([]); events.AddRange(sim.Events); Assert.True(sim.Tick < 100); }
        Assert.Equal(2, sim.Events.Count(e => e.Kind == EventKind.Exploded));
        Assert.All(events.Where(e => e.Kind == EventKind.PlayerHit), e => Assert.Equal(e.PlayerId, e.OtherId));
        Assert.Equal(1, sim.Fallen);
    }

    [Fact]
    public void Snapshot_tells_which_screens_are_down()
    {
        MatchSim sim = Start();
        BlastFrom(sim);
        var (_, body) = Wire.Open(Wire.Snapshot(MatchSnapshot.Capture(sim, 0), 1, sim.Players[0].Motion));
        Assert.Equal(1, Wire.ReadSnapshot(body, [.. sim.Players.Select(p => new PlayerCard(p.Name, p.Profession))]).State.Fallen);
    }

    [Fact]
    public void Every_screen_stands_on_a_floor_and_is_full_height()
    {
        Assert.Equal((6, 4), (Maps.Teahouse.Screens.Count, Maps.Stage.Screens.Count));
        foreach (ArenaMap map in Maps.All)
            foreach (Vec2 at in map.Screens)
            {
                int x = ArenaMap.ToTile(at.X), foot = ArenaMap.ToTile(at.Y + ArenaMap.ScreenRows * ArenaMap.TileSize / 2f);
                Assert.True(map.At(x, foot) is Tile.Solid or Tile.OneWay, $"{map.Name} 的屏風懸空");
                Assert.True(map.At(x, foot - 1) == Tile.Empty);
                // 出生點不能和屏風同一格，否則分不出躲在哪一側
                Assert.DoesNotContain(map.PlayerSpawns, s => MathF.Abs(s.X - at.X) < ArenaMap.TileSize && s.DistanceTo(at) < 3 * ArenaMap.TileSize);
            }
    }
}
