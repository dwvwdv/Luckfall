namespace Luckfall.Shared;

/// <summary>
/// 分隊對戰：紅藍兩隊，比全隊氣運總和（人數不同時比平均）。隊友的爆竹不會炸到自己人，陣法也不會拖慢隊友；
/// 自己的爆竹照樣炸得到自己。個人戰的隊伍編號一律是 0。
/// </summary>
public static class Teams
{
    public const int None = 0, Red = 1, Blue = 2;
    /// <summary>索引即隊伍編號。</summary>
    public static readonly IReadOnlyList<string> Names = ["", "紅隊", "藍隊"];

    public static int Other(int team) => team == Red ? Blue : Red;

    /// <summary>前一半一隊，後一半一隊。</summary>
    public static int[] Halves(int players) => [.. Enumerable.Range(0, players).Select(i => i * 2 < players ? Red : Blue)];
    /// <summary>輪流分到兩隊。</summary>
    public static int[] Alternate(int players) => [.. Enumerable.Range(0, players).Select(i => i % 2 == 0 ? Red : Blue)];

    /// <summary>不同人而且同隊。</summary>
    public static bool Allied(PlayerState a, PlayerState b) => a.Team != None && a.Team == b.Team && a != b;

    /// <summary>人比較少的那一隊；一樣多時是紅隊。</summary>
    public static int Smaller(IEnumerable<int> teams)
    {
        int[] all = [.. teams];
        return all.Count(t => t == Blue) < all.Count(t => t == Red) ? Blue : Red;
    }

    /// <summary>至少幾個人才值得重新分隊；兩個人怎麼分都是一對一。</summary>
    public const int DealFrom = 3;

    /// <summary>重新抽成人數最接近的兩隊，多出來的一人隨機歸隊。一定和 <paramref name="now"/> 不同組，只是紅藍對調不算換過。</summary>
    public static int[] Deal(IReadOnlyList<int> now, DetRandom rng)
    {
        if (now.Count < DealFrom) return [.. now];
        while (true)
        {
            int extra = rng.Range(Red, Blue);
            int[] next = [.. Enumerable.Range(0, now.Count).Select(i => i % 2 == 0 ? extra : Other(extra))];
            for (int i = next.Length - 1; i > 0; i--)
            {
                int j = rng.Range(0, i);
                (next[i], next[j]) = (next[j], next[i]);
            }
            // 每個人和第一個人是不是同隊，全都沒變就是同樣的兩組
            if (Enumerable.Range(1, now.Count - 1).Any(i => next[i] == next[0] != (now[i] == now[0]))) return next;
        }
    }

    /// <summary>一隊的成績：全隊總和；沒有電腦時兩隊人數可能不同，那就比平均每人，否則人少的一開場就輸了。</summary>
    public static int Luck(IEnumerable<(int Team, int Luck)> players, int team)
    {
        var all = players.ToArray();
        int mine = all.Count(p => p.Team == team), sum = all.Where(p => p.Team == team).Sum(p => p.Luck);
        return mine == 0 || mine == all.Count(p => p.Team == Other(team)) ? sum : (int)MathF.Round((float)sum / mine);
    }

    /// <summary>氣運最多的那一方是哪些人；並列時沒有贏家。</summary>
    public static int[] Winners(IReadOnlyList<PlayerState> players)
    {
        int Score(PlayerState p) => p.Team == None ? p.Luck : Luck(players.Select(q => (q.Team, q.Luck)), p.Team);
        int best = players.Max(Score);
        PlayerState[] top = [.. players.Where(p => Score(p) == best)];
        return top.All(p => p == top[0] || Allied(p, top[0])) ? [.. top.Select(p => p.Id)] : [];
    }

    /// <summary>補到至少 <paramref name="wanted"/> 人而且兩隊同樣多，總共要幾人；其中一隊超過上限的一半時只能補滿。</summary>
    public static int Total(IReadOnlyCollection<int> humans, int wanted)
    {
        int bigger = Math.Max(humans.Count(t => t == Red), humans.Count(t => t == Blue));
        return Math.Min(Math.Max((wanted + 1) / 2, bigger) * 2, MatchSim.MaxPlayers);
    }
}
