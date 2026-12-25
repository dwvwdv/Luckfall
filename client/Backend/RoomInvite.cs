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
        $"來玩奪運！複製這一行，貼到「線上配對」的房號欄：{room}@{server}{(page == "" ? "" : $"　還沒有遊戲就先到 {page.TrimEnd('/')}/#{Uri.EscapeDataString(room)}")}";

    /// <returns>伺服器是原文，還沒檢查過。不是邀請就回傳 null。</returns>
    public static (string Room, string Server)? Parse(string text) =>
        Pattern().Match(text) is { Success: true } m && Wire.CleanRoom(m.Groups[1].Value) is { Length: > 0 } room ? (room, m.Groups[2].Value) : null;

    /// <summary>剪貼簿裡的東西多半和遊戲無關，信箱也長得像房號，所以要提到遊戲才當成邀請。</summary>
    public static bool IsFromFriend(string text) => text.Length <= MaxLength * 2 && (text.Contains("奪運") || text.Contains("線上配對")) && Parse(text) != null;

    // 房號前後可能黏著說明文字或標點，網址只收會出現的字元
    [GeneratedRegex(@"([\p{L}\p{N}]{1,6})@((?:https?://)?[A-Za-z0-9.\-\[\]:]*[A-Za-z0-9\]])")]
    private static partial Regex Pattern();
}
