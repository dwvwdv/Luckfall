namespace Luckfall.Shared;

/// <summary>結算時依這一局的表現給的稱號，只是讓大家有話題，不影響名次與戰績。</summary>
public static class Titles
{
    public const string Peaceful = "悶聲發財", Lucky = "福大命大", Bomber = "爆竹大王", Unlucky = "散財童子", Passing = "過路財神", Collector = "財源廣進", Tourist = "遊山玩水";
    /// <summary>順序即網路上的編號，只能往後加；0 是沒戴。</summary>
    public static readonly IReadOnlyList<string> Worn = ["", Peaceful, Lucky, Bomber, Unlucky, Passing, Collector, Tourist, .. Mastery.Take(4), Conqueror, Mastery[4], Champion, Versatile, .. Mastery.Skip(5)];
    /// <summary>單機闖關九關全過才有。</summary>
    public const string Conqueror = "過關斬將";
    /// <summary>好友房系列賽的總冠軍，至少要贏過一位真人。</summary>
    public const string Champion = "獨占鰲頭";
    /// <summary>每張內建場地的絕活（<see cref="Feat"/>）都使出過才有。</summary>
    public const string Versatile = "身懷絕技";
    /// <summary>用同一個職業奪運 <see cref="MasteryWins"/> 次才有的稱號，順序同 <see cref="Profession"/>。</summary>
    public static IReadOnlyList<string> Mastery => ["符到財來", "八卦宗師", "鐵口直斷", "傻人傻福", "以假亂真", "時來運轉", "步步驚心", "鬼斧神工"];
    public const int MasteryWins = 10;
    /// <summary>炸中或被炸至少要這麼多次才值得一提。</summary>
    private const int Notable = 4;

    /// <summary>每人最多一個，同一個稱號只給一個人；並列時不給。沒有稱號的是空字串，索引即玩家編號。</summary>
    public static string[] Award(IReadOnlyList<PlayerView> players)
    {
        var titles = new string[players.Count];
        Array.Fill(titles, "");
        // 前面的比較難得，已經有稱號的人不再拿後面的
        void Give(string title, PlayerView? who) { if (who is { } p && titles[p.Id] == "") titles[p.Id] = title; }
        PlayerView? Most(Func<PlayerView, int> of, int least)
        {
            PlayerView[] top = [.. players.OrderByDescending(of).Take(2)];
            return of(top[0]) >= least && (top.Length == 1 || of(top[0]) > of(top[1])) ? top[0] : null;
        }

        // 開局沒多久就結束時，被炸得少不算什麼
        bool lively = players.Sum(p => p.HitsTaken) >= players.Count * 2;
        PlayerView? winner = Most(p => p.Luck, 1), collector = Most(p => p.Collected, 1);
        // 榜首炸中的次數不到平均的七成
        if (lively && winner is { } w && w.HitsLanded * 10 * players.Count < players.Sum(p => p.HitsLanded) * 7) Give(Peaceful, w);
        if (lively) Give(Lucky, Most(p => -p.HitsTaken, int.MinValue));
        Give(Bomber, Most(p => p.HitsLanded, Notable));
        Give(Unlucky, Most(p => p.HitsTaken, Notable));
        // 撿得最多，最後卻沒留住
        if (collector is { } c) Give(players.Count(p => p.Luck > c.Luck) * 2 >= players.Count ? Passing : Collector, c);
        if (lively) Give(Tourist, Most(p => -p.HitsLanded, int.MinValue));
        return titles;
    }
}
