using System.Globalization;

namespace Luckfall.Client;

/// <summary>過節那幾天，主頁換一句應景的話，右邊先播應景的場地。只看日期，不依賴 Godot，測試可以直接用。</summary>
/// <param name="Name">兩個字，蓋在場地縮圖的章上。</param>
/// <param name="Greeting">放在標題底下，最多十五個字。</param>
/// <param name="Map">先播哪一張場地。</param>
public sealed record Festival(string Name, string Greeting, string Map)
{
    /// <summary>過年的幾天，主頁配樂加上鑼鼓；中秋、重陽這類節日照常。</summary>
    public bool Drums => Map == "除夕";

    private static readonly ChineseLunisolarCalendar Lunar = new();

    /// <summary>不是節日就是 null。</summary>
    public static Festival? On(DateOnly day) => ByLunar(day) ?? (day.Month, day.Day) switch
    {
        (12, 31) => new("跨年", "今晚跨年，一起奪運到零點", "除夕"),
        (1, <= 3) => new("新年", $"新年快樂！{day.Year} 鴻運當頭", "除夕"),
        (12, var date) when date == Solstice(day.Year) => new("冬至", "冬至到了，泡個溫泉暖身子", "溫泉"),
        _ => null,
    };

    /// <summary>冬至在十二月二十一到二十三日之間，用二十一世紀節氣的近似公式算。</summary>
    private static int Solstice(int year) => (int)(year % 100 * .2422 + 21.94) - year % 100 / 4;

    private static Festival? ByLunar(DateOnly day)
    {
        // 曆法只算得到 2101 年初，電腦時鐘亂跳時不要當掉
        if (day.Year is < 1950 or > 2100) return null;
        // 隔天是大年初一就是除夕，臘月有時只有二十九天
        if (Date(day.AddDays(1)) == (1, 1)) return new("除夕", "除夕夜，放爆竹迎好運", "除夕");
        return Date(day) switch
        {
            (1, <= 5 and var n) => new("春節", $"恭喜發財！今天大年初{"一二三四五"[n - 1]}", "除夕"),
            (1, 15) => new("元宵", "元宵節快樂，一起賞花燈", "燈會"),
            (5, 5) => new("端午", "端午節快樂，今天來划龍舟", "龍舟渡"),
            (8, 15) => new("中秋", "中秋節快樂，月圓人團圓", "雲海"),
            (9, 9) => new("重陽", "重陽登高，運氣步步高升", "懸山"),
            _ => null,
        };
    }

    /// <summary>農曆的月與日；閏月不過節，月份回傳 0。</summary>
    private static (int Month, int Day) Date(DateOnly day)
    {
        DateTime at = day.ToDateTime(TimeOnly.MinValue);
        int month = Lunar.GetMonth(at), leap = Lunar.GetLeapMonth(Lunar.GetYear(at));
        // 閏月排在同名的月份後面，之後的編號都多一
        return (leap == 0 || month < leap ? month : month == leap ? 0 : month - 1, Lunar.GetDayOfMonth(at));
    }
}
