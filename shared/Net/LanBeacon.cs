using System.Text;

namespace Luckfall.Shared;

/// <summary>區網房主每秒廣播一次的公告。位址取自封包來源，不寫在內容裡。</summary>
/// <param name="Id">每次開房隨機產生；同一間房從多張網卡送來時用來認出是同一間。</param>
public readonly record struct LanBeacon(ulong Id, ushort Port, string Host, int Humans, bool Playing, bool CanJoin)
{
    public const int DiscoveryPort = 7778;
    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("LUCKFALL");

    public byte[] Encode()
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream, Encoding.UTF8);
        w.Write(Magic);
        w.Write(Wire.Version);
        w.Write(Id);
        w.Write(Port);
        w.Write((byte)Humans);
        w.Write((byte)((Playing ? 1 : 0) | (CanJoin ? 2 : 0)));
        w.Write(Host);
        w.Flush();
        return stream.ToArray();
    }

    /// <summary>公告來自哪個連線版本，不是遊戲的公告就是 null。開頭的寫法各版都一樣，內容不同也讀得出來。</summary>
    public static byte? VersionOf(byte[] packet) =>
        packet.Length <= 128 && packet.Length > Magic.Length && packet.AsSpan().StartsWith(Magic) ? packet[Magic.Length] : null;

    /// <summary>任何人都能往這個埠丟資料，不合格式或版本不同的一律當作沒看到。</summary>
    public static LanBeacon? Decode(byte[] packet)
    {
        if (packet.Length > 128 || !packet.AsSpan().StartsWith(Magic)) return null;
        try
        {
            using var r = new BinaryReader(new MemoryStream(packet, Magic.Length, packet.Length - Magic.Length), Encoding.UTF8);
            if (r.ReadByte() != Wire.Version) return null;
            ulong id = r.ReadUInt64();
            ushort port = r.ReadUInt16();
            int humans = r.ReadByte();
            byte flags = r.ReadByte();
            string host = Wire.CleanName(r.ReadString());
            return port == 0 || humans > MatchSim.MaxPlayers ? null : new(id, port, host, humans, (flags & 1) != 0, (flags & 2) != 0);
        }
        catch (Exception e) when (e is IOException or FormatException) { return null; }
    }
}

/// <summary>目前看得到的區網房間。幾秒沒再聽到公告就移除。</summary>
public sealed class LanRoomList
{
    public const int MaxRooms = 4;
    public const double ExpireSeconds = 3.5;
    private readonly List<(LanBeacon Beacon, string Address, double Seen)> _rooms = [];
    private (byte Version, double Seen)? _foreign;

    public IEnumerable<(LanBeacon Beacon, string Address)> Rooms => _rooms.Select(r => (r.Beacon, r.Address));

    public void Heard(LanBeacon beacon, string address, double now)
    {
        int i = _rooms.FindIndex(r => r.Beacon.Id == beacon.Id);
        // 沿用第一次聽到的位址，清單才不會跳來跳去；也避免別人用同一個 Id 把房間換成自己的位址
        if (i >= 0) { if (_rooms[i].Address == address) _rooms[i] = (beacon, address, now); }
        else if (_rooms.Count < MaxRooms) _rooms.Add((beacon, address, now));
    }

    /// <summary>附近有人用別的版本開房，連不進去。是那個連線版本，沒有就是 null。</summary>
    public byte? Foreign => _foreign?.Version;

    public void HeardForeign(byte version, double now) => _foreign = (version, now);

    public void Expire(double now)
    {
        _rooms.RemoveAll(r => now - r.Seen > ExpireSeconds);
        if (now - _foreign?.Seen > ExpireSeconds) _foreign = null;
    }
}
