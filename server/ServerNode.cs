using Godot;
using Luckfall.Shared;

namespace Luckfall.Server;

/// <summary>
/// 把 MatchHost 接到 ENet。可作為 headless 專用伺服器，也可掛在客戶端裡當區網房主；兩者規則完全相同。
/// </summary>
public partial class ServerNode : Node
{
    public const int DefaultPort = 7777;
    private const int MaxConnections = 16;
    private readonly ENetMultiplayerPeer _peer = new();
    private MatchHost _host = null!;
    private double _accumulator, _statusTimer;
    private long _slowTicks;

    public event Action? MatchFinished;
    private bool _finishedNotified;

    public Error Start(int port, HostConfig config)
    {
        Error error = _peer.CreateServer(port, MaxConnections);
        if (error != Error.Ok) return error;
        _host = new(config, (ulong)Random.Shared.NextInt64())
        {
            Send = Send,
            Kick = c => _peer.DisconnectPeer(c),
            Log = text => GD.Print($"[server] {text}"),
        };
        _peer.PeerConnected += id => _host.Connected((int)id);
        _peer.PeerDisconnected += id => _host.Disconnected((int)id);
        GD.Print($"[server] 監聽 UDP {port}，地圖 {(config.MapIndex is { } m ? Maps.All[m].Name : "輪替")}，補滿 {config.FillTo} 人");
        return Error.Ok;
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
        if (_host == null) return;
        _peer.Poll();
        while (_peer.GetAvailablePacketCount() > 0)
        {
            int from = _peer.GetPacketPeer();
            _host.Receive(from, _peer.GetPacket());
        }
        // 卡頓後最多補跑半秒，避免越追越慢
        _accumulator = Math.Min(_accumulator + delta, .5);
        while (_accumulator >= MatchConfig.Dt)
        {
            _accumulator -= MatchConfig.Dt;
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            _host.Tick();
            if (System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalSeconds > MatchConfig.Dt) _slowTicks++;
        }
        bool finished = _host.Sim?.Phase == MatchPhase.Finished;
        if (finished && !_finishedNotified) MatchFinished?.Invoke();
        _finishedNotified = finished;

        _statusTimer += delta;
        if (_statusTimer < 60) return;
        _statusTimer = 0;
        if (_host.HumanCount > 0) GD.Print($"[server] {_host.HumanCount} 人在線，逾時 tick {_slowTicks}，壞封包 {_host.BadPackets}");
    }

    public override void _ExitTree() => _peer.Close();
}
