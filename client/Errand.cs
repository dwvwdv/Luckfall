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

    /// <summary>同一天每次問都是同樣三件：一件累積數量，一件換職業，一件看名次或局數。</summary>
    public static Errand[] On(DateOnly day)
    {
        int n = day.DayNumber;
        var job = (Profession)(n % Professions.All.Count);
        return [Amounts[n % Amounts.Length], new($"用{job.Info().Name}打完一局", 1, o => o.Me.Profession == job ? 1 : 0) { Job = job }, Results[n / 2 % Results.Length]];
    }

    private static readonly Errand[] Amounts =
    [
        new("炸中別人 25 次", 25, o => o.Me.HitsLanded),
        new("撿到 1000 氣運", 1000, o => o.Me.Collected),
        new("炸中別人 35 次", 35, o => o.Me.HitsLanded),
        new("撿到 800 氣運", 800, o => o.Me.Collected),
    ];

    private static readonly Errand[] Results =
    [
        new("拿到前三名", 1, o => o.Rank <= 3 ? 1 : 0),
        new("打完 3 局", 3, _ => 1),
        new("奪運一次", 1, o => o.Won ? 1 : 0),
    ];
}

/// <summary>一局打完時，差事要看的成績。</summary>
public readonly record struct Outing(PlayerView Me, int Rank, bool Won);
