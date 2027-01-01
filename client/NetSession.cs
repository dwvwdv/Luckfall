using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>ENet 連線加上 NetClient。有憑證時以 DTLS 加密，只接受那張憑證的伺服器。對局中斷線會自動用原本的座位重連。</summary>
public partial class NetSession(string host, int port, Settings settings, string? nameOverride, string room, string ticket = "", string cert = "") : Node, IMatchSource
{
    /// <summary>
    /// 斷線後持續重連這麼久。用時間而不是次數算：手機完全沒有訊號時，每次都是馬上失敗，算次數的話幾秒就用完了。
    /// </summary>
    private double KeepTrying => cert != "" ? 30 : HostAway;
    /// <summary>朋友自己開的房間等久一點：房主用手機時，切出去回個訊息，整間房都會停住，回來才會繼續。</summary>
    private const double HostAway = 90;
    private const double RetryDelay = 2, ConnectTimeout = 6;
    /// <summary>加密交握要多來回幾趟，掉包時第三次重送在第 7 秒；伺服器只等 8 秒，再久也沒用。</summary>
    private const double SecureConnectTimeout = 9;
    private ENetMultiplayerPeer _peer = null!;
    private NetClient _client = null!;
    private bool _connected;
    private SilenceWatch _silence = new();
    private double _timer;
    private int _retries;
    /// <summary>這次斷線後試了多久。</summary>
    private double _trying;
    /// <summary>已經記在本機的那些旁邊的人；還沒記過是 null。</summary>
    private ulong[]? _remembered;
    /// <summary>連續幾次還沒連上就被對方拒絕，不是沒有回應。</summary>
    private int _refused;
    /// <summary>伺服器每次啟動都換新憑證，一直馬上被拒絕多半是它重開過或還沒開好；封包被擋則是等到逾時。自己的網路整個斷掉也會這樣，所以話不說死，也不刪座位。</summary>
    private bool Restarted => cert != "" && _refused > 1;

    public NetSession() : this("127.0.0.1", 7777, new(), null, "") { }

    private readonly List<NetSession> _guests = [];
    /// <summary>用同一台電腦一起進房的 2P、3P、4P；每個人有自己的連線與座位，見 <see cref="Mates"/>。</summary>
    public IReadOnlyList<NetSession> Guests => _guests;
    /// <summary>2P 起每個人這一步按的鍵，在 <see cref="Step"/> 之前給。</summary>
    public Buttons[] GuestInputs { get; } = new Buttons[Mates.Most];
    /// <summary>自己就是別人帶進來的。</summary>
    private bool _guest;
    /// <summary>誰為什麼進不來或離開了；沒有問題是空字串。</summary>
    public string GuestTrouble { get; private set; } = "";
    private double _guestCheck, _guestLate;

    /// <summary>再一個人也進這間房，坐在旁邊一起玩。</summary>
    /// <param name="seat">他原本的座位憑證；0 表示新加入。</param>
    public void Bring(Profession profession, ulong seat = 0)
    {
        if (_guests.Count == Mates.Most || _client.Token == 0) return;
        GuestTrouble = "";
        // 名字和 1P 一樣，伺服器會自己加上編號
        var guest = new NetSession(host, port, new() { PlayerName = settings.PlayerName, Profession = profession }, nameOverride, room, Mates.Ticket(_client.Token), cert) { _guest = true, Seat = seat };
        _guests.Add(guest);
        AddChild(guest);
    }

    /// <summary>旁邊的一個人離開，後面的人往前遞補；手把與職業也跟著人走。</summary>
    /// <param name="at">0 是 2P。</param>
    public void Leave(int at, string trouble = "")
    {
        GuestTrouble = trouble == "" ? "" : $"{at + 2}P 沒辦法一起玩：{trouble}";
        _guests[at].QueueFree();
        _guests.RemoveAt(at);
        CouchPilot.Unseat(at + 1);
        for (int i = at; i < _guests.Count; i++) (settings.Guests[i], settings.Guests[i + 1]) = (settings.Guests[i + 1], settings.Guests[i]);
    }

    /// <summary>這一局坐在這台電腦前的人，1P 在最前面。</summary>
    public int[] Us => _client.Watching ? [LocalId] : [LocalId, .. _guests.Where(g => g._client is { State: NetState.Playing, Watching: false }).Select(g => g.LocalId).Where(id => id != LocalId)];

    /// <summary>1P 的這局開始了，旁邊的人的開局訊息還在路上；等一下再把畫面打開，才知道哪幾個是他們。</summary>
    public bool Gathering => _guestLate is > 0 and < 1;

