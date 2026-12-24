using Luckfall.Shared;

namespace Luckfall.Server;

/// <summary>專用伺服器與後端的連結：只收有票證的玩家，並回報對局結果。沒有設定時伺服器照舊開放。</summary>
public sealed record BackendLink(TicketVerifier Tickets, ResultReporter Results)
{
    /// <returns>三個環境變數都沒設定時為 null；只設定一部分視為設定錯誤。</returns>
    public static BackendLink? FromEnvironment(Action<string> log)
    {
        string?[] v = [.. new[] { "LUCKFALL_BACKEND_URL", "LUCKFALL_HTTP_KEY", "LUCKFALL_TICKET_SECRET" }.Select(Environment.GetEnvironmentVariable)];
        if (v.All(string.IsNullOrEmpty)) return null;
        if (v.Any(string.IsNullOrEmpty)) throw new InvalidOperationException("LUCKFALL_BACKEND_URL、LUCKFALL_HTTP_KEY、LUCKFALL_TICKET_SECRET 要一起設定");
        return new(new(v[2]!), new(v[0]!, v[1]!) { Log = log });
    }
}
