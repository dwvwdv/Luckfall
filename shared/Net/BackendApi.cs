using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Luckfall.Shared;

/// <param name="UserId">電腦與沒有帳號的玩家為 null。</param>
/// <param name="Left">終局時不在線上，由電腦代打。</param>
/// <param name="Idle">幾乎沒有操作，包含一開場就離線的人；不算一名真人。</param>
public sealed record ReportedPlayer(Guid? UserId, string Name, int Profession, int Luck, int Rank, int Hits, int Taken, bool Left, bool Idle)
{
    /// <summary>分隊時是哪一隊，編號同 <see cref="Teams"/>。</summary>
    public int Team { get; init; }
    /// <summary>坐在同一台電腦前帶他進來的人；自己進來的人與電腦是 null。</summary>
    public Guid? With { get; init; }
}

/// <param name="Name">玩家名字，累計氣運高的在前。</param>
public sealed record SeriesScore(string Name, int Score);
public sealed record SeriesResult(int Games, SeriesScore[] Standings);

/// <summary>一場對局的最終結果，欄位名稱與後端的 report_match 對應。</summary>
/// <param name="Map">內建場地的編號，或 <see cref="OwnArena"/>。</param>
/// <param name="Casual">房主改過對局長度、改成分隊、選了特別玩法或用自己做的場地，不能和其他場比較，所以不列入戰績。</param>
public sealed record MatchReport(Guid MatchId, int Map, int Seconds, bool Casual, ReportedPlayer[] Players)
{
    /// <summary>玩家自己做的場地。</summary>
    public const int OwnArena = 255;
    /// <summary>不能和其他場比較的原因，戰績頁照著寫給玩家看。</summary>
    public string[] Why { get; init; } = [];
    /// <summary>這一局剛好打完系列賽、分出總冠軍時才有。</summary>
    public SeriesResult? Series { get; init; }
}

/// <param name="Room">好友可以直接加入的房號；沒有空位時空白。</param>
/// <param name="Ends">正在打的這一局大約什麼時候結束（Unix 秒），沒有在打就是 0。</param>
public sealed record OnlinePlayer(Guid Id, string Room, bool Waiting = false, bool Open = false, long Ends = 0);

/// <summary>遊戲伺服器的登記資料，欄位名稱與後端的 server_heartbeat 對應。</summary>
/// <param name="MaxRooms">0 表示下線，後端會立刻移除。</param>
/// <param name="Cert">這次啟動產生的憑證，後端轉交給配對到這裡的玩家，用來確認連到的是真的伺服器。</param>
/// <param name="Players">現在連在房裡的帳號，好友才看得到「對局中」。</param>
public sealed record ServerInfo(Guid Id, string Host, int Port, int Rooms, int MaxRooms, string Cert, OnlinePlayer[] Players)
{
    /// <summary>後端只把同版本的玩家分配過來。</summary>
    public byte Version { get; init; } = Wire.Version;
    /// <summary>沒填房號的人現在進來會遇到幾個真人，見 <see cref="RoomDirectory.OpenHumans"/>。</summary>
    public int Open { get; init; }
}

/// <param name="Problem">成功時為 null，否則是原因。</param>
/// <param name="Banned">還在這台上、但帳號已經被停用的人。</param>
public sealed record HeartbeatResult(string? Problem, Guid[] Banned);

/// <summary>遊戲伺服器呼叫後端的入口。</summary>
public sealed class BackendApi(string url, string httpKey, HttpMessageHandler? handler = null) : IDisposable
{
    private const int MaxAttempts = 10;
    private readonly HttpClient _http = new(handler ?? new HttpClientHandler()) { Timeout = TimeSpan.FromSeconds(10) };
    private readonly CancellationTokenSource _stop = new();

    /// <summary>可能從背景執行緒呼叫。</summary>
    public Action<string>? Log { private get; init; }
    public TimeSpan FirstDelay { private get; init; } = TimeSpan.FromSeconds(1);

    /// <param name="read">收下時怎麼讀回覆。</param>
    /// <returns>成功時為 null，否則是原因與再送有沒有用。</returns>
    private async Task<(string Problem, bool Retry)?> Post<T>(string rpc, T payload, Action<string>? read = null)
    {
        try
        {
            using HttpResponseMessage r = await _http.PostAsJsonAsync($"{url.TrimEnd('/')}/v2/rpc/{rpc}?unwrap&http_key={Uri.EscapeDataString(httpKey)}", payload, JsonSerializerOptions.Web, _stop.Token).ConfigureAwait(false);
            if (r.IsSuccessStatusCode)
            {
                read?.Invoke(await r.Content.ReadAsStringAsync(_stop.Token).ConfigureAwait(false));
                return null;
            }
            // 這幾種是內容或密鑰不對，再送也一樣
            return ($"HTTP {(int)r.StatusCode}", r.StatusCode is not (HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound));
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException) { return (e.GetType().Name, !_stop.IsCancellationRequested); }
    }

    /// <summary>在背景重送直到後端收下。後端以 MatchId 去重，重送不會重複計算。</summary>
    public async Task<bool> Send(MatchReport report)
    {
        TimeSpan delay = FirstDelay;
        for (int attempt = 1; ; attempt++)
        {
            if (await Post("report_match", report).ConfigureAwait(false) is not { } failure) return true;
            if (!failure.Retry || attempt >= MaxAttempts) { Log?.Invoke($"對局 {report.MatchId} 的結果沒有送達（{failure.Problem}）"); return false; }
            try { await Task.Delay(delay, _stop.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return false; }
            delay = TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, TimeSpan.FromMinutes(1).Ticks));
        }
    }

    /// <summary>回報伺服器還活著。失敗不重送，下一次心跳會補上。</summary>
    public async Task<HeartbeatResult> Heartbeat(ServerInfo info)
    {
        Guid[] banned = [];
        // 1.0.9 以前的後端不回名單
        string? problem = (await Post("server_heartbeat", info, body => banned = JsonSerializer.Deserialize<HeartbeatResult>(body, JsonSerializerOptions.Web)?.Banned ?? []).ConfigureAwait(false))?.Problem;
        return new(problem, banned);
    }

    public void Dispose()
    {
        _stop.Cancel();
        _http.Dispose();
    }
}