    private bool Behind(NetSession guest) => !guest.Reconnecting && _client.State == NetState.Playing && _client.Current == null && guest._client is var his && (his.State != NetState.Playing || his.Current?.Phase == MatchPhase.Finished);

    /// <summary>準備與觀戰都跟著 1P，旁邊的人不必另外按。</summary>
    private void MindGuests(double delta)
    {
        for (int i = _guests.Count - 1; i >= 0; i--) if (_guests[i].Failure is { } reason) Leave(i, reason);
        _guestLate = _guests.Any(Behind) ? _guestLate + delta : 0;
        if ((_guestCheck += delta) < .2) return;
        _guestCheck = 0;
        if (_client is not { State: NetState.Lobby, Lobby: { } mine }) return;
        LobbySeat me = mine.Seats[mine.LocalSeat];
        foreach (NetClient guest in _guests.Select(g => g._client))
        {
            if (guest is not { State: NetState.Lobby, Lobby: { } his }) continue;
            LobbySeat him = his.Seats[his.LocalSeat];
            if (me.Rest != him.Rest) guest.Rest(me.Rest);
            else if (me.Ready != him.Ready) guest.SetReady(me.Ready);
        }
    }

    /// <summary>一開始就用這個座位憑證回到進行中的對局；0 表示新加入。</summary>
    public ulong Seat { private get; init; }
    /// <summary>回到進行中的對局時，坐在旁邊的人各自的座位憑證，2P 在最前面。</summary>
    public ulong[] GuestSeats { private get; set; } = [];
    /// <summary>對局中把座位記在本機，遊戲關掉後還回得來。</summary>
    public bool RememberSeat { private get; init; }
    /// <summary>記座位時一起記下登入的是哪台線上伺服器。</summary>
    public string Home { private get; init; } = "";
    /// <summary>接回來的這一局是哪一間房。打到一半回來收不到大廳的資料，記座位時才不會把房號弄丟。</summary>
    public string ResumedRoom { private get; init; } = "";

    private static int TitleId(Settings settings) => Math.Max(0, Titles.Worn.ToList().IndexOf(settings.Title));

    /// <summary>在大廳換了裝扮，告訴同房的人。不在大廳時送不出去，回到大廳時由 <see cref="KeepDressed"/> 補送。</summary>
    public void Dress(Settings settings)
    {
        if (Client.State != NetState.Lobby) return;
        _sent = Attire(settings);
        Client.Dress(_sent.Value.Title, _sent.Value.Pal, _sent.Value.Dye, _sent.Value.Suits);
    }

    /// <summary>最後一次送出的裝扮。</summary>
    private (int Title, int Pal, int Dye, int Suits)? _sent;

    private static (int Title, int Pal, int Dye, int Suits) Attire(Settings settings) => (TitleId(settings), settings.Pal, settings.Dye, Career.Suits(settings));

    /// <summary>
    /// 伺服器記的和現在穿的不一樣時補送一次：開局時、重連途中換了裝扮，或剛打完一局練成名家。
    /// 送過同一套還不一樣（伺服器不收）就不再送，免得一直重送。
    /// </summary>
    public void KeepDressed(LobbySeat seat, Settings settings)
    {
        var now = Attire(settings);
        if ((seat.Title, seat.Pal, seat.Dye, seat.Suits) != now && _sent != now) Dress(settings);
    }

