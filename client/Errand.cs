using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>每天三件的小差事。只看一局打完的成績，不依賴 Godot，測試可以直接用。</summary>
/// <param name="Need">做到多少算完成。數量是普通電腦打兩局左右的量（一局約炸中 16 次、撿到 600）。</param>
/// <param name="Gain">打完一局多了多少。</param>
public sealed record Errand(string Text, int Need, Func<Outing, int> Gain)
{
    public const int PerDay = 3;

    /// <summary>指定要用的職業，沒指定就是 null。</summary>
    public Profession? Job { get; init; }
    /// <summary>指定要去的場地，沒指定就是 null。</summary>
    public ArenaMap? Place { get; init; }

    /// <summary>同一天每次問都是同樣三件：一件累積數量，一件換職業，一件看怎麼打、打得如何。</summary>
    public static Errand[] On(DateOnly day)
    {
        int n = day.DayNumber;
        // 過節就去應景的那張場地；連著幾天都是同一張的（年節），只有頭一天換
        if (Festival.On(day) is { } feast && Festival.On(day.AddDays(-1))?.Map != feast.Map)
        {
            Errand feat = Skill(Maps.All.First(m => m.Name == feast.Map));
            return [.. Usual(n)[..2], feast.Name == feast.Map ? feat : feat with { Text = $"{feast.Name}：{feat.Text}" }];
        }
        return Usual(n);
    }

    private static Errand[] Usual(int n)
    {
        var job = (Profession)(n % Professions.All.Count);
        // 數量每輪錯開一格，才不會每次都配同一個職業；名次與打法天天換
        return [Amounts[(n + n / Professions.All.Count) % Amounts.Length], new($"用{job.Info().Name}打完一局", 1, o => o.Me.Profession == job ? 1 : 0) { Job = job }, n % (Results.Length + 1) is var at && at < Results.Length ? Results[at] : Skill(Maps.All[n / (Results.Length + 1) % Maps.All.Count])];
    }

    /// <summary>十七張場地輪流，學會過的也要再使一次；一局裡使出來就算，不必打贏。</summary>
    private static Errand Skill(ArenaMap map) => new($"在{map.Name}使出絕活", 1, o => o.Skilled == map ? 1 : 0) { Place = map };

    private static readonly Errand[] Amounts =
    [
        new("炸中別人 25 次", 25, o => o.Me.HitsLanded),
        new("撿到 1000 氣運", 1000, o => o.Me.Collected),
        new("炸中別人 35 次", 35, o => o.Me.HitsLanded),
        new("撿到 800 氣運", 800, o => o.Me.Collected),
        new("驚險閃過爆竹 6 次", 6, o => o.Dodges),
    ];

    private static readonly Errand[] Results =
    [
        new("拿到前三名", 1, o => o.Rank <= 3 ? 1 : 0),
        new("打完 3 局", 3, _ => 1),
        new("奪運一次", 1, o => o.Won ? 1 : 0),
        new("單機打今日場地", 1, o => o.Daily ? 1 : 0),
        new("帶著 130 氣運打完", 1, o => o.Me.Luck >= 130 ? 1 : 0),
        new("單機闖關過一關", 1, o => o.Passed ? 1 : 0),
    ];
}

/// <summary>一局打完時，差事要看的成績。</summary>
/// <param name="Dodges">驚險閃過幾次。</param>
/// <param name="Daily">打的是今日場地。</param>
/// <param name="Passed">闖關過了這一關。</param>
/// <param name="Skilled">這一局在哪張場地使出了絕活，沒使出來是 null。</param>
public readonly record struct Outing(PlayerView Me, int Rank, bool Won, int Dodges = 0, bool Daily = false, bool Passed = false, ArenaMap? Skilled = null);
