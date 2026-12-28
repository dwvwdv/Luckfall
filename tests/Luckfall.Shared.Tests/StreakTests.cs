using Luckfall.Client;

namespace Luckfall.Tests;

public class StreakTests
{
    private static readonly DateTime Today = new(2027, 1, 2);

    [Theory]
    [InlineData(0)]
    [InlineData(1, 0)]
    [InlineData(3, 0, 1, 2)]
    [InlineData(2, 1, 2)]
    [InlineData(1, 0, 2, 3)]
    [InlineData(0, 2, 3)]
    [InlineData(2, 0, 0, 1)]
    public void Counts_back_to_the_first_missed_day(int run, params int[] daysAgo) =>
        Assert.Equal(run, Streak.Of(daysAgo.Select(d => Today.AddDays(-d).AddHours(d)), Today.AddHours(9)));
}
