using Luckfall.Shared;

namespace Luckfall.Tests;

public class BagTests
{
    private static readonly ArenaMap Room = new("福袋",
    [
        "##########################",
        .. Enumerable.Repeat("#........................#", 10),
        "#P...........L...........#",
        "##########################",
    ]);
    private const float Floor = 12 * ArenaMap.TileSize;

    /// <summary>站在指定位置、福袋不會自己掉下來的一局。</summary>
    private static MatchSim Start(params float[] x) => StartWith(new() { CountdownTicks = 1, BagTicksPerPlayer = 0 }, x);

    private static MatchSim StartWith(MatchConfig rules, params float[] x)
    {
        var sim = new MatchSim(Room, [.. x.Select((_, i) => $"{i}")], 1, rules, [.. x.Select(_ => Profession.TalismanAdept)]);
        for (int i = 0; i < x.Length; i++) sim.Players[i].Motion.Pos = new(x[i], Floor);
        sim.Step([]);
        return sim;
    }

    private static List<GameEvent> Run(MatchSim sim, int ticks, params Buttons[] first)
    {
        var seen = new List<GameEvent>();
        for (int t = 0; t < ticks; t++) { sim.Step(t == 0 ? first : []); seen.AddRange(sim.Events); }
        return seen;
    }

    [Fact]
    public void Bag_appears_and_arms_only_the_next_throw()
    {
        MatchSim sim = StartWith(new() { CountdownTicks = 1, BagFirstDelayTicks = 5 }, 13.5f * 16);
        List<GameEvent> seen = Run(sim, 40);
        Assert.Contains(seen, e => e.Kind == EventKind.BagSpawned);
        GameEvent got = Assert.Single(seen, e => e.Kind == EventKind.BagPicked);
        Assert.Equal(sim.Players[0].Trick, (Trick)got.Amount);
        Assert.NotEqual(Trick.None, sim.Players[0].Trick);
        Assert.Empty(sim.Bags);
        sim.Step([Buttons.Bomb]);
        Assert.All(sim.Bombs, b => Assert.Equal((Trick)got.Amount, b.Trick));
        Assert.Equal(Trick.None, sim.Players[0].Trick);
    }

    [Fact]
    public void Someone_already_carrying_one_leaves_the_next_bag()
    {
        MatchSim sim = StartWith(new() { CountdownTicks = 1, BagFirstDelayTicks = 5 }, 13.5f * 16);
        sim.Players[0].Trick = Trick.Big;
        Run(sim, 40);
        Assert.Single(sim.Bags);
    }

    [Fact]
    public void Big_one_reaches_farther()
    {
        foreach (Trick trick in new[] { Trick.None, Trick.Big })
        {
            MatchSim sim = Start(48, 48 + 75);
            sim.Players[0].Trick = trick;
            List<GameEvent> seen = Run(sim, 60, Buttons.Bomb);
            Assert.Equal(trick == Trick.Big, seen.Any(e => e.Kind == EventKind.PlayerHit && e.PlayerId == 1));
        }
    }

    [Fact]
    public void Rocket_flies_straight_and_goes_off_on_the_first_person_in_the_way()
    {
        MatchSim sim = Start(48, 48 + 160, 48 + 300);
        sim.Players[0].Trick = Trick.Rocket;
        sim.Players[0].Motion.Facing = 1;
        List<GameEvent> seen = Run(sim, 30, Buttons.Bomb);
        Assert.Equal([1], seen.Where(e => e.Kind == EventKind.PlayerHit).Select(e => e.PlayerId));
        Assert.InRange(Assert.Single(seen, e => e.Kind == EventKind.Exploded).Pos.X, 48 + 130, 48 + 165);
    }

    [Fact]
    public void Rocket_goes_off_at_the_wall()
    {
        MatchSim sim = Start(16 * 16);
        sim.Players[0].Trick = Trick.Rocket;
        sim.Players[0].Motion.Facing = 1;
        List<GameEvent> seen = Run(sim, 48, Buttons.Bomb);
        Assert.InRange(Assert.Single(seen, e => e.Kind == EventKind.Exploded).Pos.X, 24 * 16, 25 * 16);
        Assert.Equal(0, sim.Players[0].ActiveBombs);
    }

    [Fact]
    public void Scatter_throws_three_and_gives_every_slot_back()
    {
        MatchSim sim = Start(13 * 16);
        sim.Players[0].Trick = Trick.Scatter;
        sim.Step([Buttons.Bomb]);
        Assert.Equal(3, sim.Bombs.Count);
        List<GameEvent> seen = Run(sim, 60);
        Assert.Equal(3, seen.Count(e => e.Kind == EventKind.Exploded));
        Assert.Equal(0, sim.Players[0].ActiveBombs);
    }

