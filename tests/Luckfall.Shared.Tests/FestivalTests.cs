using Luckfall.Client;

namespace Luckfall.Shared.Tests;

public class FestivalTests
{
    /// <summary>日期用別的農曆與天文套件核對過；2025 年閏六月、2028 年閏五月，2027 年臘月只有二十九天。</summary>
    [Theory]
    [InlineData("2025-01-28", "除夕")]
    [InlineData("2025-01-29", "新春")]
    [InlineData("2025-02-12", "元宵")]
    [InlineData("2025-05-31", "端午")]
    [InlineData("2025-10-06", "中秋")]
    [InlineData("2025-10-29", "重陽")]
    [InlineData("2025-12-21", "冬至")]
    [InlineData("2026-02-16", "除夕")]
    [InlineData("2026-02-19", "新春")]
    [InlineData("2026-02-20", null)]
    [InlineData("2026-06-19", "端午")]
    [InlineData("2026-09-25", "中秋")]
    [InlineData("2026-12-22", "冬至")]
    [InlineData("2026-12-28", null)]
    [InlineData("2027-02-05", "除夕")]
    [InlineData("2027-02-20", "元宵")]
    [InlineData("2028-05-28", "端午")]
    [InlineData("2028-06-27", null)]
    [InlineData("2028-10-03", "中秋")]
    public void Falls_on_the_right_day(string day, string? name) => Assert.Equal(name, Festival.On(DateOnly.Parse(day))?.Name);

    [Fact]
    public void Every_year_has_the_same_nine_days_and_the_errand_follows()
    {
        for (int year = 2026; year < 2060; year++)
        {
            DateOnly[] days = [.. Enumerable.Range(0, DateTime.IsLeapYear(year) ? 366 : 365).Select(new DateOnly(year, 1, 1).AddDays)];
            DateOnly[] feasts = [.. days.Where(d => Festival.On(d) != null)];
            Assert.Equal(9, feasts.Length);
            foreach (DateOnly d in feasts)
            {
                Errand[] list = Errand.On(d);
                Assert.Equal(Errand.PerDay, list.Length);
                Assert.Same(Festival.On(d)!.Map, list[2].Place);
                Assert.Equal(1, list[2].Gain(new(default, 4, false, Skilled: list[2].Place)));
            }
        }
    }

    [Fact]
    public void Names_fit_the_stamp() =>
        Assert.All(Enumerable.Range(0, 366).Select(i => Festival.On(new DateOnly(2026, 1, 1).AddDays(i))).OfType<Festival>(), f => Assert.Equal(2, f.Name.Length));
}
