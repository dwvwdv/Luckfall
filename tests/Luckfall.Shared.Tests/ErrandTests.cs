using Luckfall.Client;
using Luckfall.Shared;
using Xunit;

namespace Luckfall.Shared.Tests;

public class ErrandTests
{
    private static readonly DateOnly Start = new(2026, 12, 28);

    [Fact]
    public void Everyday_has_three_errands_and_every_profession_gets_its_turn()
    {
        HashSet<string> seen = [];
        for (int i = 0; i < 360; i++)
        {
            Errand[] list = Errand.On(Start.AddDays(i));
            Assert.Equal(Errand.PerDay, list.Length);
            Assert.All(list, e => Assert.True(e.Need > 0));
            Assert.Equal(list.Select(e => e.Text), Errand.On(Start.AddDays(i)).Select(e => e.Text));
            // 節日那天多寫節日名，另外測
            if (Festival.On(Start.AddDays(i)) == null) seen.UnionWith(list.Select(e => e.Text));
        }
        Assert.All(Professions.All, p => Assert.Contains(seen, t => t.Contains(p.Name)));
        // 5 種數量、每種職業、6 種打法，以及每張場地的絕活都輪得到
        Assert.Equal(5 + Professions.All.Count + 6 + Maps.All.Count, seen.Count);
    }

    [Fact]
    public void A_feat_only_counts_in_the_arena_of_the_day()
    {
        Errand[] feats = [.. Enumerable.Range(0, 360).Select(i => Errand.On(Start.AddDays(i))[2]).Where(e => e.Place != null)];
        Assert.Equal(Maps.All.Count, feats.Select(e => e.Place).Distinct().Count());
        foreach (Errand e in feats)
        {
            Assert.NotEqual("", Feat.How(e.Place!));
            Assert.Equal(1, e.Gain(new(default, 4, false, Skilled: e.Place)));
            Assert.Equal(0, e.Gain(new(default, 1, true, Skilled: Maps.All.First(m => m != e.Place))));
            Assert.Equal(0, e.Gain(new(default, 1, true)));
        }
    }

    /// <summary>照著差事去打，一天之內做得完：普通電腦打三局的成績就夠。</summary>
    [Fact]
    public void Three_ordinary_games_are_enough_for_the_amounts()
    {
        for (int i = 0; i < 60; i++)
        {
            Errand amount = Errand.On(Start.AddDays(i))[0];
            var match = new LocalMatch(Maps.All[i % Maps.All.Count], 4, Profession.Commoner, BotLevel.Normal, 7, true, new());
            PlayerView me = match.Current!.Players[0] with { HitsLanded = 14, Collected = 500 };
            Assert.InRange(amount.Gain(new(me, 4, false, Dodges: 3)) * 3, amount.Need, int.MaxValue);
        }
    }
}
