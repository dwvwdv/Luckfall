namespace Luckfall.Shared;

/// <summary>
/// 分隊對戰：紅藍兩隊，比全隊氣運總和。隊友的爆竹不會炸到自己人，陣法也不會拖慢隊友；
/// 自己的爆竹照樣炸得到自己。個人戰的隊伍編號一律是 0。
/// </summary>
public static class Teams
{
    public const int None = 0, Red = 1, Blue = 2;
    /// <summary>索引即隊伍編號。</summary>
    public static readonly IReadOnlyList<string> Names = ["", "紅隊", "藍隊"];

    public static int Other(int team) => team == Red ? Blue : Red;

    /// <summary>不同人而且同隊。</summary>
    public static bool Allied(PlayerState a, PlayerState b) => a.Team != None && a.Team == b.Team && a != b;

    /// <summary>人比較少的那一隊；一樣多時是紅隊。</summary>
    public static int Smaller(IEnumerable<int> teams)
    {
        int[] all = [.. teams];
        return all.Count(t => t == Blue) < all.Count(t => t == Red) ? Blue : Red;
    }

    /// <summary>氣運最多的那一方是哪些人；並列時沒有贏家。</summary>
    public static int[] Winners(IReadOnlyList<PlayerState> players)
    {
        // 個人戰一人一方，用負的編號和隊伍分開
        var sides = players.GroupBy(p => p.Team == None ? -1 - p.Id : p.Team, (_, side) => side.ToArray()).ToArray();
        int best = sides.Max(side => side.Sum(p => p.Luck));
        return sides.Where(side => side.Sum(p => p.Luck) == best).ToArray() is [var only] ? [.. only.Select(p => p.Id)] : [];
    }

    /// <summary>補到至少 <paramref name="wanted"/> 人而且兩隊同樣多，總共要幾人；其中一隊超過上限的一半時只能補滿。</summary>
    public static int Total(IReadOnlyCollection<int> humans, int wanted)
    {
        int bigger = Math.Max(humans.Count(t => t == Red), humans.Count(t => t == Blue));
        return Math.Min(Math.Max((wanted + 1) / 2, bigger) * 2, MatchSim.MaxPlayers);
    }
}