    [Fact]
    public void Being_hit_knocks_the_unused_one_loose()
    {
        MatchSim sim = Start(48, 48 + 30);
        sim.Players[1].Trick = Trick.Rocket;
        for (int t = 0; t < 60 && sim.Players[1].Trick != Trick.None; t++) sim.Step(t == 0 ? [Buttons.Bomb] : []);
        Assert.Equal(Trick.Rocket, Assert.Single(sim.Bags).Trick);
    }

    /// <summary>不影響原本的氣運與亂數：沒有人動時，有沒有福袋都一樣。</summary>
    [Fact]
    public void Bags_never_change_the_amount_of_luck()
    {
        MatchSim with = StartWith(new() { CountdownTicks = 1 }, 48, 300), without = Start(48, 300);
        for (int t = 0; t < 1800; t++) { with.Step([]); without.Step([]); Assert.Equal(without.TotalLuck, with.TotalLuck); }
    }

    [Fact]
    public void Snapshot_carries_bags_and_tricks_but_not_what_is_inside()
    {
        MatchSim sim = StartWith(new() { CountdownTicks = 1, BagFirstDelayTicks = 2 }, 48, 100);
        sim.Players[0].Trick = Trick.Scatter;
        sim.Players[1].Trick = Trick.Rocket;
        Run(sim, 3, Buttons.Bomb);
        MatchSnapshot s = MatchSnapshot.Capture(sim, 0);
        var (_, body) = Wire.Open(Wire.Snapshot(s, 1, sim.Players[0].Motion));
        MatchSnapshot got = Wire.ReadSnapshot(body, [.. sim.Players.Select(p => new PlayerCard(p.Name, p.Profession))]).State;
        Assert.Equal([Trick.None, Trick.Rocket], got.Players.Select(p => p.Trick));
        Assert.Equal(3, got.Bombs.Count(b => b is { Trick: Trick.Scatter, OwnerId: 0 }));
        Assert.Equal(sim.Bags[0].Id, Assert.Single(got.Bags).Id);
    }

    [Fact]
    public void Unknown_firecracker_kind_is_rejected()
    {
        MatchSim sim = Start(48);
        sim.Step([Buttons.Bomb]);
        MatchSnapshot s = MatchSnapshot.Capture(sim, 0);
        s.Bombs = [s.Bombs[0] with { Trick = (Trick)9 }];
        var (_, body) = Wire.Open(Wire.Snapshot(s, 1, sim.Players[0].Motion));
        Assert.Throws<InvalidDataException>(() => Wire.ReadSnapshot(body, [new("甲", Profession.TalismanAdept)]));
    }

    /// <summary>八人混戰時滿地都是氣運，快照仍要裝得進單一封包，否則切成兩片後更容易掉。</summary>
    [Fact]
    public void Crowded_snapshot_fits_one_packet_and_keeps_every_orb()
    {
        var sim = new MatchSim(Maps.All[0], [.. Enumerable.Range(0, 8).Select(i => $"{i}")], 1);
        var rng = new DetRandom(3);
        MatchSnapshot now = MatchSnapshot.Capture(sim, 0);
        OrbView[] orbs = [.. Enumerable.Range(0, 150).Select(i => new OrbView(4000 + i * 3, new(rng.Range(0f, 1000f), rng.Range(0f, 1000f)), 1 + i * 7 % 130, i % 5 == 0, 900 - i * 6))];
        var s = new MatchSnapshot
        {
            Tick = 1, Phase = MatchPhase.Playing, CountdownLeft = 0, TicksLeft = 1, PendingNatural = null, Players = now.Players, Orbs = orbs, Fallen = 0,
            Bombs = [.. Enumerable.Range(0, 10).Select(i => new BombView(i, i % 8, new(i, i), 9, Trick.None))], Zones = [], Bags = [], Decoys = [], Traps = [], Works = [], SkillCooldown = 0,
        };
        byte[] packet = Wire.Snapshot(s, 1, sim.Players[0].Motion);
        Assert.InRange(packet.Length, 1, 1200);
        OrbView[] got = Wire.ReadSnapshot(Wire.Open(packet).Body, [.. sim.Players.Select(p => new PlayerCard(p.Name, p.Profession))]).State.Orbs;
        Assert.Equal(orbs.Select(o => (o.Id, o.Value, o.Natural, Math.Min(o.Life, 127))), got.Select(o => (o.Id, o.Value, o.Natural, o.Life)));
        Assert.All(orbs.Zip(got), o => Assert.True(o.First.Pos.DistanceTo(o.Second.Pos) < .2f));
        Assert.All(Maps.All, m => Assert.True(Math.Max(m.PixelWidth, m.PixelHeight) < 1024, $"{m.Name} 太大，氣運的位置裝不下"));
    }
}
