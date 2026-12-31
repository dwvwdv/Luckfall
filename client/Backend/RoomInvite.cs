using System.Text.RegularExpressions;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>傳給朋友的一行邀請，含伺服器與房號，貼上就能進來，不必先換伺服器再輸入房號。</summary>
public static partial class RoomInvite
{
    /// <summary>整行貼上時的長度上限。</summary>
    public const int MaxLength = 200;

    /// <param name="page">這台伺服器有說明頁時的網址，還沒有遊戲的朋友也知道去哪裡下載；沒有就是空白。</param>
    public static string Text(string room, string server, string page = "") =>
        $"來玩奪運！複製這一行再打開遊戲，按「加入」就能進來：{room}@{server}{(page == "" ? "" : $"　還沒有遊戲就先到 {Link(room, page)}")}";

    /// <summary>
    /// 給手機掃的內容：有說明頁就直接打開帶房號的那一頁，沒有就是一行字，複製後打開遊戲一樣會問要不要加入。
    /// </summary>
    public static string Scan(string room, string server, string page = "") => page == "" ? $"來玩奪運：{room}@{server}" : Link(room, page);

    private static string Link(string room, string page) => $"{page.TrimEnd('/')}/#{Uri.EscapeDataString(room)}";

    /// <returns>伺服器是原文，還沒檢查過。不是邀請就回傳 null。</returns>
    public static (string Room, string Server)? Parse(string text) =>
        Pattern().Match(text) is { Success: true } m && Wire.CleanRoom(m.Groups[1].Value) is { Length: > 0 } room ? (room, m.Groups[2].Value) : null;

    /// <summary>剪貼簿裡的東西多半和遊戲無關，信箱也長得像房號，所以要提到遊戲才當成邀請。</summary>
    public static bool IsFromFriend(string text) => text.Length <= MaxLength * 2 && (text.Contains("奪運") || text.Contains("線上配對")) && Parse(text) != null;

    /// <summary>
    /// 說明頁的「打開遊戲」交給安卓版的網址，換成和剪貼簿一樣的一行字。寫法和 backend/site/index.html 相同：
    /// luckfall://join/房號@伺服器，或 luckfall://friend/好友代碼@伺服器。
    /// </summary>
    /// <returns>都不是就回傳 null。</returns>
    public static string? FromLink(string link)
    {
        const string join = "luckfall://join/", friend = "luckfall://friend/";
        if (link.Length > MaxLength * 3) return null;
        if (link.StartsWith(join, StringComparison.OrdinalIgnoreCase))
            return Parse(Uri.UnescapeDataString(link[join.Length..])) is { } i ? $"來玩奪運：{i.Room}@{i.Server}" : null;
        if (!link.StartsWith(friend, StringComparison.OrdinalIgnoreCase) || Parse(Uri.UnescapeDataString(link[friend.Length..])) is not { } f) return null;
        string text = FriendCode.Text(f.Room, f.Server);
        return FriendCode.Parse(text) == f ? text : null;
    }

    // 房號前後可能黏著說明文字或標點，網址只收會出現的字元
    [GeneratedRegex(@"([\p{L}\p{N}]{1,6})@((?:https?://)?[A-Za-z0-9.\-\[\]:]*[A-Za-z0-9\]])")]
    private static partial Regex Pattern();
}

/// <summary>傳給朋友的好友代碼。代碼只在同一台伺服器找得到人，所以連伺服器一起寫。</summary>
public static partial class FriendCode
{
    public const int Length = 6;

    /// <param name="page">這台伺服器有說明頁時的網址，打開就知道去哪裡下載；沒有就是空白。</param>
    public static string Text(string code, string server, string page = "") =>
        $"加我當奪運好友！複製這一行再打開遊戲，按「加好友」就行。代碼 {code}，伺服器 {server}{(page == "" ? "" : $"　還沒有遊戲就先到 {page.TrimEnd('/')}/#friend-{code}")}";

    /// <returns>伺服器是原文，還沒檢查過。不是 <see cref="Text"/> 寫的就回傳 null，單獨的代碼也是。</returns>
    public static (string Code, string Server)? Parse(string text) =>
        text.Length <= RoomInvite.MaxLength * 2 && Pattern().Match(text) is { Success: true } m ? (m.Groups[1].Value, m.Groups[2].Value) : null;

    [GeneratedRegex(@"奪運.*代碼 ([0-9A-Z]{6})，伺服器 ((?:https?://)?[A-Za-z0-9.\-\[\]:]*[A-Za-z0-9\]])")]
    private static partial Regex Pattern();
}

/// <summary>傳給朋友的自製場地。只有一串代碼的話，收到的人不知道那是什麼，所以前面多寫一句。</summary>
public static partial class ArenaGift
{
    public static string Text(ArenaDraft draft) => $"來玩我畫的奪運場地「{draft.Shown}」！複製這一整段再打開遊戲就能玩：{draft.ToCode()}";

    /// <summary>從一整段話裡找出場地，單獨的代碼也行。找不到或看不懂就是 null。</summary>
    public static ArenaDraft? Parse(string text) =>
        text.Length <= MaxLength && Pattern().Match(text) is { Success: true } m ? ArenaDraft.FromCode(m.Value) : null;

    private const int MaxLength = 9000;

    [GeneratedRegex("LF1-[A-Za-z0-9_-]+", RegexOptions.RightToLeft)]
    private static partial Regex Pattern();
}
