namespace Luckfall.Shared.Tests;

/// <summary>特別玩法要讓人感覺得到差別，但不能把電腦的強弱打亂。</summary>
public class TwistTests
{
    [Theory]
    [InlineData(Twist.Bags, 1.05)]
    [InlineData(Twist.Bombs, 1.15)] // 電腦要用到多出來的爆竹，不然和一般玩法一樣
    [InlineData(Twist.Both, 1.25)]
    [InlineData(Twist.Fireworks, 1.5)]
    public void Twists_make_matches_livelier_and_keep_the_levels_in_order(Twist twist, double livelier)
    {
        var (usual, _) = Play(Twist.None);
        var (hits, luck) = Play(twist);
        Assert.True(hits > usual * livelier, $"命中 {hits}，一般 {usual}");
        Assert.True(luck[0] < luck[1] && luck[1] < luck[2], string.Join("、", luck));
    }

    [Fact]
    public void Fireworks_hand_everyone_a_new_trick_soon_after_the_last_one()
    {
        MatchConfig rules = Twist.Fireworks.Apply(new());
        var sim = new MatchSim(Maps.Courtyard, ["甲", "乙"], 5, rules);
        void Run(int ticks, Buttons first = Buttons.None) { for (int i = 0; i < ticks; i++) sim.Step([first, Buttons.None]); }
        Run(rules.CountdownTicks + rules.TrickRefillTicks - 1);
        Assert.All(sim.Players, p => Assert.Equal(Trick.None, p.Trick));
        Run(1);
        Assert.All(sim.Players, p => Assert.NotEqual(Trick.None, p.Trick));
        Run(1, Buttons.Bomb);
        Assert.Equal(Trick.None, sim.Players[0].Trick);
        Assert.NotEqual(Trick.None, sim.Bombs[0].Trick);
        Assert.NotEqual(Trick.None, sim.Players[1].Trick);
        Run(rules.TrickRefillTicks);
        Assert.NotEqual(Trick.None, sim.Players[0].Trick);
        Run(60 * MatchConfig.TickRate);
        Assert.DoesNotContain(sim.Events, e => e.Kind == EventKind.BagSpawned);
    }

    [Fact]
    public void Bots_bring_different_professions_every_match_without_leaving_the_least_used_out()
    {
        var rng = new DetRandom(1);
        var seen = new HashSet<Profession>();
        for (int m = 0; m < 40; m++)
        {
            Profession[] cast = Professions.Cast([Profession.Commoner, Profession.Commoner], new int[6], rng);
            Assert.Equal([Profession.Commoner, Profession.Commoner], cast[..2]);
            Assert.Equal(5, cast.Distinct().Count());
            seen.UnionWith(cast);
        }
        Assert.Equal(Professions.All.Count, seen.Count);
        // 分隊時先看自己這隊：每隊四個人都不重複
        int[] teams = [Teams.Red, Teams.Blue, Teams.Red, Teams.Blue, Teams.Red, Teams.Blue, Teams.Red, Teams.Blue];
        Profession[] sides = Professions.Cast([Profession.Commoner, Profession.Commoner], teams, rng);
        Assert.All([Teams.Red, Teams.Blue], t => Assert.Equal(4, sides.Where((_, i) => teams[i] == t).Distinct().Count()));
    }

    [Fact]
    public void Rotating_twists_go_through_all_of_them_and_never_repeat_back_to_back()
    {
        for (ulong seed = 0; seed < 50; seed++)
        {
            var order = new TwistOrder(new(seed));
            Twist[] played = [.. Enumerable.Range(0, 20).Select(_ => order.Next(Twist.Rotate))];
            Assert.All(played.Chunk(5), five => Assert.Equal(5, five.Distinct().Count()));
            Assert.All(played.Zip(played.Skip(1)), pair => Assert.NotEqual(pair.First, pair.Second));
            Assert.DoesNotContain(played, t => t is Twist.None or Twist.Rotate);
            Assert.Equal(Twist.Bags, order.Next(Twist.Bags));
        }
    }

    [Fact]
    public void Lots_ignore_what_everyone_picked()
    {
        var rng = new DetRandom(2);
        var first = new HashSet<Profession>();
        for (int m = 0; m < 60; m++)
        {
            Profession[] cast = Professions.Cast([.. new Profession[8].Select(_ => Profession.Commoner)], new int[8], rng, lots: true);
            Assert.Equal(8, cast.Distinct().Count());
            first.Add(cast[0]);
        }
        Assert.Equal(Professions.All.Count, first.Count);
    }

    /// <summary>六個電腦、三種難度各兩個，數命中與各難度的氣運。</summary>
    private static (int Hits, int[] Luck) Play(Twist twist)
    {
        const int matches = 60, players = 6;
        var nav = new NavGraph(Maps.Courtyard);
        // 尋路快取不是執行緒安全的，先填滿
        for (int n = 0; n < nav.Count; n++) nav.CostTo(0, n);
        int hits = 0;
        var luck = new int[3];
        Parallel.For(0, matches, m =>
        {
            var sim = new MatchSim(Maps.Courtyard, [.. Enumerable.Range(0, players).Select(i => $"{i}")], (ulong)m + 52000,
                twist.Apply(new() { MatchTicks = 180 * MatchConfig.TickRate }), [.. Enumerable.Range(0, players).Select(i => (Profession)((i + m) % 4))]);
            BotBrain[] bots = [.. Enumerable.Range(0, players).Select(i => new BotBrain(i, nav, (ulong)(m * 91 + i), (BotLevel)((i + m) % 3)))];
            var inputs = new Buttons[players];
            while (sim.Phase != MatchPhase.Finished)
            {
                for (int i = 0; i < players; i++) inputs[i] = bots[i].Think(sim);
                sim.Step(inputs);
                Interlocked.Add(ref hits, sim.Events.Count(e => e.Kind == EventKind.PlayerHit));
            }
            for (int i = 0; i < players; i++) Interlocked.Add(ref luck[(i + m) % 3], sim.Players[i].Luck);
        });
        return (hits, luck);
    }
}