    public NetClient Client => _client;
    /// <summary>房主最近替房間排的新場地。房裡用的還是這張時，每打完一局就再送一張新的，給下一局用。</summary>
    public string FreshArena { get; set; } = "";
    /// <summary>進房後第一次看到大廳時已經決定過要不要套用上次的設定。</summary>
    public bool Settled { get; set; }
    public ArenaMap Map => _client.Map;
    public int LocalId => _client.LocalId;
    /// <summary>旁邊有人時已經併入他們那邊看到的。</summary>
    public MatchSnapshot? Current { get => _client.Current == null ? null : field; private set; }
    public IReadOnlyList<GameEvent> Events => _client.Events;
    public IReadOnlyList<Shout> Said => _client.Said;
    /// <summary>無法繼續時的原因；null 表示仍在運作。</summary>
    public string? Failure { get; private set; }
    /// <summary>斷線前還在大廳等人時，最後看到的房間；對局中是 null。</summary>
    private LobbyInfo? _lobby;
    /// <summary>還沒開打就離開太久，位子被讓掉了；是當時的房間，可以照樣再進去一次。</summary>
    public LobbyInfo? Dropped { get; private set; }
    private LobbyInfo? _lastLobby;
    /// <summary>區網房主離開了，留下來的人可以接著玩；不適用時是 null。</summary>
    public Succession? Heirs { get; private set; }
    /// <summary>和區網房主斷線了，還在試著接回；這時不想等的人也可以接手。</summary>
    /// <summary>
    /// 斷線過了這麼久才算房主不見了，可以跟著接手的人走。只是頓一下、或是自己的網路剛切換，重連就接得回去，
    /// 不能一斷線就被拉到別人（甚至只是同名的陌生人）開的房間。
    /// </summary>
    private const double StrandedAfter = 8;
    public Succession? Stranded => _retries > 0 && _trying >= StrandedAfter && cert == "" && !_guest ? Succession.Of(_lastLobby, false) : null;
    /// <summary>斷線期間聽著有沒有同房的人已經接手。</summary>
    private LanBrowser? _browser;
    /// <summary>已經有人接手，新房間的位址。</summary>
    public (LanBeacon Beacon, string Address)? NewHome => _browser is { } b ? Stranded?.Find(b.Rooms) : null;
    /// <summary>接手別人的房間時照著套用的設定。</summary>
    public LobbyInfo? Inherited { get; init; }
    /// <summary>已經進房，但對局正在打，要等下一局。</summary>
    public bool Waiting => _connected && _client.Token != 0 && _client.State is not (NetState.Lobby or NetState.Playing or NetState.Rejected);
    private bool _triedAgain;
    public bool Reconnecting => _retries > 0 && !_connected;
    /// <summary>還會試幾秒。</summary>
    private int TriesLeft => (int)Math.Ceiling(Math.Max(0, KeepTrying - _trying));
    /// <summary>重新連線時對局中央的大字，兩行。</summary>
    public string Retrying => $"{(cert != "" ? "和伺服器斷線了" : "和房主斷線了")}\n還會試 {TriesLeft} 秒";
    /// <summary>大廳裡放得下完整的說明。</summary>
    public string RetryingInFull => cert != "" ? $"和伺服器失去連線，重新連線中，還會試 {TriesLeft} 秒" : $"和房主失去連線，還會試 {TriesLeft} 秒。{(Stranded != null ? "不想等就按離開，可以接手開房" : "房主若是切出遊戲，回來就會接上")}";

    public override void _Ready()
    {
        // 比 Main 早收封包，這一幀到的快照這一幀就用得上
        ProcessPriority = -1;
        Open(Seat);
    }

    private void Open(ulong token)
    {
        _connected = false;
        _timer = 0;
        _silence = new();
        _peer = new();
        _client = new(nameOverride ?? settings.PlayerName, token, settings.Profession, room, ticket, TitleId(settings), settings.Pal, settings.Dye, Career.Suits(settings)) { Send = Send, Clock = () => Time.GetTicksUsec() / 1000.0 };
        if (_peer.CreateClient(Resolve(host), port) != Error.Ok) { Failure = "找不到這個位址，請檢查有沒有打錯"; return; }
        if (cert == "") return;
        var trusted = new X509Certificate();
        if (trusted.LoadFromString(cert) != Error.Ok || _peer.Host.DtlsClientSetup(Luckfall.Server.ServerNode.TlsName, TlsOptions.Client(trusted)) != Error.Ok) Failure = "伺服器的憑證無效";
    }

    /// <summary>網域同時有 IPv4 與 IPv6、這台也有 IPv4 時用 IPv4。Godot 只試系統排在最前面的那個，常是 IPv6，但伺服器的容器與家裡的路由器多半只開 IPv4 的 UDP。</summary>
    private static string Resolve(string host)
    {
        // 只有 IPv6 的手機網路沒有 IPv4 可走，硬用 IPv4 會連不上，交給系統挑
        if (host.IsValidIPAddress() || !HasIpv4()) return host;
        string found = IP.ResolveHostname(host, IP.Type.Ipv4);
        return found != "" ? found : host;
    }

    /// <summary>這台有沒有本機以外的 IPv4 位址。</summary>
    private static bool HasIpv4() => IP.GetLocalAddresses().Any(a => a.Contains('.') && !a.StartsWith("127."));

    private void Send(byte[] packet, bool reliable)
    {
        if (!_connected) return;
        _peer.SetTargetPeer((int)MultiplayerPeer.TargetPeerServer);
        _peer.TransferMode = reliable ? MultiplayerPeer.TransferModeEnum.Reliable : MultiplayerPeer.TransferModeEnum.Unreliable;
        _peer.PutPacket(packet);
    }

