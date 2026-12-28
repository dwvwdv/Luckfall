using Luckfall.Client;
using Luckfall.Shared;

namespace Luckfall.Shared.Tests;

public class FestivalTests
{
    [Theory]
    [InlineData("2026-12-31", "跨年", "除夕")]
    [InlineData("2027-01-01", "2027", "除夕")]
    [InlineData("2027-02-05", "除夕夜", "除夕")]
    [InlineData("2027-02-06", "初一", "除夕")]
    [InlineData("2027-02-10", "初五", "除夕")]
    [InlineData("2027-02-20", "元宵", "燈會")]
    [InlineData("2027-06-09", "端午", "龍舟渡")]
    [InlineData("2027-09-15", "中秋", "雲海")]
    [InlineData("2027-10-08", "重陽", "懸山")]
    // 有閏月的年份：2025 閏六月、2028 閏五月，閏月的初五不再過一次端午
    [InlineData("2025-10-06", "中秋", "雲海")]
    [InlineData("2028-01-26", "初一", "除夕")]
    [InlineData("2028-05-28", "端午", "龍舟渡")]
    [InlineData("2028-10-03", "中秋", "雲海")]
    public void Festivals_fall_on_the_right_day(string day, string says, string map)
    {
        Festival? f = Festival.On(DateOnly.Parse(day));
        Assert.NotNull(f);
        Assert.Contains(says, f.Greeting);
        Assert.Equal(map, f.Map);
    }

    [Theory]
    [InlineData("2026-12-30")]
    [InlineData("2027-01-04")]
    [InlineData("2027-02-11")]
    [InlineData("2028-06-27")]
    [InlineData("1970-06-01")]
    [InlineData("2200-06-01")]
    public void Ordinary_days_say_nothing(string day) => Assert.Null(Festival.On(DateOnly.Parse(day)));

    [Fact]
    public void Greetings_fit_and_every_map_exists()
    {
        for (DateOnly day = new(2027, 1, 1); day.Year < 2040; day = day.AddDays(1))
        {
            if (Festival.On(day) is not { } f) continue;
            Assert.InRange(f.Greeting.Length, 1, 15);
            Assert.Contains(Maps.All, m => m.Name == f.Map);
        }
    }
}
