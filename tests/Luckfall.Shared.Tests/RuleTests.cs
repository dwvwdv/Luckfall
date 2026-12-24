using Luckfall.Shared;

namespace Luckfall.Tests;

public class LuckMathTests
{
    [Theory]
    [InlineData(1000, 300)] // 設計文件例子
    [InlineData(700, 210)]
    [InlineData(5, 2)]
    [InlineData(1, 1)]
    [InlineData(0, 0)]
    public void Drops_thirty_percent(int luck, int expected) =>
        Assert.Equal(expected, LuckMath.DropAmount(luck, 30));

    [Fact]
    public void Split_never_creates_or_loses_luck()
    {
        for (int amount = 0; amount < 500; amount++)
        {
            int[] parts = LuckMath.Split(amount, 10);
            Assert.Equal(amount, parts.Sum());
            Assert.All(parts, v => Assert.True(v > 0));
            Assert.True(parts.Length <= 10);
        }
    }
}

public class MatchSimTests
{
    // 平地，兩個出生點相距 2 格，沒有自然氣運
    private static readonly ArenaMap Flat = new("flat",
    [
        "####################",
        "#..................#",
        "#..................#",
        "#..................#",
        "#..................#",
        "#.......P.P........#",
        "####################",
    ]);

    private static readonly MatchConfig Quick = new() { CountdownTicks = 1 };

    private static MatchSim Start(ArenaMap map, int players = 2, MatchConfig? config = null, ulong seed = 1)
    {
        var sim = new MatchSim(map, Enumerable.Range(0, players).Select(i => $"P{i}").ToArray(), seed, config ?? Quick);
        sim.Step([]);
        Assert.Equal(MatchPhase.Playing, sim.Phase);
        return sim;
    }

    private static void Place(MatchSim sim, int player, float x)
    {
        PlayerState p = sim.Players[player];
        p.Motion.Pos = new(x, p.Motion.Pos.Y);
        p.Motion.Vel = Vec2.Zero;
    }

    private static GameEvent? StepUntil(MatchSim sim, EventKind kind, int limit)
    {
        for (int i = 0; i < limit; i++)
        {
            sim.Step([]);
            foreach (GameEvent e in sim.Events) if (e.Kind == kind) return e;
        }
        return null;
    }

    [Fact]
    public void Blast_drops_thirty_percent_and_stuns_without_death()
    {
        MatchSim sim = Start(Flat);
        Place(sim, 0, 50);
        Place(sim, 1, 80);
        sim.Step([Buttons.Bomb]);
        Place(sim, 0, 280);
        GameEvent? hit = StepUntil(sim, EventKind.PlayerHit, 60);
        Assert.Equal(30, hit!.Value.Amount);
        Assert.Equal((1, 0), (hit.Value.PlayerId, hit.Value.OtherId));
        Assert.Equal(70, sim.Players[1].Luck);
        Assert.True(sim.Players[1].Stunned);
        Assert.Equal(200, sim.TotalLuck);
        Assert.Equal(1, sim.Players[0].HitsLanded);
    }

    [Fact]
    public void Own_bomb_hits_its_owner()
    {
        MatchSim sim = Start(Flat);
        Place(sim, 1, 280);
        Place(sim, 0, 50);
        sim.Step([Buttons.Bomb]);
        Assert.Equal(0, StepUntil(sim, EventKind.PlayerHit, 60)!.Value.PlayerId);
        Assert.Equal(0, sim.Players[0].HitsLanded);
    }

    [Fact]
    public void Stunned_player_ignores_input_and_cannot_pick_up()
    {
        MatchSim sim = Start(Flat);
        Place(sim, 1, 280);
        Place(sim, 0, 50);
        sim.Step([Buttons.Bomb]);
        StepUntil(sim, EventKind.PlayerHit, 60);
        while (sim.Players[0].Stunned)
        {
            Assert.Equal(70, sim.Players[0].Luck);
            sim.Step([Buttons.Right | Buttons.Bomb]);
            Assert.DoesNotContain(sim.Events, e => e.Kind == EventKind.BombPlaced);
        }
    }

    [Fact]
    public void Two_blasts_in_one_tick_only_hit_once()
    {
        MatchSim sim = Start(Flat, 3);
        Place(sim, 0, 60);
        Place(sim, 2, 60);
        Place(sim, 1, 80);
        sim.Step([Buttons.Bomb, Buttons.None, Buttons.Bomb]);
        Assert.Equal(2, sim.Bombs.Count);
        Place(sim, 0, 280);
        Place(sim, 2, 280);
        StepUntil(sim, EventKind.PlayerHit, 60);
        Assert.Equal(2, sim.Events.Count(e => e.Kind == EventKind.Exploded));
        Assert.Equal(70, sim.Players[1].Luck);
        Assert.Equal(1, sim.Players[1].HitsTaken);
    }

