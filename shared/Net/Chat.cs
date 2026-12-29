using System.Globalization;
using System.Text;

namespace Luckfall.Shared;

/// <param name="Seat">說話的人在大廳的座位或對局中的角色編號，決定名字的顏色；伺服器自己的公告是 <see cref="Server"/>。</param>
public readonly record struct ChatLine(string Name, int Seat, string Text)
{
    public const int Server = MatchSim.MaxPlayers;
}

/// <summary>打字聊天。大廳、對局與結算都能用，內容只在同一間房轉送，伺服器不保存也不寫進紀錄。</summary>
public static class Chat
{
    public const int MaxLength = 40;

    /// <summary>去掉控制字元與換行，連續空白併成一個，並限制長度。沒有內容時為空字串。</summary>
    public static string Clean(string? text)
    {
        var clean = new StringBuilder();
        int count = 0, marks = 0;
        bool gap = false;
        foreach (Rune rune in (text ?? "").EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune) || Rune.IsControl(rune)) { gap = clean.Length > 0; continue; }
            UnicodeCategory kind = Rune.GetUnicodeCategory(rune);
            // 看不見的字元，以及能把整行字倒過來的方向控制
            if (kind is UnicodeCategory.Format or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned || Wire.Blank(rune.Value)) continue;
            // 疊太多附加符號會蓋住上下好幾行
            marks = kind is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark ? marks + 1 : 0;
            if (marks > 2) continue;
            if (count + (gap ? 2 : 1) > MaxLength) break;
            if (gap) { clean.Append(' '); count++; gap = false; }
            clean.Append(rune);
            count++;
        }
        return clean.ToString();
    }
}

/// <summary>可以連說幾句，之後每隔一段時間才能再說一句。</summary>
public sealed class ChatLimit(double secondsPerLine)
{
    public const int Burst = 4;
    /// <summary>客戶端比伺服器嚴一點，網路抖動才不會讓送出去的話消失。</summary>
    public const double ClientSeconds = 2, HostSeconds = 1.6;
    private double _lines = Burst;

    public void Advance(double seconds) => _lines = Math.Min(Burst, _lines + seconds / secondsPerLine);

    public bool TryUse()
    {
        if (_lines < 1) return false;
        _lines--;
        return true;
    }
}
