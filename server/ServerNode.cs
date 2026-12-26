using Godot;
using Luckfall.Shared;

namespace Luckfall.Server;

/// <summary>
/// 把 MatchHost 接到 ENet。可作為 headless 專用伺服器，也可掛在客戶端裡當區網房主；兩者規則完全相同。
/// </summary>
public partial class ServerNode : Node
{
    public const int DefaultPort = 7777;
    /// <summary>憑證上的名稱；客戶端比對的是憑證本身，名稱固定即可。</summary>
    public const string TlsName = "luckfall";
    /// <summary>
    /// 房間座位以外多留的連線位置。沒完成的連線會在 ENet 裡占住位置約半分鐘，而且引擎不讓我們看到，
    /// 位置太少時單一位址幾個封包就能擋住所有人。
    /// </summary>
    private const int SpareSlots = 1024;
    /// <summary>
    /// 每幀收幾次封包。加密時引擎每次只接受一個新連線、最多排隊 16 個，一幀只收一次的話，
    /// 每秒一百個亂來的來源就能讓正常玩家連不進來。沒有封包時幾乎不花時間。
    /// </summary>
    private const int PollsPerFrame = 16;
    private readonly ENetMultiplayerPeer _peer = new();
    private RoomDirectory _rooms = null!;
    private ConnectionGuard _guard = null!;
    private double _accumulator, _statusTimer;
    private long _slowTicks;
    private BackendLink? _backend;
    private int _port, _maxRooms;

    public event Action? MatchFinished;
    /// <summary><see cref="Drain"/> 之後可以安全關閉。</summary>
    public event Action? Drained;
    private bool _finishedNotified;

    /// <summary>第一間房的狀況，供區網公告使用。</summary>
    public (int Humans, bool Playing, bool CanJoin) Status =>
        _rooms.Rooms.Select(r => (r.Host.HumanCount, r.Host.Sim != null, r.Host.CanJoin)).FirstOrDefault((0, false, true));

    /// <param name="maxRooms">同時最多幾個房間；區網房主只需要一間。</param>
    /// <param name="backend">有設定時只收後端配對來的玩家、加密連線，並回報結果。</param>
    public Error Start(int port, HostConfig config, int maxRooms = 1, GuardConfig? guard = null, BackendLink? backend = null)
    {
        (_backend, _port, _maxRooms) = (backend, port, maxRooms);
        _guard = new(guard ?? new());
        // 多留位置，讓超額的人收得到「已滿」而不是連不上
        Error error = _peer.CreateServer(port, Math.Min(maxRooms * MatchSim.MaxPlayers + SpareSlots, 4095));
        if (error == Error.Ok && backend != null) error = _peer.Host.DtlsServerSetup(backend.Tls());
        if (error != Error.Ok) return error;
        _rooms = new(config, maxRooms, (ulong)Random.Shared.NextInt64())
        {
            Send = Send,
            Kick = c => _peer.DisconnectPeer(c),
            Log = text => GD.Print($"[server] {text}"),
            Redeem = backend == null ? null : backend.Tickets.Redeem,
            MatchEnded = backend == null ? null : backend.Report,
        };
        // 專用伺服器有很多房間，不能在對局中才算
        if (maxRooms > 1) _rooms.Prepare();
        _peer.PeerConnected += id =>
        {
            ENetPacketPeer? peer = _peer.GetPeer((int)id);
            // ENet 看到延遲起伏就會自己丟掉不可靠封包；流量很小，不需要這種壅塞控制。設定會一併套用到對方
            peer?.ThrottleConfigure(5000, 32, 0);
            string address = peer?.GetRemoteAddress() ?? "";
            if (_guard.Accept((int)id, address)) _rooms.Connected((int)id, address);
            else _peer.DisconnectPeer((int)id);
        };
        _peer.PeerDisconnected += id => { _guard.Closed((int)id); _rooms.Disconnected((int)id); };
        GD.Print($"[server] 監聽 UDP {port}，地圖 {(config.MapIndex is { } m ? Maps.All[m].Name : "輪替")}，最多 {maxRooms} 間房{(backend == null ? "" : "，只收後端配對的玩家")}");
        return Error.Ok;
    }

    /// <summary>不再收新的房間，等進行中的對局打完、結果送出後發出 <see cref="Drained"/>。</summary>
    public void Drain()
    {
        if (_rooms.Closing) return;
        _rooms.Closing = true;
        _backend?.Hurry();
        GD.Print($"[server] 準備關閉，等 {_rooms.Rooms.Count(r => r.Host.Sim != null)} 間房打完");
    }

    private void Send(int connection, byte[] packet, bool reliable)
    {
        _peer.SetTargetPeer(connection);
        // 快照各自完整，晚到的由客戶端排序，不需要傳輸層丟棄
        _peer.TransferMode = reliable ? MultiplayerPeer.TransferModeEnum.Reliable : MultiplayerPeer.TransferModeEnum.Unreliable;
        _peer.PutPacket(packet);
    }

    public override void _Process(double delta)
    {
        if (_rooms == null) return;
        for (int i = 0; i < PollsPerFrame; i++) _peer.Poll();
        while (_peer.GetAvailablePacketCount() > 0)
        {
            int from = _peer.GetPacketPeer();
            byte[] packet = _peer.GetPacket();
            if (_guard.Allow(from, packet.Length, out bool kick)) _rooms.Receive(from, packet);
            else if (kick) { GD.Print($"[server] 中斷濫發封包的連線 {from}"); _peer.DisconnectPeer(from); }
        }
        // 卡頓後最多補跑半秒，避免越追越慢
        _accumulator = Math.Min(_accumulator + delta, .5);
        while (_accumulator >= MatchConfig.Dt)
        {
            _accumulator -= MatchConfig.Dt;
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            _guard.Tick();
            _rooms.Tick();
            if (System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalSeconds > MatchConfig.Dt) _slowTicks++;
        }
        bool finished = _rooms.Rooms.Any(r => r.Host.Sim?.Phase == MatchPhase.Finished);
        if (finished && !_finishedNotified) MatchFinished?.Invoke();
        _finishedNotified = finished;

        _backend?.Update(delta, _port, _rooms.BusyRooms, _rooms.Closing ? 0 : _maxRooms, _rooms.OpenHumans, _rooms.Users);
        foreach (Guid user in _backend?.Banned ?? []) _rooms.Remove(user);
        if (_rooms is { Closing: true, RoomCount: 0 } && _backend is null or { Idle: true }) { Drained?.Invoke(); Drained = null; }
        _statusTimer += delta;
        if (_statusTimer < 60) return;
        _statusTimer = 0;
        if (_rooms.HumanCount > 0) GD.Print($"[server] {_rooms.RoomCount} 間房、{_rooms.HumanCount} 人在線，逾時 tick {_slowTicks}，壞封包 {_rooms.BadPackets}，限流丟棄 {_guard.Dropped}，拒絕連線 {_guard.Refused}");
    }

    public override void _ExitTree()
    {
        // 說一聲再關，大家才不會以為是斷線而一直重連；掉了這一則也只是多等一下。
        // 緊接著關的話，對方會同時收到斷線，還沒讀到就清掉了，所以隔幾幀
        if (_rooms is { HumanCount: > 0 } && _peer.GetConnectionStatus() == MultiplayerPeer.ConnectionStatus.Connected)
        {
            Send((int)MultiplayerPeer.TargetPeerBroadcast, Wire.Reject(RejectReason.Closed), true);
            _peer.Host.Flush();
            Thread.Sleep(100);
        }
        _peer.Close();
        _backend?.Dispose();
    }
}
