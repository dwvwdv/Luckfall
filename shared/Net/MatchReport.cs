using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Luckfall.Shared;

/// <param name="UserId">電腦與沒有帳號的玩家為 null。</param>
/// <param name="Left">終局時不在線上，由電腦代打。</param>
public sealed record ReportedPlayer(Guid? UserId, string Name, int Profession, int Luck, int Rank, int Hits, int Taken, bool Left);

/// <summary>一場對局的最終結果，欄位名稱與後端的 report_match 對應。</summary>
public sealed record MatchReport(Guid MatchId, int Map, int Seconds, ReportedPlayer[] Players);

/// <summary>在背景把對局結果送到後端。後端以 MatchId 去重，所以失敗可以放心重送。</summary>
public sealed class ResultReporter(string backendUrl, string httpKey, HttpMessageHandler? handler = null) : IDisposable
{
    private const int MaxAttempts = 10;
    private readonly HttpClient _http = new(handler ?? new HttpClientHandler()) { Timeout = TimeSpan.FromSeconds(10) };
    private readonly string _url = $"{backendUrl.TrimEnd('/')}/v2/rpc/report_match?unwrap&http_key={Uri.EscapeDataString(httpKey)}";
    private readonly CancellationTokenSource _stop = new();

    /// <summary>可能從背景執行緒呼叫。</summary>
    public Action<string>? Log { private get; init; }
    public TimeSpan FirstDelay { private get; init; } = TimeSpan.FromSeconds(1);

    /// <returns>後端是否收下。</returns>
    public async Task<bool> Send(MatchReport report)
    {
        TimeSpan delay = FirstDelay;
        for (int attempt = 1; ; attempt++)
        {
            string problem;
            try
            {
                using HttpResponseMessage r = await _http.PostAsJsonAsync(_url, report, JsonSerializerOptions.Web, _stop.Token).ConfigureAwait(false);
                if (r.IsSuccessStatusCode) return true;
                problem = $"HTTP {(int)r.StatusCode}";
                // 內容或密鑰不對，再送也一樣
                if (r.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound) attempt = MaxAttempts;
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested) { return false; }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { problem = e.GetType().Name; }

            if (attempt >= MaxAttempts) { Log?.Invoke($"對局 {report.MatchId} 的結果沒有送達（{problem}）"); return false; }
            try { await Task.Delay(delay, _stop.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return false; }
            delay = TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, TimeSpan.FromMinutes(1).Ticks));
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _http.Dispose();
    }
}
