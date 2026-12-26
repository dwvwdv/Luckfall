namespace Luckfall.Shared.Tests;

/// <summary>皮影師的分身：花費、壽命、被炸散，以及對手的封包看不出真假。</summary>
public class DecoyTests
{
    private const Profession Puppet = Profession.ShadowPuppeteer;

    private static MatchSim Start(Profession[] cast, int[]? teams = null, int luck = 100, ulong seed = 1)
    {
        var sim = new MatchSim(Maps.Courtyard, [.. cast.Select((_, i) => $"{i}")], seed, new() { CountdownTicks = 1, StartingLuck = luck, NaturalFirstDelayTicks = 99999, BagTicksPerPlayer = 0 }, cast, teams);
        sim.Step([]);
        return sim;
    }

    private static MatchSim Cast(int luck = 100, ulong seed = 1)
    {
        MatchSim sim = Start([Puppet, Profession.Commoner], luck: luck, seed: seed);
        sim.Step([Buttons.Skill]);
        return sim;
    }

    [Fact]
    public void Each_cast_costs_two_luck_and_adds_one_decoy()
    {
        MatchSim sim = Cast();
        Assert.Equal(98, sim.Players[0].Luck);
        DecoyState d = Assert.Single(sim.Decoys);
        Assert.Equal(0, d.OwnerId);
        Assert.Equal(sim.Players[0].Motion.Pos, d.Body.Motion.Pos);
        while (sim.Players[0].Motion.SkillCooldown > 0) sim.Step([]);
        sim.Step([Buttons.Skill]);
        Assert.Equal((96, 2), (sim.Players[0].Luck, sim.Decoys.Count));
    }

    [Theory]
    [InlineData(0, false)] [InlineData(1, false)] [InlineData(2, true)]
    public void Without_two_luck_nothing_happens(int luck, bool works)
    {
        MatchSim sim = Cast(luck);
        Assert.Equal(works ? 1 : 0, sim.Decoys.Count);
        Assert.Equal(works ? luck - 2 : luck, sim.Players[0].Luck);
        Assert.Equal(works, sim.Players[0].Motion.SkillCooldown > 0);
    }

    [Fact]
    public void Decoy_lasts_at_most_twelve_seconds()
    {
        MatchSim sim = Cast();
        int lived = 0;
        while (sim.Decoys.Count > 0) { sim.Step([]); lived++; }
        Assert.InRange(lived, 12 * MatchConfig.TickRate - 1, 12 * MatchConfig.TickRate);
        Assert.Contains(sim.Events, e => e is { Kind: EventKind.DecoyGone, PlayerId: 0, OtherId: -1 });
    }

    /// <summary>誰的爆竹都炸得散，包括自己的；不算命中也不掉氣運。</summary>
    [Theory]
    [InlineData(0)] [InlineData(1)]
    public void Any_blast_scatters_the_decoy_without_counting_as_a_hit(int bomber)
    {
        MatchSim sim = Cast();
        PlayerState by = sim.Players[bomber];
        by.Motion.Pos = sim.Decoys[0].Body.Motion.Pos;
        var bomb = new Buttons[2];
        bomb[bomber] = Buttons.Bomb;
        sim.Step(bomb);
        Vec2 away = Maps.Courtyard.PlayerSpawns.MaxBy(s => s.DistanceTo(sim.Bombs[0].Body.Pos));
        sim.Players[0].Motion.Pos = sim.Players[1].Motion.Pos = away;
        while (sim.Bombs.Count > 0) sim.Step([]);
        Assert.Empty(sim.Decoys);
        Assert.Contains(sim.Events, e => e.Kind == EventKind.DecoyGone && e.PlayerId == 0 && e.OtherId == bomber);
        Assert.Equal((0, 98 + 100), (by.HitsLanded, sim.TotalLuck));
        Assert.Empty(sim.Orbs);
    }

    [Fact]
    public void Teammates_bombs_leave_the_decoy_alone_and_only_foes_are_fooled()
    {
        MatchSim sim = Start([Puppet, Profession.Commoner, Profession.Commoner], [Teams.Red, Teams.Red, Teams.Blue]);
        sim.Step([Buttons.Skill]);
        Assert.All((int[])[0, 1], viewer => Assert.True(Assert.Single(MatchSnapshot.Capture(sim, viewer).Decoys).Known));
        Assert.False(Assert.Single(MatchSnapshot.Capture(sim, 2).Decoys).Known);
        sim.Players[1].Motion.Pos = sim.Decoys[0].Body.Motion.Pos;
        sim.Step([Buttons.None, Buttons.Bomb]);
        while (sim.Bombs.Count > 0) sim.Step([]);
        Assert.Single(sim.Decoys);
    }

