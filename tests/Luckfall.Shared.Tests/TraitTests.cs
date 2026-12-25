using Luckfall.Shared;

namespace Luckfall.Tests;

public class TraitTests
{
    [Fact]
    public void Named_bots_have_their_own_character_and_everyone_else_is_plain()
    {
        Assert.Equal(MatchSim.MaxPlayers, BotTrait.Cast.Select(c => c.Name).Distinct().Count());
        // 補四個電腦時也看得到不同個性
        Assert.True(BotTrait.Cast.Take(3).Select(c => c.Trait).Distinct().Count() >= 3);
        Assert.Equal(BotTrait.Brawler, BotTrait.Of("黑貓"));
        Assert.Equal(BotTrait.Plain, BotTrait.Of("小明"));
    }

    /// <summary>好鬥的比謹慎的常炸人，貪財的撿得比好鬥的多，但沒有哪種個性特別弱。</summary>
    [Fact]
    public void Characters_play_differently_but_none_is_hopeless()
    {
        const int games = 72;
        var landed = new int[4]; var collected = new int[4]; var luck = new int[4];
        NavGraph[] navs = [.. Maps.All.Select(m => { var n = new NavGraph(m); for (int k = 0; k < n.Count; k++) n.CostTo(0, k); return n; })];
        Parallel.For(0, games, g =>
        {
            int map = g % Maps.All.Count;
            var sim = new MatchSim(Maps.All[map], [.. Enumerable.Range(0, 8).Select(i => $"{i}")], (ulong)g + 1, new() { MatchTicks = 90 * MatchConfig.TickRate },
                [.. Enumerable.Range(0, 8).Select(i => (Profession)((i / 4 + i + g) % 4))]);
            BotBrain[] bots = [.. Enumerable.Range(0, 8).Select(i => new BotBrain(i, navs[map], (ulong)(g * 31 + i), BotLevel.Normal, BotTrait.All[i % 4]))];
            while (sim.Phase != MatchPhase.Finished) sim.Step([.. bots.Select(b => b.Think(sim))]);
            foreach (PlayerState p in sim.Players)
            {
                Interlocked.Add(ref landed[p.Id % 4], p.HitsLanded);
                Interlocked.Add(ref collected[p.Id % 4], p.LuckCollected);
                Interlocked.Add(ref luck[p.Id % 4], p.Luck);
            }
        });
        const int brawler = 0, miser = 1, wary = 2; // BotTrait.All 的順序
        Assert.True(landed[brawler] > landed[wary] * 1.05, $"炸中 {string.Join(" ", landed)}");
        Assert.True(collected[miser] > collected[brawler], $"撿取 {string.Join(" ", collected)}");
        Assert.True(luck.Min() > luck.Average() * .8, $"氣運 {string.Join(" ", luck)}");
    }
}