    [Fact]
    public void Protection_after_stun_blocks_the_next_blast()
    {
        MatchSim sim = Start(Flat);
        Place(sim, 1, 280);
        Place(sim, 0, 50);
        sim.Step([Buttons.Bomb]);
        StepUntil(sim, EventKind.PlayerHit, 60);
        while (sim.Players[0].Stunned) sim.Step([]);
        Assert.False(sim.Players[0].CanBeHit);
        for (int i = 0; i < Quick.ProtectTicks; i++) sim.Step([]);
        Assert.True(sim.Players[0].CanBeHit);
    }

    [Fact]
    public void Each_orb_has_exactly_one_winner_and_closest_wins()
    {
        MatchSim sim = Start(Flat, 3);
        Place(sim, 2, 280);
        Place(sim, 0, 40);
        Place(sim, 1, 280);
        sim.Step([Buttons.Bomb]);
        StepUntil(sim, EventKind.PlayerHit, 60);
        while (sim.Orbs.Count > 0 && sim.Orbs[0].PickupDelay > 0) sim.Step([]);
        for (int i = 0; i < 20; i++) sim.Step([]);
        LuckOrb orb = sim.Orbs[0];
        int id = orb.Id;
        Place(sim, 0, 280);
        Place(sim, 1, orb.Body.Pos.X + 9);
        Place(sim, 2, orb.Body.Pos.X - 4);
        int before = sim.Players[2].Luck, total = sim.TotalLuck;
        sim.Step([]);
        Assert.DoesNotContain(sim.Orbs, o => o.Id == id);
        Assert.True(sim.Players[2].Luck >= before + orb.Value);
        Assert.Equal(total, sim.TotalLuck);
    }

    [Fact]
    public void Walls_block_blasts_but_one_way_platforms_do_not()
    {
        var map = new ArenaMap("wall",
        [
            "#########",
            "#...#...#",
            "#P..#..P#",
            "#===#####",
            "#.......#",
            "#.......#",
            "#########",
        ]);
        Assert.False(MatchSim.BlastReaches(map, new(56, 43), new(88, 48), 60));
        Assert.True(MatchSim.BlastReaches(map, new(40, 43), new(40, 96), 60));
    }

    [Fact]
    public void Chained_bombs_go_off_early()
    {
        MatchSim sim = Start(Flat);
        Place(sim, 0, 50);
        sim.Step([Buttons.Bomb]);
        for (int i = 0; i < 20; i++) sim.Step([]);
        sim.Step([Buttons.Bomb]);
        StepUntil(sim, EventKind.Exploded, 60);
        Assert.Single(sim.Bombs);
        Assert.True(sim.Bombs[0].Fuse <= Quick.ChainFuseTicks);
    }

    [Fact]
    public void Active_bomb_limit_and_edge_trigger_are_enforced()
    {
        MatchSim sim = Start(Flat);
        for (int i = 0; i < 40; i++) sim.Step([Buttons.Bomb]);
        Assert.Single(sim.Bombs);
        MatchSim masher = Start(Flat);
        for (int i = 0; i < 45; i++) masher.Step([i % 2 == 0 ? Buttons.Bomb : Buttons.None]);
        Assert.Equal(Quick.MaxActiveBombs, masher.Bombs.Count);
    }

    [Fact]
    public void Ties_share_a_rank()
    {
        MatchSim sim = Start(Flat, 4);
        sim.Players[2].Luck = 150;
        sim.Players[3].Luck = 50;
        Assert.Equal([1, 2, 2, 4], sim.Ranking().Select(r => r.Rank));
        Assert.Equal([2, 0, 1, 3], sim.Ranking().Select(r => r.PlayerId));
    }

    [Fact]
    public void Match_lasts_eight_minutes_then_freezes()
    {
        MatchSim sim = Start(Flat);
        int ticks = 0;
        while (sim.Phase == MatchPhase.Playing) { sim.Step([]); ticks++; }
        Assert.Equal(8 * 60 * 30, ticks);
        Vec2 pos = sim.Players[0].Motion.Pos;
        sim.Step([Buttons.Right]);
        Assert.Equal(pos, sim.Players[0].Motion.Pos);
        Assert.Empty(sim.Events);
    }

    [Theory]
    [InlineData(1ul)] [InlineData(2ul)] [InlineData(3ul)]
    public void Natural_luck_respects_the_agreed_limits(ulong seed)
    {
        MatchSim sim = Start(Maps.Courtyard, 4, seed: seed);
        var spawns = new List<int>();
        while (sim.Phase == MatchPhase.Playing)
        {
            sim.Step([]);
            foreach (GameEvent e in sim.Events)
                if (e.Kind == EventKind.NaturalSpawned) { spawns.Add(sim.Tick); Assert.InRange(e.Amount, 10, 15); }
        }
        Assert.True(spawns.Count >= 8);
        for (int i = 2; i < spawns.Count; i++) Assert.True(spawns[i] - spawns[i - 2] >= 60 * 30);
    }
}