    /// <summary>對手拆開封包，本尊有一半的機會在分身的位子上；本人看到的永遠是真的。</summary>
    [Fact]
    public void Foes_cannot_tell_the_real_one_from_the_packet()
    {
        const int games = 400;
        int hidden = 0;
        for (int g = 0; g < games; g++)
        {
            MatchSim sim = Cast(seed: (ulong)g);
            PlayerCard[] cards = [.. sim.Players.Select(p => new PlayerCard(p.Name, p.Profession))];
            for (int t = 0; t < 20; t++) { sim.Decoys[0].Input = Buttons.Left; sim.Step([Buttons.Right]); }
            Vec2 real = sim.Players[0].Motion.Pos, fake = sim.Decoys[0].Body.Motion.Pos;
            Assert.True(real.DistanceTo(fake) > 40);

            MatchSnapshot Read(int viewer) => Wire.ReadSnapshot(Wire.Open(Wire.Snapshot(MatchSnapshot.Capture(sim, viewer), 0, sim.Players[viewer].Motion)).Body, cards).State;
            MatchSnapshot foe = Read(1), own = Read(0);
            Assert.True(own.Players[0].Pos.DistanceTo(real) < 1 && own.Decoys[0].Pos.DistanceTo(fake) < 1);
            Assert.True(own.Decoys[0].Known);
            Assert.Equal(0, foe.Decoys[0].TicksLeft);
            bool swapped = foe.Players[0].Pos.DistanceTo(real) > 1;
            Assert.True(foe.Players[0].Pos.DistanceTo(swapped ? fake : real) < 1 && foe.Decoys[0].Pos.DistanceTo(swapped ? real : fake) < 1);
            if (swapped) hidden++;

            // 一出手就露餡，位子換回來
            sim.Step([Buttons.Bomb]);
            Assert.True(Read(1).Players[0].Pos.DistanceTo(sim.Players[0].Motion.Pos) < 1);
        }
        Assert.InRange(hidden / (double)games, .4, .6);
    }

    /// <summary>不管怎麼放、怎麼散，對手看到的那群身體永遠剛好是本尊加上所有分身，不多不少。</summary>
    [Fact]
    public void Every_body_is_always_shown_exactly_once()
    {
        var nav = new NavGraph(Maps.Courtyard);
        Parallel.For(0, 24, g =>
        {
            var sim = new MatchSim(Maps.Courtyard, ["0", "1", "2", "3", "4", "5"], (ulong)g, null, [Puppet, Puppet, Puppet, Profession.TalismanAdept, Profession.Commoner, Puppet]);
            BotBrain[] bots = [.. sim.Players.Select(p => new BotBrain(p.Id, nav, (ulong)(g * 9 + p.Id), BotLevel.Hard))];
            var puppeteer = new Puppeteer(nav, (ulong)g);
            int most = 0;
            while (sim.Phase != MatchPhase.Finished)
            {
                Buttons[] inputs = [.. bots.Select(b => b.Think(sim))];
                puppeteer.Drive(sim);
                sim.Step(inputs);
                foreach (PlayerState p in sim.Players)
                {
                    DecoyState[] mine = [.. sim.Decoys.Where(d => d.OwnerId == p.Id)];
                    most = Math.Max(most, mine.Length);
                    Assert.Equal(new HashSet<PlayerState>([p, .. mine.Select(d => d.Body)]), new HashSet<PlayerState>([p.Shown, .. mine.Select(d => d.Shown)]));
                }
            }
            Assert.Equal(2, most);
        });
    }

    /// <summary>分身撿到的氣運算本尊的，而且撿東西不會讓對手看出真假。</summary>
    [Fact]
    public void Decoy_collects_luck_for_its_owner()
    {
        var nav = new NavGraph(Maps.Courtyard);
        int byDecoy = 0;
        for (ulong g = 0; g < 10; g++)
        {
            var sim = new MatchSim(Maps.Courtyard, ["0", "1"], g, new() { CountdownTicks = 1, StartingLuck = 100, NaturalFirstDelayTicks = 30, BagTicksPerPlayer = 0 }, [Puppet, Profession.Commoner]);
            sim.Step([]);
            sim.Step([Buttons.Skill]);
            var puppeteer = new Puppeteer(nav, g);
            while (sim.Decoys.Count > 0)
            {
                bool hidden = sim.Players[0].Shown != sim.Players[0];
                int luck = sim.Players[0].Luck;
                puppeteer.Drive(sim);
                sim.Step([]);
                GameEvent[] picked = [.. sim.Events.Where(e => e.Kind == EventKind.LuckPicked && e.PlayerId == 0)];
                Assert.Equal(luck + picked.Sum(e => e.Amount), sim.Players[0].Luck);
                if (sim.Decoys.Count > 0 && picked.Length > 0) Assert.Equal(hidden, sim.Players[0].Shown != sim.Players[0]);
                byDecoy += picked.Count(e => e.Pos.DistanceTo(sim.Players[0].Motion.Pos) > 60);
            }
        }
        Assert.True(byDecoy > 0);
    }

    /// <summary>分身會自己走動，不是站著等人炸。</summary>
    [Fact]
    public void Decoys_move_on_their_own()
    {
        var nav = new NavGraph(Maps.Courtyard);
        double moved = 0;
        for (int g = 0; g < 20; g++)
        {
            MatchSim sim = Cast(seed: (ulong)g);
            var puppeteer = new Puppeteer(nav, (ulong)g);
            while (sim.Decoys.Count > 0)
            {
                puppeteer.Drive(sim);
                if (MathF.Abs(sim.Decoys[0].Body.Motion.Vel.X) > 20 || !sim.Decoys[0].Body.Motion.OnGround) moved++;
                sim.Step([]);
            }
        }
        Assert.True(moved / (20 * Professions.DecoyTicks) > .6, $"{moved / (20 * Professions.DecoyTicks):P0}");
    }
}
