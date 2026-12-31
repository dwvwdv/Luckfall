namespace Luckfall.Shared;

/// <summary>
/// 一個伺服器程序裡的所有房間。新連線先停在這裡，讀到 Hello 後依憑證、房號或快速配對分配到房間，
/// 之後的封包都轉給那個房間。對傳輸層的介面和 <see cref="MatchHost"/> 相同。
/// </summary>
public sealed class RoomDirectory(HostConfig config, int maxRooms, ulong seed)
{
    private sealed class Room
    {
        public required string Code;
        public required bool Private;
        /// <summary>配對成局的房。開局後才讓別人接手電腦，免得占掉還在路上的人的位子。</summary>
        public required bool Matched;
        public required MatchHost Host;
        /// <summary>開這間房的人的位址；空白表示不知道。</summary>
        public required string Opener;
        public int EmptyTicks;
        public readonly List<Bar> Bars = [];
    }

    /// <summary>被請離的人。Until 之前擋憑證與「同位址同名字」，AddressUntil 之前擋整個位址。</summary>
    private readonly record struct Bar(ulong Token, string Name, string Address, int Until, int AddressUntil);

    /// <summary>被請離的人這麼久不能回到同一間房。</summary>
    public const int BarTicks = 60 * MatchConfig.TickRate;
    /// <summary>
    /// 同一個位址的其他名字只擋這麼久。一個家庭或宿舍共用外網位址，擋滿一分鐘會連累其他朋友；
    /// 完全不擋的話，改個名字就能立刻回來。
    /// </summary>
    public const int AddressBarTicks = 15 * MatchConfig.TickRate;
    /// <summary>全員離線後保留多久。手機切出去接電話、回訊息常超過一分鐘，自己和電腦打時房裡就沒有別人了。</summary>
    public const int KeepEmptyTicks = 180 * MatchConfig.TickRate;
    /// <summary>伺服器等著關閉時只留這麼久，不讓沒人的房間拖住更新。</summary>
    public const int KeepClosingTicks = 60 * MatchConfig.TickRate;
    /// <summary>房間開滿時，離線超過這麼久的空房可以先讓給新的人。比客戶端自動重連的間隔長。</summary>
    public const int ReclaimTicks = 10 * MatchConfig.TickRate;
    private const int RefuseTicks = 15;
    /// <summary>同一位址最多同時占著幾間自己開的房。否則一個人用不同房號就能開滿整台伺服器。</summary>
    private readonly int _perAddress = Math.Max(2, maxRooms / 3);

    private readonly DetRandom _rng = new(seed);
    private readonly List<Room> _rooms = [];
    private readonly Dictionary<int, Room> _roomOf = [];
    private readonly Dictionary<int, int> _pending = [];
    // 尋路圖只和地圖有關，所有房間共用一份
    private readonly Dictionary<int, NavGraph> _navs = [];
    private readonly Dictionary<int, string> _addresses = [];
    private int _closedBadPackets, _badHellos, _now;

    public required Action<int, byte[], bool> Send { private get; init; }
    public required Action<int> Kick { private get; init; }
    public Action<string>? Log { private get; init; }
    /// <summary>有設定時，新玩家必須帶有效票證，名字與房號以票證為準。</summary>
    public Func<string, EntryPass?>? Redeem { private get; init; }
    public Action<MatchReport>? MatchEnded { private get; init; }

    /// <summary>準備關閉：不開新房，已經開打的打完並看完結算才關房，並先告訴裡面的人。</summary>
    public bool Closing
    {
        get;
        set
        {
            if (value && !field) _rooms.ForEach(r => r.Host.LastCall());
            field = value;
        }
    }
    public int RoomCount => _rooms.Count;
    /// <summary>不能讓給新房間的房數；已經沒人的房開滿時會讓出來，後端分配玩家時不該算進去。</summary>
    public int BusyRooms => _rooms.Count(r => r.EmptyTicks < ReclaimTicks);
    public int HumanCount => _rooms.Sum(r => r.Host.HumanCount);
    /// <summary>在線的後端帳號，以及好友能不能去他那間。</summary>
    public IEnumerable<OnlinePlayer> Users => _rooms.SelectMany(r => r.Host.Users.Select(id => new OnlinePlayer(id, r.Host.CanJoin && !Closing ? r.Code : "", r.Host.Sim == null, r.Private && r.Host.OpenToStrangers && !Closing, r.Host.EndsAt)));
    /// <summary>帳號被停用的人不能留在房裡，見 <see cref="MatchHost.Remove"/>。</summary>
    public void Remove(Guid user) => _rooms.ForEach(r => r.Host.Remove(user));
    /// <summary>沒填房號的人現在進來會遇到幾個真人；0 表示只有電腦。</summary>
    public int OpenHumans => Closing ? 0 : QuickMatch(_ => true)?.Host.HumanCount ?? 0;
    public int BadPackets => _badHellos + _closedBadPackets + _rooms.Sum(r => r.Host.BadPackets);
    public IEnumerable<(string Code, MatchHost Host)> Rooms => _rooms.Select(r => (r.Code, r.Host));