    private bool _renewed;

    /// <summary>這一局用的是我替房間排的新場地，結算時就送下一張，按「再來一局」也會換。</summary>
    private void NextFresh()
    {
        bool over = _client.State == NetState.Playing && _client.Current?.Phase == MatchPhase.Finished;
        if (!over) { _renewed = false; return; }
        if (_renewed || FreshArena == "") return;
        if (ArenaDraft.From(_client.Map).ToCode() != FreshArena) { _renewed = true; return; }
        if (Luckfall.Client.FreshArena.TryTake() is not { } next) return;
        _renewed = true;
        _client.SetArena(FreshArena = next.ToCode());
    }

    public override void _Process(double delta)
    {
        if (Failure != null) return;
        MindGuests(delta);
        if (Stranded != null != (_browser != null))
        {
            _browser?.QueueFree();
            _browser = _browser == null ? new() : null;
            if (_browser != null) AddChild(_browser);
        }
        // 等著重試時連線已經關了，再輪詢只會一直寫錯誤紀錄
        if (_peer.GetConnectionStatus() != MultiplayerPeer.ConnectionStatus.Disconnected) _peer.Poll();
        _timer += delta;
        // 程式停住的時間不算，手機切回來才有完整的時間可以試
        if (_retries > 0) _trying += Math.Min(delta, .25);
        switch (_peer.GetConnectionStatus())
        {
            case MultiplayerPeer.ConnectionStatus.Connected:
                if (!_connected) { _connected = true; _refused = 0; _client.Connected(); }
                bool heard = _peer.GetAvailablePacketCount() > 0;
                while (_peer.GetAvailablePacketCount() > 0)
                {
                    try { _client.Receive(_peer.GetPacket()); }
                    catch (Exception e) when (e is IOException or InvalidDataException) { GD.PushWarning($"丟棄無法解讀的封包：{e.Message}"); }
                }
                if (_client.State is NetState.Playing or NetState.Lobby) (_retries, _trying) = (0, 0);
                if (_client.State == NetState.Lobby) _lobby = _lastLobby = _client.Lobby; else if (_client.State == NetState.Playing) _lobby = null;
                if (GuestSeats.Length > 0 && _client.State is (NetState.Playing or NetState.Lobby))
                {
                    CouchPilot.Seat(1 + GuestSeats.Length);
                    foreach (ulong seat in GuestSeats) Bring(settings.Guests[_guests.Count], seat);
                    GuestSeats = [];
                }
                Remember();
                NextFresh();
                if (_client.State == NetState.Rejected)
                {
                    if (_client.Rejection == RejectReason.Closed && cert == "") Heirs = Succession.Of(_lastLobby, true);
                    if (_client.Rejection == RejectReason.BadToken && _client.Token != 0) Dropped = _lobby;
                    Failure = _client.Rejection switch
                    {
                        RejectReason.WrongVersion => "遊戲版本和對方不同，請都更新到最新版",
                        // 伺服器擋下同機的人也是這個理由：陌生人配對的房間一台裝置只坐一個人、一台最多坐四個人
                        RejectReason.Full when _guest => "房間已滿，或這間房不能再從同一台裝置加人",
                        RejectReason.Full => "房間已滿，或伺服器已開滿房間",
                        RejectReason.BadToken when Dropped != null => "離開太久，房間的位子已經讓出去了",
                        RejectReason.BadToken when _client.Token != 0 => "那場對局已經結束",
                        RejectReason.BadToken => "這台伺服器只收線上配對的玩家，或入場憑證已過期",
                        RejectReason.Evicted => "你被請離了這間房",
                        RejectReason.Barred => "你或同一個網路的人剛被請離這間房，請過一分鐘再試",
                        RejectReason.Moved => "你的帳號在另一台裝置進了這間房，這台先離開",
                        RejectReason.Closed => cert != "" ? "遊戲伺服器正在更新或重開，過幾分鐘再進來" : "房主關掉了房間",
                        _ => "伺服器拒絕連線",
                    };
                }
                else if (_silence.Lost(Time.GetTicksMsec() / 1000.0, heard, _client.ExpectsPackets) && _client.Token != 0) Lost();
                break;
            case MultiplayerPeer.ConnectionStatus.Connecting when _timer > (cert != "" ? SecureConnectTimeout : ConnectTimeout):
                _refused = 0;
                Lost();
                break;
            case MultiplayerPeer.ConnectionStatus.Disconnected when !_connected && _timer > RetryDelay:
                _refused++;
                Lost();
                break;
            case MultiplayerPeer.ConnectionStatus.Disconnected when _connected:
                Lost();
                break;
        }
    }

