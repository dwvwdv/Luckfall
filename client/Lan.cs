using System.Net.NetworkInformation;
using System.Net.Sockets;
using Godot;
using Luckfall.Server;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>這台電腦可以告訴朋友的位址。</summary>
public static class LanAddress
{
    /// <summary>
    /// 接著路由器的網卡才列出來。Docker、WSL 與虛擬機的網卡也有區網位址，但沒有閘道，朋友連不進來。
    /// Tailscale 這類共用位址沒有閘道也保留。一個都挑不出來時全部列出，總比沒有好。
    /// </summary>
    public static string[] ForFriends()
    {
        string[] all = [.. IP.GetLocalAddresses().Where(a => NetAddress.IsLan(a) || NetAddress.IsShared(a)).Distinct()];
        try
        {
            HashSet<string> routed = [.. NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up)
                .Select(n => n.GetIPProperties())
                .Where(p => p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(System.Net.IPAddress.Any)))
                .SelectMany(p => p.UnicastAddresses.Select(u => u.Address.ToString()))];
            string[] best = [.. all.Where(a => routed.Contains(a) || NetAddress.IsShared(a))];
            if (best.Any(NetAddress.IsLan)) return best;
        }
        catch (Exception e) when (e is NetworkInformationException or PlatformNotSupportedException) { /* 查不到網卡就照舊全部列出 */ }
        return all;
    }
}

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
        _targets = [.. IP.GetLocalAddresses().Where(NetAddress.IsLan).Select(a => a[..a.LastIndexOf('.')] + ".255").Distinct(), "255.255.255.255", "127.0.0.1"];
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
    /// <inheritdoc cref="LanRoomList.Foreign"/>
    public byte? Foreign => _list.Foreign;
    public bool Listening { get; private set; }

    private GodotObject? _hearing;

    public override void _Ready()
    {
        _hearing = Handheld.HearBroadcasts();
        Listen();
    }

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
            else if (LanBeacon.VersionOf(packet) is { } version && version != Wire.Version) _list.HeardForeign(version, _time);
        }
        _list.Expire(_time);
    }

    public override void _ExitTree()
    {
        Handheld.StopHearing(_hearing);
        _udp.Close();
    }
}