    /// <summary>先算好所有地圖的尋路圖；否則每張地圖第一次開局時，所有房間都要一起等。</summary>
    public void Prepare()
    {
        for (int i = 0; i < Maps.All.Count; i++) _navs.TryAdd(i, new(Maps.All[i]));
    }

    /// <param name="address">對方的位址，用來擋剛被請離的人；空白表示不知道。</param>
    public void Connected(int connection, string address = "")
    {
        _pending[connection] = config.HelloTimeoutTicks;
        if (address != "") _addresses[connection] = ConnectionGuard.Network(address);
    }

    public void Disconnected(int connection)
    {
        _pending.Remove(connection);
        _addresses.Remove(connection);
        if (_roomOf.Remove(connection, out Room? room)) room.Host.Disconnected(connection);
    }

    public void Receive(int connection, byte[] packet)
    {
        if (_roomOf.TryGetValue(connection, out Room? room))
        {
            // 分房時已經處理過 Hello；再送一次會繞過票證
            if (packet.Length == 0 || packet[0] != (byte)MessageKind.Hello) room.Host.Receive(connection, packet);
            return;
        }
        if (!_pending.ContainsKey(connection)) return;
        try
        {
            var (kind, r) = Wire.Open(packet);
            using (r)
                if (kind == MessageKind.Hello) Assign(connection, Wire.ReadHello(r));
        }
        catch (Exception e) when (e is EndOfStreamException or InvalidDataException or IOException) { _badHellos++; }
    }

    private void Assign(int connection, HelloInfo hello)
    {
        if (hello.Version != Wire.Version) { Refuse(connection, RejectReason.WrongVersion); return; }
        Room? own = hello.Token == 0 ? null : _rooms.Find(r => r.Host.HasSeat(hello.Token));
        EntryPass? pass = null;
        // 和房裡的人坐在同一台電腦前，跟著他進同一間，見 Mates
        ulong leader = own == null ? Mates.Leader(hello.Ticket) : 0;
        if (leader != 0)
        {
            if (_rooms.Find(r => r.Host.HasSeat(leader)) is not { } his) { Refuse(connection, RejectReason.BadToken); return; }
            hello = hello with { Room = his.Code };
        }
        // 憑證找得到座位就是重連，不需要再驗票
        else if (own == null && Redeem != null)
        {
            pass = Redeem(hello.Ticket);
            if (pass == null) { Refuse(connection, RejectReason.BadToken); return; }
            hello = hello with { Name = pass.Name, Room = pass.Room };
        }
        // 區網房主只有一間房，朋友填了別的房號也直接進來
        if (maxRooms == 1 && leader == 0) hello = hello with { Room = "" };
        Room? room = own
            ?? (hello.Room != "" ? _rooms.Find(r => r.Code == hello.Room) : QuickMatch(r => !IsBarred(r, connection, hello)))
            ?? Open(hello.Room, pass?.Matched == true, _addresses.GetValueOrDefault(connection, ""));
        if (room == null) { Refuse(connection, Closing ? RejectReason.Closed : RejectReason.Full); return; }
        if (own == null && IsBarred(room, connection, hello)) { Refuse(connection, RejectReason.Barred); return; }
        _pending.Remove(connection);
        _roomOf[connection] = room;
        room.Host.Connected(connection);
        room.Host.Join(connection, hello, pass?.UserId, leader);
    }

    private bool IsBarred(Room room, int connection, HelloInfo hello)
    {
        string address = _addresses.GetValueOrDefault(connection, "");
        return room.Bars.Exists(b => _now < b.Until && (hello.Token == b.Token
            || address != "" && address == b.Address && (hello.Name == b.Name || _now < b.AddressUntil)));
    }

