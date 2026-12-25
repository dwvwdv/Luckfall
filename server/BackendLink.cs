using Godot;
using Luckfall.Shared;

namespace Luckfall.Server;

/// <summary>
/// 專用伺服器與後端的連結：登記自己、只收有票證的玩家、加密連線，並回報對局結果。
/// 沒有設定時伺服器照舊開放。
/// </summary>
public sealed class BackendLink(string url, string httpKey, string ticketSecret, string publicHost, int? publicPort) : IDisposable
{
    /// <summary>後端超過 40 秒沒收到就不再分配玩家過來。</summary>
    private const double HeartbeatSeconds = 15;
    /// <summary>有人進出、開局或回到大廳時提早登記，好友名單才不會慢半拍；最快這麼久一次。</summary>
    private const double ChangeSeconds = 2;
    private readonly Guid _id = Guid.NewGuid();
    private readonly BackendApi _api = new(url, httpKey) { Log = Print };
    private readonly (CryptoKey Key, X509Certificate Cert) _identity = NewIdentity();
    private double _wait, _sinceCheck;
    private ServerInfo? _last;
    private Task<HeartbeatResult> _sending = Task.FromResult(new HeartbeatResult(null, []));
    private bool? _registered;
    private readonly List<Task> _reports = [];

    public TicketVerifier Tickets { get; } = new(ticketSecret);

    /// <returns>三個必要的環境變數都沒設定時為 null；只設定一部分視為設定錯誤。</returns>
    public static BackendLink? FromEnvironment()
    {
        static string Get(string key) => System.Environment.GetEnvironmentVariable(key) ?? "";
        string[] v = [Get("LUCKFALL_BACKEND_URL"), Get("LUCKFALL_HTTP_KEY"), Get("LUCKFALL_TICKET_SECRET")];
        if (v.All(string.IsNullOrEmpty)) return null;
        if (v.Any(string.IsNullOrEmpty)) throw new InvalidOperationException("LUCKFALL_BACKEND_URL、LUCKFALL_HTTP_KEY、LUCKFALL_TICKET_SECRET 要一起設定");
        string host = Get("LUCKFALL_PUBLIC_HOST");
        return new(v[0], v[1], v[2], host == "" ? "127.0.0.1" : host, int.TryParse(Get("LUCKFALL_PUBLIC_PORT"), out int port) ? port : null);
    }

    /// <summary>每次啟動都換新的金鑰，私鑰只留在記憶體。</summary>
    public TlsOptions Tls() => TlsOptions.Server(_identity.Key, _identity.Cert);

    private static (CryptoKey, X509Certificate) NewIdentity()
    {
        var crypto = new Crypto();
        CryptoKey key = crypto.GenerateRsa(2048);
        return (key, crypto.GenerateSelfSignedCertificate(key, $"CN={ServerNode.TlsName}", "20200101000000", "20500101000000"));
    }

    /// <summary>每幀呼叫，時間到才送出心跳。</summary>
    public void Update(double delta, int port, int rooms, int maxRooms, int open, IEnumerable<OnlinePlayer> players)
    {
        if (_sending.IsCompleted && _last != null && (_sending.Result.Problem == null) != _registered)
        {
            _registered = _sending.Result.Problem == null;
            Print(_registered == true ? "已向後端登記" : $"無法向後端登記（{_sending.Result.Problem}），會繼續嘗試");
        }
        _wait -= delta;
        if ((_sinceCheck += delta) >= ChangeSeconds)
        {
            _sinceCheck = 0;
            if (_last != null && !players.SequenceEqual(_last.Players)) _wait = 0;
        }
        if (_wait > 0 || !_sending.IsCompleted) return;
        (_wait, _sinceCheck) = (HeartbeatSeconds, 0);
        _last = new(_id, publicHost, publicPort ?? port, rooms, maxRooms, _identity.Cert.SaveToString(), [.. players]) { Open = open };
        _sending = _api.Heartbeat(_last);
    }

    public void Report(MatchReport report)
    {
        _reports.RemoveAll(t => t.IsCompleted);
        if (Array.Exists(report.Players, p => p.UserId != null)) _reports.Add(_api.Send(report));
    }

    /// <summary>所有結果都送達或放棄了。</summary>
    public bool Idle => _reports.TrueForAll(t => t.IsCompleted);

    /// <summary>後端說已經被停用、但還在這台上的帳號。</summary>
    public Guid[] Banned => _sending.IsCompleted ? _sending.Result.Banned : [];

    /// <summary>不等下一次心跳，馬上再登記一次。</summary>
    public void Hurry() => _wait = 0;

    /// <summary>通知後端下線，最多等一秒；沒送到的話後端也會因為沒有心跳而移除。</summary>
    public void Dispose()
    {
        if (_last != null) Task.Run(() => _api.Heartbeat(_last with { MaxRooms = 0, Players = [], Open = 0 })).Wait(1000);
        _api.Dispose();
    }

    private static void Print(string text) => GD.Print($"[server] {text}");
}
