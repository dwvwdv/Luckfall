using System.Net;
using System.Net.Sockets;

namespace Luckfall.Shared;

public sealed record GuardConfig
{
    /// <summary>同一位址同時的連線數。同一個家庭會共用位址，一台電腦又能坐四個人；兩台坐滿時其中一台閃退重開，舊連線還要一會兒才逾時，所以留三台的份。</summary>
    public int MaxPerAddress { get; init; } = 12;
    /// <summary>同一位址在 <see cref="ConnectWindowTicks"/> 內可以嘗試連線的次數。</summary>
    public int ConnectsPerWindow { get; init; } = 20;
    public int ConnectWindowTicks { get; init; } = 30 * MatchConfig.TickRate;
    /// <summary>每 tick 補充的封包額度。正常客戶端每 tick 只送一個輸入。</summary>
    public int PacketsPerTick { get; init; } = 3;
    /// <summary>額度上限，容許網路抖動後一次湧入。</summary>
    public int PacketBurst { get; init; } = 120;
    /// <summary>累計丟棄這麼多封包就斷線。</summary>
    public int KickAfterDropped { get; init; } = 300;
    /// <summary>客戶端最大的合法封包是自己做的場地，其他都在 256 以內。</summary>
    public int MaxPacketBytes { get; init; } = Wire.MaxArenaCode + 8;
}

/// <summary>在封包進入房間邏輯之前，擋下單一位址大量連線與單一連線灌封包。</summary>
public sealed class ConnectionGuard(GuardConfig config)
{
    private sealed class Link { public required string Address; public int Budget, Dropped; }

    private readonly Dictionary<int, Link> _links = [];
    private readonly Dictionary<string, int> _attempts = [];
    private int _window;

    public int Refused { get; private set; }
    public int Dropped { get; private set; }

    /// <returns>false 表示應該立刻斷線。</returns>
    public bool Accept(int connection, string address)
    {
        address = Network(address);
        int tries = _attempts[address] = _attempts.GetValueOrDefault(address) + 1;
        if (tries > config.ConnectsPerWindow || _links.Values.Count(l => l.Address == address) >= config.MaxPerAddress) { Refused++; return false; }
        _links[connection] = new() { Address = address, Budget = config.PacketBurst };
        return true;
    }

    /// <summary>一條 IPv6 線路通常分到整個 /64，可以任意換位址，所以以網段計算；區網內部的網段大家相同，不合併。</summary>
    public static string Network(string address)
    {
        if (!IPAddress.TryParse(address, out IPAddress? ip) || ip.AddressFamily != AddressFamily.InterNetworkV6
            || ip.IsIPv4MappedToIPv6 || ip.IsIPv6LinkLocal || ip.IsIPv6UniqueLocal || IPAddress.IsLoopback(ip)) return address;
        return Convert.ToHexString(ip.GetAddressBytes(), 0, 8);
    }

    public void Closed(int connection) => _links.Remove(connection);

    /// <param name="kick">true 表示這個連線持續濫發，應該斷線。</param>
    /// <returns>這個封包能不能交給遊戲處理。</returns>
    public bool Allow(int connection, int bytes, out bool kick)
    {
        kick = false;
        if (!_links.TryGetValue(connection, out Link? link)) return false;
        // 大封包照大小多扣，灌滿額度的流量才不會變大
        int cost = 1 + bytes / 256;
        if (link.Budget >= cost && bytes <= config.MaxPacketBytes) { link.Budget -= cost; return true; }
        Dropped++;
        kick = ++link.Dropped == config.KickAfterDropped;
        return false;
    }

    public void Tick()
    {
        foreach (Link l in _links.Values) l.Budget = Math.Min(l.Budget + config.PacketsPerTick, config.PacketBurst);
        if (++_window < config.ConnectWindowTicks) return;
        _window = 0;
        _attempts.Clear();
    }
}