    /// <summary>先找還沒開局的公開房，再找能接手電腦的，都沒有就回 null 另開一間。好友房要房主開放才算，配對成局的房開局後才算。</summary>
    /// <param name="allowed">開放的好友房收不收這個人；被那裡的房主請離過的人改去別間，不必吃閉門羹。</param>
    private Room? QuickMatch(Func<Room, bool> allowed) =>
        _rooms.Where(r => r.Private ? r.Host.OpenToStrangers && allowed(r) : (!r.Matched || r.Host.Sim != null) && r.Host.CanPlayNow).OrderBy(r => r.Host.Sim != null).ThenByDescending(r => r.Host.HumanCount).FirstOrDefault();

    private Room? Open(string code, bool matched, string opener)
    {
        if (Closing) return null;
        // 已經沒人的房不算，斷線的人重新開房才不會被自己擋住；開滿時它們也會先讓出來
        if (opener != "" && _rooms.Count(r => r.Opener == opener && r.EmptyTicks < ReclaimTicks) >= _perAddress) return null;
        if (_rooms.Count >= maxRooms)
        {
            if (_rooms.Where(r => r.EmptyTicks >= ReclaimTicks).MaxBy(r => r.EmptyTicks) is not { } abandoned) return null;
            Close(abandoned);
        }
        bool isPrivate = code != "";
        while (code == "" || _rooms.Exists(r => r.Code == code)) code = _rng.Range(1000, 9999).ToString();
        // 陌生人配對與會記戰績的房間一律打正常長度；區網房主的單間房都是自己人
        bool friends = isPrivate && !matched || maxRooms == 1;
        Room room = null!;
        room = new()
        {
            Code = code, Private = isPrivate && !matched, Matched = matched, Opener = opener,
            Host = new(config with { RoomCode = code, ShuffleMaps = true, LengthLocked = !friends, CanOpen = friends && maxRooms > 1, Start = friends ? LobbyStart.HostReady : matched ? LobbyStart.AnyReady : LobbyStart.Always }, _rng.NextULong(), _navs)
            {
                Send = Send,
                Kick = c => { _roomOf.Remove(c); Kick(c); },
                Log = text => Log?.Invoke($"[{code}] {text}"),
                MatchEnded = MatchEnded,
                Evicted = (c, token, name) => room.Bars.Add(new(token, name, _addresses.GetValueOrDefault(c, ""), _now + BarTicks, _now + AddressBarTicks)),
            },
        };
        _rooms.Add(room);
        Log?.Invoke($"[{code}] 開房（共 {_rooms.Count} 間）");
        return room;
    }

    private void Close(Room room)
    {
        _closedBadPackets += room.Host.BadPackets;
        _rooms.Remove(room);
        // 剛被拒絕、還沒踢掉的連線不能跟著房間一起被遺忘
        foreach (int c in _roomOf.Where(p => p.Value == room).Select(p => p.Key).ToArray())
        {
            _roomOf.Remove(c);
            // 直接斷線的話，客戶端會以為是網路問題而一直重連
            if (Closing) Refuse(c, RejectReason.Closed); else Kick(c);
        }
        Log?.Invoke($"[{room.Code}] 關房（剩 {_rooms.Count} 間）");
    }

    private void Refuse(int connection, RejectReason reason)
    {
        Send(connection, Wire.Reject(reason), true);
        // 只能縮短，否則一直重送 Hello 就能永遠占著連線
        _pending[connection] = Math.Min(_pending.GetValueOrDefault(connection, RefuseTicks), RefuseTicks);
    }

    public void Tick()
    {
        _now++;
        foreach (int c in _pending.Keys.ToArray())
            if (--_pending[c] <= 0) { _pending.Remove(c); Kick(c); }

        for (int i = _rooms.Count - 1; i >= 0; i--)
        {
            Room room = _rooms[i];
            room.Host.Tick();
            room.Bars.RemoveAll(b => _now >= b.Until);
            room.EmptyTicks = room.Host.HumanCount > 0 ? 0 : room.EmptyTicks + 1;
            // 大廳裡離線的人，座位由 MatchHost 決定留多久；都沒有了就不必等
            bool keep = room.Host.Sim != null ? room.EmptyTicks < (Closing ? KeepClosingTicks : KeepEmptyTicks) : !Closing && (room.Host.Expecting || room.EmptyTicks < RefuseTicks * 2);
            if (keep) continue;
            Close(room);
        }
    }
}
