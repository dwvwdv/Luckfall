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

/// <summary>
/// 區網房主離開後，留下來的人要接著玩：有人接手開房，其他人聽到他的公告就跟過去。
/// 靠公告上的房主名字認人，不必把別人的位址告訴大家。
/// </summary>
/// <param name="Room">最後看到的大廳；接手的人照這份設定開房。</param>
/// <param name="Closed">確定房主把房間關了，他再開的話也跟過去；只是我自己斷線時不跟，那間房由重連處理。</param>
public sealed record Succession(LobbyInfo Room, bool Closed)
{
    /// <summary>除了我和離開的房主還有別人，才值得接手。</summary>
    public static Succession? Of(LobbyInfo? room, bool closed) => room is { IsHost: false, Seats.Length: > 2 } ? new(room, closed) : null;

    /// <summary>
    /// 輪到我接手前要排在幾個人後面：依原本房裡的座位，房主以外最前面的先。
    /// 兩個人同時按接手會各開一間、把大家拆散，所以後面的人要多等一下。
    /// </summary>
    public int Turn => Enumerable.Range(0, Room.Seats.Length).Where(i => i != Room.HostSeat).ToList().IndexOf(Room.LocalSeat);

    /// <summary>排在最前面、應該先接手的人。</summary>
    public string First => Room.Seats[Enumerable.Range(0, Room.Seats.Length).First(i => i != Room.HostSeat)].Name;

    /// <summary>接手的人開好的房間；還沒有就是 null。</summary>
    public (LanBeacon Beacon, string Address)? Find(IEnumerable<(LanBeacon Beacon, string Address)> rooms)
    {
        foreach (var r in rooms)
        {
            if (!r.Beacon.CanJoin) continue;
            // 只是我斷線時，房主的公告可能和另一個人的名字對得上（房主「阿明」、另一人「阿明2」），那也是原本那間房，不跟
            if (!Closed && Same(r.Beacon.Host, Room.Seats[Room.HostSeat].Name)) continue;
            if (Room.Seats.Where((_, i) => i != Room.LocalSeat && (Closed || i != Room.HostSeat)).Any(s => Same(r.Beacon.Host, s.Name))) return r;
        }
        return null;
    }

    /// <summary>房裡重名的人會加上編號，公告上則是他本來的名字。名字本來就以數字結尾時，編號前面多一個「-」（見 MatchHost.UniqueName）。</summary>
    private static bool Same(string given, string seated)
    {
        if (!seated.StartsWith(given, StringComparison.Ordinal)) return false;
        ReadOnlySpan<char> number = seated.AsSpan(given.Length);
        // 以數字結尾的名字，編號一定接在「-」後面；「錦鯉1」不會是坐在房裡的「錦鯉17」
        if (given.Length > 0 && char.IsAsciiDigit(given[^1]))
            return number.IsEmpty || number.Length > 1 && number[0] == '-' && number[1..].IndexOfAnyExceptInRange('0', '9') < 0;
        return number.IndexOfAnyExceptInRange('0', '9') < 0;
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

    /// <summary>附近同時有比較新與比較舊的版本時，留著最新的那個，提示才不會每秒在「請更新」與「請對方更新」之間跳。</summary>
    public void HeardForeign(byte version, double now)
    {
        if (_foreign is { } kept && kept.Version > version && now - kept.Seen <= ExpireSeconds) return;
        _foreign = (version, now);
    }

    public void Expire(double now)
    {
        _rooms.RemoveAll(r => now - r.Seen > ExpireSeconds);
        if (now - _foreign?.Seen > ExpireSeconds) _foreign = null;
    }
}
