using Luckfall.Client;
using Luckfall.Shared;

namespace Luckfall.Tests;

public class PaceTests
{
    private static BotLevel?[] Play(BotLevel level, int players, params int[] ranks)
    {
        Pace pace = default;
        var said = new List<BotLevel?>();
        foreach (int rank in ranks)
        {
            (pace, BotLevel? advice) = pace.After(level, rank, players);
            said.Add(advice);
        }
        return [.. said];
    }

    [Fact]
    public void Three_good_games_in_a_row_ask_for_stronger_bots_once() =>
        Assert.Equal([null, null, BotLevel.Normal, null], Play(BotLevel.Easy, 8, 1, 2, 1, 1));

    [Fact]
    public void Three_bad_games_in_a_row_ask_for_weaker_bots() =>
        Assert.Equal([null, null, BotLevel.Normal], Play(BotLevel.Hard, 4, 4, 4, 4));

    [Theory]
    [InlineData(BotLevel.Hard, 1, 1, 1)]
    [InlineData(BotLevel.Easy, 8, 8, 8)]
    [InlineData(BotLevel.Normal, 1, 3, 1, 1)]
    [InlineData(BotLevel.Normal, 1, 1, 8, 1)]
    [InlineData(BotLevel.Normal, 3, 4, 5, 6)]
    public void Stays_quiet_otherwise(BotLevel level, params int[] ranks) => Assert.All(Play(level, 8, ranks), Assert.Null);

    [Fact]
    public void Changing_the_bots_starts_over()
    {
        Pace pace = default(Pace).After(BotLevel.Easy, 1, 8).Next.After(BotLevel.Easy, 1, 8).Next;
        Assert.Null(pace.After(BotLevel.Normal, 1, 8).Advice);
    }
}