    /// <summary>重連途中狀態未定，不動紀錄；回到大廳、終局或座位失效才清掉。</summary>
    private void Remember()
    {
        if (!RememberSeat) return;
        bool finished = _client.State is NetState.Lobby or NetState.Rejected || Current?.Phase == MatchPhase.Finished;
        if (finished) { if (_remembered != null || Seat != 0) ResumeFile.Delete(); _remembered = null; }
        else if (_client.State == NetState.Playing)
        {
            ulong[] guests = [.. _guests.Select(g => g._client.Token)];
            bool settled = !guests.Contains(0ul);
            // 旁邊的人還沒接回來時留著原本的紀錄，這時又關掉遊戲也還找得到他們。
            // 不是接回來的這一局還沒有紀錄：旁邊的人還在連線也先記下 1P 與已經坐好的人，否則這時關掉遊戲，1P 也回不去
            bool first = _remembered == null && Seat == 0;
            if (!settled && !first || _remembered != null && guests.SequenceEqual(_remembered)) return;
            ulong[] kept = [.. guests.Where(t => t != 0)];
            string code = _client.Lobby?.Room is { Length: > 0 } seen ? seen : room != "" ? room : ResumedRoom;
            new ResumeFile(host, port, _client.Token, cert, Home, kept, code).Save();
            _remembered = settled ? guests : kept;
        }
    }

    private void Lost()
    {
        _peer.Close();
        bool canResume = _client.Token != 0;
        // 線上配對的加密交握在掉包的網路上不一定一次就成；票證還沒用掉，換一條連線再試一次
        if (!canResume && !_connected && cert != "" && !_triedAgain) { _triedAgain = true; Open(0); return; }
        if (Restarted && (!canResume || _trying >= KeepTrying))
        {
            Failure = canResume ? "接不回那場對局。遊戲伺服器可能重新啟動過，或是你的網路斷了" : "遊戲伺服器可能正在重新啟動，等一下再試";
            return;
        }
        _retries++;
        if (canResume && _trying >= KeepTrying && cert == "")
        {
            Heirs = Succession.Of(_lastLobby, true);
            // 房主不在了，那場對局也就沒了；紀錄若是別的對局留下的（例如先前線上配對閃退），留著讓人回去
            if (RememberSeat && (_remembered != null || Seat != 0)) ResumeFile.Delete();
        }
        if (!canResume || _trying >= KeepTrying) { Failure = canResume ? (cert != "" ? "和伺服器失去連線，重連沒有成功。請檢查網路，稍後再試" : "和房主失去連線，重連沒有成功。房主可能已經關掉遊戲") : (cert != "" ? $"連不上 {host}（UDP {port}）。大家都這樣是伺服器防火牆沒開，只有你就換個網路試試" : $"連不上這間房。請確認位址正確、房主已開房，且防火牆允許 UDP {port}"); return; }
        Open(_client.Token);
    }

    public void Step(Buttons local)
    {
        _client.Step(local);
        Current = _client.Current;
        for (int i = 0; i < _guests.Count; i++) _guests[i].Step(GuestInputs[i]);
        if (Current is not { } shown || Us is not { Length: > 1 } us) return;
        for (int i = 0; i < _guests.Count; i++)
            if (us.AsSpan(1).Contains(_guests[i].LocalId) && _guests[i].Current is { } his && his.Players.Length == shown.Players.Length && Math.Abs(his.Tick - shown.Tick) <= 2 * MatchConfig.TickRate)
                Mates.Join(shown, his, _guests[i].LocalId, i + 1);
        Mates.Blur(shown, us);
    }

    /// <summary>這個人的技能還要幾個 tick；只知道坐在這裡的人。</summary>
    public int Cooldown(int id) => id == LocalId ? Current?.SkillCooldown ?? 0 : _guests.Find(g => g.LocalId == id)?.Current?.SkillCooldown ?? 0;

    /// <summary>結算時坐在這裡的人一起按「再來一局」。</summary>
    public void Again()
    {
        _client.SetReady(true);
        foreach (NetSession guest in _guests) guest._client.SetReady(true);
    }

    public void Say(int line) => _client.Say(line);

    public override void _ExitTree() => _peer.Close();
}
