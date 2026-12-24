using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Luckfall.Shared;

/// <summary>後端認可的入場資格。Room 空白為公開房。</summary>
/// <param name="Matched">房號是配對時產生的，房裡的人互不認識；票證裡以房號前的 ~ 表示。</param>
public sealed record EntryPass(Guid UserId, string Name, string Room, bool Matched = false);

/// <summary>
/// 離線驗證後端簽發的票證，格式見 docs/07_backend.md。每張只能用一次，
/// 進場之後的重連靠 <see cref="MatchHost"/> 發的憑證。
/// </summary>
public sealed class TicketVerifier(string secret, TimeProvider? clock = null)
{
    public const int MaxLength = 180;
    private readonly byte[] _key = Encoding.UTF8.GetBytes(secret);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Dictionary<string, long> _used = [];

    /// <returns>無效、過期或用過的票證回傳 null。</returns>
    public EntryPass? Redeem(string ticket)
    {
        if (ticket.Length is 0 or > MaxLength) return null;
        string[] p = ticket.Split('.');
        if (p.Length != 6) return null;
        byte[] expected = HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(ticket[..ticket.LastIndexOf('.')]));
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(p[5]), Encoding.UTF8.GetBytes(Encode(expected)))) return null;

        // 簽章正確，內容就是後端寫的
        long now = _clock.GetUtcNow().ToUnixTimeSeconds();
        if (!long.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out long expires) || expires < now) return null;
        if (!Guid.TryParseExact(p[0], "N", out Guid user) || Decode(p[3]) is not { } name) return null;
        foreach (string old in _used.Where(u => u.Value < now).Select(u => u.Key).ToArray()) _used.Remove(old);
        return _used.TryAdd(p[5], expires) ? new(user, Wire.CleanName(name), Wire.CleanRoom(p[2]), p[2].StartsWith('~')) : null;
    }

    /// <summary>簽發票證，供測試與工具使用；正式的票證由後端簽發。</summary>
    public static string Issue(string secret, EntryPass pass, long expires, string nonce)
    {
        string body = string.Create(CultureInfo.InvariantCulture, $"{pass.UserId:N}.{expires}.{(pass.Matched ? "~" : "")}{pass.Room}.{Encode(Encoding.UTF8.GetBytes(pass.Name))}.{nonce}");
        return $"{body}.{Encode(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(body)))}";
    }

    private static string Encode(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string? Decode(string text)
    {
        try { return Encoding.UTF8.GetString(Convert.FromBase64String(text.Replace('-', '+').Replace('_', '/').PadRight((text.Length + 3) / 4 * 4, '='))); }
        catch (FormatException) { return null; }
    }
}
