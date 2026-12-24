using Godot;
using Luckfall.Server;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>開房期間每秒對區網公告一次。只有遊戲內開的房間會公告，專用伺服器不會。</summary>
public partial class LanAdvertiser(ServerNode server, int port, string host) : Node
{
    private readonly ulong _id = (ulong)Random.Shared.NextInt64();
    private readonly PacketPeerUdp _udp = new();
    private string[] _targets = [];
    private double _wait;

    public LanAdvertiser() : this(new(), 0, "") { }

    public override void _Ready()
    {
        _udp.SetBroadcastEnabled(true);
        // 有多張網卡時 255.255.255.255 只會走其中一張，所以每個區網網段再各送一次（以常見的 /24 估算）
        _targets = [.. IP.GetLocalAddresses().Where(IsPrivate).Select(a => a[..a.LastIndexOf('.')] + ".255").Distinct(), "255.255.255.255", "127.0.0.1"];
    }

    public static bool IsPrivate(string address)
    {
        string[] p = address.Split('.');
        return p.Length == 4 && int.TryParse(p[1], out int second) && (p[0] == "10" || p[0] == "192" && second == 168 || p[0] == "172" && second is >= 16 and < 32);
    }

    public override void _Process(double delta)
    {
        if ((_wait -= delta) > 0) return;
        _wait = 1;
        var (humans, playing, canJoin) = server.Status;
        byte[] packet = new LanBeacon(_id, (ushort)port, host, humans, playing, canJoin).Encode();
        foreach (string target in _targets)
            if (_udp.SetDestAddress(target, LanBeacon.DiscoveryPort) == Error.Ok) _udp.PutPacket(packet);
    }

    public override void _ExitTree() => _udp.Close();
}

/// <summary>聽區網公告。埠被占用（同一台電腦開了兩個遊戲）時找不到房間，會一直重試，期間仍可手動輸入位址。</summary>
public partial class LanBrowser : Node
{
    private readonly PacketPeerUdp _udp = new();
    private readonly LanRoomList _list = new();
    private double _time, _retryAt;

    public IEnumerable<(LanBeacon Beacon, string Address)> Rooms => _list.Rooms;
    public bool Listening { get; private set; }

    public override void _Ready() => Listen();

    private void Listen() => Listening = _udp.Bind(LanBeacon.DiscoveryPort, "0.0.0.0") == Error.Ok;

    public override void _Process(double delta)
    {
        _time += delta;
        // 剛從同一頁重開時，舊的那頁要到這一幀結束才放開埠
        if (!Listening && _time >= _retryAt) { _retryAt = _time + 1; Listen(); }
        // 每幀最多讀一些，避免被灌爆時卡住畫面
        for (int i = 0; i < 32 && Listening && _udp.GetAvailablePacketCount() > 0; i++)
        {
            byte[] packet = _udp.GetPacket();
            if (LanBeacon.Decode(packet) is { } beacon) _list.Heard(beacon, _udp.GetPacketIP(), _time);
        }
        _list.Expire(_time);
    }

    public override void _ExitTree() => _udp.Close();
}
