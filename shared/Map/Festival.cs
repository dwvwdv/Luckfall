using System.Globalization;

namespace Luckfall.Shared;

/// <summary>過節那天該去的場地。農曆由 .NET 換算，不必連網。</summary>
/// <param name="Name">兩個字，蓋得進縮圖的章。</param>
public sealed record Festival(string Name, string Greeting, ArenaMap Map)
{
    private static readonly ChineseLunisolarCalendar Lunar = new();

    private static readonly Festival
        Eve = new("除夕", "今晚除夕，街上的爆竹放不完", Maps.NewYearEve),
        Spring = new("新春", "新年頭三天，到廟埕搶頭香", Maps.Courtyard),
        Lantern = new("元宵", "今天元宵，燈會最亮的一晚", Maps.Lanterns),
        Dragon = new("端午", "今天端午，龍舟都下水了", Maps.Ferry),
        Moon = new("中秋", "今天中秋，雲海上看得到玉兔", Maps.CloudSea),
        Climb = new("重陽", "今天重陽，登高去", Maps.Cliff),
        Winter = new("冬至", "今天冬至，泡個溫泉暖身子", Maps.HotSpring);

    /// <summary>這一天是什麼節日，平常日子是 null。</summary>
    public static Festival? On(DateOnly day)
    {
        // 換算表只到 2101 年初；電腦日期錯得離譜時當作平常日子
        if (day.Year is < 2001 or > 2099) return null;
        if (day == Solstice(day.Year)) return Winter;
        // 臘月有時三十天、有時二十九天，看隔天是不是初一最準
        if (LunarDate(day.AddDays(1)) == (1, 1)) return Eve;
        return LunarDate(day) switch
        {
            (1, <= 3) => Spring,
            (1, 15) => Lantern,
            (5, 5) => Dragon,
            (8, 15) => Moon,
            (9, 9) => Climb,
            _ => null,
        };
    }

    /// <summary>農曆幾月幾日；閏月不過節，月份回傳 0。</summary>
    private static (int Month, int Day) LunarDate(DateOnly day)
    {
        DateTime at = day.ToDateTime(default);
        // 有閏月的年，閏月排在第幾個，後面的月份編號都多一
        int month = Lunar.GetMonth(at), leap = Lunar.GetLeapMonth(Lunar.GetYear(at));
        return (leap == 0 || month < leap ? month : month == leap ? 0 : month - 1, Lunar.GetDayOfMonth(at));
    }

    /// <summary>冬至在十二月二十一到二十三日之間，用二十一世紀節氣的近似公式算。</summary>
    private static DateOnly Solstice(int year)
    {
        int y = year % 100;
        return new(year, 12, (int)(y * .2422 + 21.94) - y / 4);
    }
}
