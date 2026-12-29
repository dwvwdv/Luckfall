namespace Luckfall.Shared;

/// <summary>
/// 幾個人用同一台電腦進同一間線上房間。伺服器上每個人都是一般的連線與座位，
/// 只有 1P 需要票證；其他人拿 1P 的座位憑證進房，1P 被請離時也一起離開。
/// </summary>
public static class Mates
{
    /// <summary>一個座位最多帶幾個人進來。</summary>
    public const int Most = 3;
    private const string Prefix = "with:";
    /// <summary>兩邊各自先畫出來的爆竹都從 -1 往下編號，錯開才不會撞在一起。</summary>
    private const int BombShift = 1 << 20;

    /// <summary>2P 進房時放在票證的位置。</summary>
    public static string Ticket(ulong token) => $"{Prefix}{token:x16}";

    /// <summary>帶他進來的人的座位憑證；不是這種票證就是 0。</summary>
    public static ulong Leader(string ticket) =>
        ticket.StartsWith(Prefix, StringComparison.Ordinal) && ulong.TryParse(ticket.AsSpan(Prefix.Length), System.Globalization.NumberStyles.AllowHexSpecifier, null, out ulong token) ? token : 0;

    /// <summary>把旁邊的人看到的併進 1P 的畫面：他自己的位置與剛放的爆竹用他那邊預測的，兩個人誰看得到都算。</summary>
    /// <param name="mate">他的玩家編號。</param>
    /// <param name="nth">第幾個旁邊的人，2P 是 1；先畫出來的爆竹編號照這個錯開。</param>
    public static void Join(MatchSnapshot mine, MatchSnapshot his, int mate, int nth = 1)
    {
        PlayerView own = his.Players[mate];
        for (int i = 0; i < mine.Players.Length; i++)
            if (Night.Hides(mine.Players[i].Pos) && !Night.Hides(his.Players[i].Pos)) mine.Players[i] = his.Players[i];
        // 分身會讓別人看到對調過的位置，所以一定用他自己那份
        mine.Players[mate] = mine.Players[mate] with { Pos = own.Pos, Vel = own.Vel, Facing = own.Facing, OnGround = own.OnGround, Rolling = own.Rolling };
        mine.Bombs = [.. mine.Bombs.Where(b => b.OwnerId != mate), .. his.Bombs.Where(b => b.OwnerId == mate).Select(b => b.Id < 0 ? b with { Id = b.Id - nth * BombShift } : b)];
        mine.Traps = [.. mine.Traps, .. his.Traps.ExceptBy(mine.Traps.Select(t => t.Id), t => t.Id)];
        mine.PendingNatural ??= his.PendingNatural;
        DecoyView[] decoys = [.. mine.Decoys.Where(d => d.OwnerId != mate), .. his.Decoys.Where(d => d.OwnerId == mate)];
        for (int i = 0; i < decoys.Length; i++)
            if (Night.Hides(decoys[i].Pos) && Array.FindIndex(his.Decoys, d => d.Id == decoys[i].Id) is >= 0 and var at) decoys[i] = his.Decoys[at];
        mine.Decoys = decoys;
    }

    /// <summary>坐在一起卻不同隊時，誰的分身都不標明，旁邊的人才不會一眼看出來。</summary>
    public static void Blur(MatchSnapshot shown, IReadOnlyList<int> us)
    {
        int team = shown.Players[us[0]].Team;
        if (team != Teams.None && us.All(id => shown.Players[id].Team == team)) return;
        shown.Decoys = [.. shown.Decoys.Select(d => us.Contains(d.OwnerId) ? d with { TicksLeft = 0 } : d)];
    }
}
