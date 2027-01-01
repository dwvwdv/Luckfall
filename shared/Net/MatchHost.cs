using System.Security.Cryptography;

namespace Luckfall.Shared;

/// <summary>大廳什麼時候開始倒數。全員準備時一律立刻開局。</summary>
public enum LobbyStart
{
    /// <summary>有人進來就倒數，用於互不認識的公開房。</summary>
    Always,
    /// <summary>有人準備才倒數，用於後端配對的房間；沒有人能一直擋著大家。</summary>
    AnyReady,
    /// <summary>房主準備才倒數，用於朋友房，讓人來得及加入。</summary>
    HostReady,
}

public sealed record HostConfig
{
    /// <summary>固定使用的地圖，房主也不能改；null 表示每局輪替。</summary>
    public int? MapIndex { get; init; }
    /// <summary>輪替的順序洗過牌，每間房都不同；否則照編號從頭開始。</summary>
    public bool ShuffleMaps { get; init; }
    /// <summary>開局時用電腦補到這個人數。</summary>
    public int FillTo { get; init; } = MatchSim.MaxPlayers;
    public string RoomCode { get; init; } = "";
    /// <summary>用電腦補滿空位，見 <see cref="RoomSettings"/>。</summary>
    public bool Bots { get; init; } = true;
    /// <summary>一開始就是分隊對戰。</summary>
    public bool Teamed { get; init; }
    public BotLevel BotLevel { get; init; } = BotLevel.Normal;
    public int LobbyTicks { get; init; } = 30 * MatchConfig.TickRate;
    public int ResultTicks { get; init; } = 20 * MatchConfig.TickRate;
    public int HelloTimeoutTicks { get; init; } = 5 * MatchConfig.TickRate;
    /// <summary>連著線但按鍵這麼久都沒有變化，就由電腦代打。</summary>
    public int IdleTicks { get; init; } = 20 * MatchConfig.TickRate;
    /// <summary>
    /// 大廳裡離線的人，座位替他留多久。手機切去別的程式傳邀請碼，幾秒就會斷線；
    /// 留到他回來，房間和邀請碼才不會失效。
    /// </summary>
    public int LobbyKeepTicks { get; init; } = 5 * 60 * MatchConfig.TickRate;
    /// <summary>好友房只差房主沒準備，而他這麼久都沒有動靜，就照樣開始倒數（暫定）。</summary>
    public int HostWaitTicks { get; init; } = 90 * MatchConfig.TickRate;
    /// <summary>沒有電腦的對局，對手全都離線這麼久就提前收尾；要夠長，讓短暫斷線的人回得來。</summary>
    public int AloneTicks { get; init; } = 20 * MatchConfig.TickRate;
    /// <summary>提前收尾時還留給最後一人的時間。</summary>
    public int CutShortTicks { get; init; } = 10 * MatchConfig.TickRate;
    public MatchConfig Match { get; init; } = new();
    /// <summary>房主不能改對局長度與人數，用於陌生人配對的公開房。</summary>
    public bool LengthLocked { get; init; }
    public LobbyStart Start { get; init; }
    /// <summary>房主可以讓陌生人加入，見 <see cref="RoomSettings.Open"/>。</summary>
    public bool CanOpen { get; init; }
}

/// <summary>
/// 一個房間的伺服器邏輯：大廳 → 對局 → 結算 → 回大廳。不知道底層用什麼傳輸，
/// 只透過 <see cref="Send"/> 送、<see cref="Receive"/> 收，所以能在測試裡模擬延遲與掉包。
/// </summary>
public sealed class MatchHost(HostConfig config, ulong seed, Dictionary<int, NavGraph>? sharedNavs = null)
{
    private const int MaxQueuedInputs = 3;
    /// <summary>佇列連續這麼多 tick 都有剩，就表示那一格緩衝是多餘的延遲。</summary>
    private const int SpareTicks = 150;
    /// <summary>大廳名單可以連續送出的次數，用完後每 <see cref="LobbyRefillTicks"/> 補一次。</summary>
    private const int LobbyBurst = 16, LobbyRefillTicks = 3;
    /// <summary>換過按鍵的秒數不到全場的幾分之一就算掛機。正常玩幾乎每秒都在換。</summary>
    private const int IdleShare = 4;

    private sealed class Seat
    {
        public required string Name;
        /// <summary>本人送來的名字；<see cref="Name"/> 可能為了不重複而加上編號。</summary>
        public required string GivenName;
        public required ulong Token;
        /// <summary>後端帳號；沒有後端時為 null。</summary>
        public Guid? UserId;
        /// <summary>坐在同一台電腦前帶他進來的人的憑證，見 <see cref="Mates"/>；自己進來的是 0。</summary>
        public ulong Leader;
        /// <summary>帶他進來的人的後端帳號。</summary>
        public Guid? With;
        public int? Connection;
        /// <summary>第幾個進房的；離線的人回來時排回原位，房主才還是房主。</summary>
        public int Order;
        /// <summary>沒在場上時離線，座位留到這個 tick。</summary>
        public int KeepUntil;
        public Profession Profession;
        /// <summary>戴著的稱號，見 <see cref="Titles.Worn"/>。</summary>
        public int Title, Pal, Dye, Suits;
        public bool Ready;
        /// <summary>先觀戰：開局不等他也不算人數，直到他改回來。</summary>
        public bool Rest;
        /// <summary>這輪系列賽下場打過；從頭到尾都在看的人不排進名次，不然一個人打電腦也能「贏過朋友」。</summary>
        public bool Played;
        /// <summary>選的隊伍；個人戰時也記著，但不使用。</summary>
        public int Team;
        /// <summary>沒有下場時跟著誰觀戰。</summary>
        public int Watches = -1;
        /// <summary>這個 tick 之後才能再換人看。</summary>
        public int WatchAt;
        /// <summary>在這間房贏過幾局；離開就不留。</summary>
        public int Wins;
        /// <summary>這輪系列賽累計的氣運。晚到的人從 0 開始，短暫離線的人回來時還在。</summary>
        public int Score;
        /// <summary>結算時投給第幾個候選，-1 是還沒投。</summary>
        public int Vote = -1;
        public int PlayerId = -1;
        public uint AckSeq;
        public Buttons Last;
        public int Spare;
        /// <summary>這場有幾秒換過按鍵，以及最近一次是第幾秒。</summary>
        public int BusySeconds, BusyAt = -1;
        /// <summary>按鍵多久沒有變化。</summary>
        public int Idle;
        public readonly SortedDictionary<uint, Buttons> Inputs = [];
        public readonly ChatLimit Chat = new(ChatLimit.HostSeconds);
        /// <summary>在等待室裡的樣子；還沒走動過是 null。</summary>
        public Stroll? Strolled;
        public int StrolledAt = -1;
        public int Id => Order & 0xFFFF;
    }

    private readonly DetRandom _rng = new(seed);
    private readonly List<Seat> _seats = [];
    /// <summary>在大廳離線、可能會回來的人。不在名單上，也不算人數，別人不必等他。</summary>
    private readonly List<Seat> _away = [];
    private int _joined;
    private readonly Dictionary<int, int> _pending = [];
    private readonly Dictionary<int, NavGraph> _navs = sharedNavs ?? [];
    private RoomSettings _settings = new(config.MapIndex, config.BotLevel, config.Match.MatchTicks / MatchConfig.TickRate, config.FillTo, config.Teamed, config.Bots);
    // 伺服器指定了特殊長度（--match-seconds）時也不讓房主改
    private readonly bool _lengthLocked = config.LengthLocked || !RoomSettings.Lengths.Contains(config.Match.MatchTicks / MatchConfig.TickRate);
    private readonly MapOrder _order = config.ShuffleMaps ? new(new(seed ^ 0x4D41_5053)) : new();
    /// <summary>這一局的場地；-1 是還沒挑，第一個人進來時由 <see cref="FitMap"/> 挑。</summary>
    private int _map = config.MapIndex ?? -1;
    /// <summary>房主自己做的場地，取代 _map；要等檢查過才會換上。</summary>
    private sealed record Arena(string Code, ArenaMap Map, NavGraph Nav);
    private Arena? _arena;
    private Task<Arena?>? _checking;
    private int _arenaAllowedAt;
    /// <summary>檢查中的那張是這個人在結算時送來的：換上時不取消準備，他離線了就不換。</summary>
    private Seat? _forNext;
    /// <summary>整台伺服器一次只檢查一張，免得有人用很多房間占滿處理器。</summary>
    private static readonly Lock OneCheck = new();
    /// <summary>同一間房兩次送場地至少隔這麼久。</summary>
    private const int ArenaGapTicks = 2 * MatchConfig.TickRate;
    private const int WatchGapTicks = MatchConfig.TickRate / 3;
    private ArenaMap Place => _arena?.Map ?? Maps.All[_map];
    private BotBrain[] _bots = [];
    private Puppeteer? _puppeteer;
    private readonly DetRandom _puppetRng = new(seed ^ 0xDEC0), _castRng = new(seed ^ 0xCA57), _dealRng = new(seed ^ 0xDEA1);
    private readonly TwistOrder _twists = new(new(seed ^ 0x7157));
    /// <summary>這一局實際的玩法；房間選「每局不同」時由 <see cref="_twists"/> 決定。</summary>
    private Twist _twist;
    /// <summary>沒有電腦的對局只剩一方在場多久了，以及這場是不是因此提前結束。</summary>
    private int _aloneTicks;
    private bool _cutShort;
    // 這兩個的種子錯開，不動用 _rng，開局的亂數順序才不變
    private readonly BotShouts _botShouts = new(seed ^ 0x5348_4F55_5453);
    /// <summary>每個角色最早可以再喊話的時間。跟著角色而不是連線，重連不會重新計算。</summary>
    private readonly int[] _shoutReadyAt = new int[MatchSim.MaxPlayers];
    private int _ticks;
    private PlayerCard[] _cards = [];
    private int _timer;
    private readonly DetRandom _ballotRng = new(seed ^ 0x5649_4E47);
    /// <summary>這次結算可以投的場地；固定場地或用自製場地時是空的。</summary>
    private int[] _ballot = [];
    /// <summary>結算時有人按下、投票、離線或進來，名單還沒送出。</summary>
    private bool _againStale;
    private int _lobbyBudget = LobbyBurst * LobbyRefillTicks;
    private bool _lobbyStale, _counting;
    /// <summary>這輪系列賽打完幾局。</summary>
    private int _rounds;
    /// <summary>最後一局打完時的名次，之後有人離開也不變。</summary>
    private (string, int)[]? _final;

    /// <summary>連線編號、封包、是否需要可靠送達。</summary>
    public required Action<int, byte[], bool> Send { private get; init; }
    public required Action<int> Kick { private get; init; }
    public Action<string>? Log { private get; init; }
    public Action<MatchReport>? MatchEnded { private get; init; }
    /// <summary>房主請人離開：連線編號、那個座位的憑證、本人送來的名字。</summary>
    public Action<int, ulong, string>? Evicted { private get; init; }

    public MatchSim? Sim { get; private set; }
    /// <summary>房主開放了這間房，而且陌生人現在進來不必空等：還在大廳，或有電腦可以接手。</summary>
    public bool OpenToStrangers => _settings.Open && HumanCount > 0 && CanJoin && (Sim == null || _settings.Bots) && CanPlayNow;
    public int HumanCount => _seats.Count(s => s.Connection != null);
    /// <summary>這一局大約什麼時候打完（Unix 秒），沒有在打就是 0。開局時算一次就不變，心跳才不會每秒都不同。</summary>
    public long EndsAt => Sim is { Phase: not MatchPhase.Finished } ? _endsAt : 0;
    private long _endsAt;
    /// <summary>在線的人的後端帳號。</summary>
    public IEnumerable<Guid> Users => _seats.Where(s => s.Connection != null).Select(s => s.UserId).OfType<Guid>();
    public bool HasSeat(ulong token) => _seats.Exists(s => s.Token == token) || _away.Exists(s => s.Token == token);
    /// <summary>有人在大廳離線，座位還替他留著。</summary>
    public bool Expecting => _away.Count > 0;
    /// <summary>新玩家現在進得來。對局中沒有電腦座位可接手的話，先觀戰，下一局一起玩。</summary>
    public bool CanJoin => _seats.Count < MatchSim.MaxPlayers;
    /// <summary>現在進來不必先觀戰整局。快速配對只找這種房間；沒有電腦的房間由 <see cref="OpenToStrangers"/> 另外排除。</summary>
    public bool CanPlayNow => CanJoin && (Sim is null or { Phase: MatchPhase.Finished } || !_settings.Bots || BotToReplace() >= 0);
    /// <summary>被丟棄的不合法封包數。</summary>
    public int BadPackets { get; private set; }

    public void Connected(int connection) => _pending[connection] = config.HelloTimeoutTicks;

    public void Disconnected(int connection)
    {
        _pending.Remove(connection);
        if (Find(connection) is not { } seat) return;
        seat.Connection = null;
        seat.Inputs.Clear();
        seat.Last = Buttons.None;
        Log?.Invoke($"{seat.Name} 離線{(Sim != null ? "，可重連" : "")}");
        if (Sim == null) { SetAside(seat); SendLobby(); }
        else
        {
            if (seat.PlayerId < 0) SetAside(seat);
            _againStale = true;
            Mark(seat, away: true);
            // 觀戰的人改跟還在場的
            foreach (Seat s in _seats) if (s.PlayerId < 0 && s.Watches == seat.PlayerId) SendStart(s);
        }
    }

    private void SetAside(Seat seat)
    {
        _seats.Remove(seat);
        (seat.PlayerId, seat.Watches, seat.Ready, seat.Vote, seat.KeepUntil) = (-1, -1, false, -1, _ticks + config.LobbyKeepTicks);
        // 一直進進出出也不會越積越多
        if (_away.Count == MatchSim.MaxPlayers) _away.RemoveAt(0);
        _away.Add(seat);
    }

    /// <summary>先前在大廳離線的人回來了，拿回原本的座位；不是的話回 null。</summary>
    private Seat? Return(ulong token, Guid? user)
    {
        if (_away.Find(s => token != 0 && s.Token == token || user != null && s.UserId == user) is not { } seat) return null;
        _away.Remove(seat);
        if (seat.Token != token) Reissue(seat);
        // 名字可能已經被後來的人用了
        seat.Name = UniqueName(seat.GivenName);
        return seat;
    }

    /// <summary>換一張座位憑證；坐在同一台電腦前的人還是跟著他。</summary>
    private void Reissue(Seat seat)
    {
        ulong old = seat.Token;
        seat.Token = NewToken();
        foreach (Seat mate in _seats.Concat(_away)) if (mate.Leader == old) mate.Leader = seat.Token;
    }

    public void Receive(int connection, byte[] packet)
    {
        try
        {
            var (kind, r) = Wire.Open(packet);
            using (r) Handle(connection, kind, r);
        }
        catch (Exception e) when (e is EndOfStreamException or InvalidDataException or IOException)
        {
            BadPackets++;
        }
    }

    /// <summary>在房間最久而且在線的人。座位依加入順序排列。</summary>
    private int HostSeat => _seats.FindIndex(s => s.Connection != null);

    /// <summary>下一局會下場的人。</summary>
    private IEnumerable<Seat> Players => _seats.Where(s => !s.Rest);

    /// <summary>沒有電腦時要有對手才能開局：至少兩個人，分隊時兩隊都要有人。</summary>
    private bool EnoughPeople => _settings.Bots ? Players.Any() : Sides(Players) >= 2;

    /// <summary>這些人分成幾方：個人戰一人一方。</summary>
    private int Sides(IEnumerable<Seat> seats) => _settings.Teamed ? seats.Select(s => s.Team).Distinct().Count() : seats.Count();

    private bool Counting => EnoughPeople && config.Start switch
    {
        LobbyStart.HostReady => HostSeat >= 0 && (_held >= config.HostWaitTicks || (_seats[HostSeat].Rest ? _seats.Exists(s => s.Ready) : _seats[HostSeat].Ready)),
        LobbyStart.AnyReady => _seats.Exists(s => s.Ready),
        _ => true,
    };

    /// <summary>其他人都準備好，只等房主多久了；房主一有動靜就重算。</summary>
    private int _held;

    /// <summary>只差房主沒準備；坐在他旁邊的 2P 跟著他，不另外算。</summary>
    private bool OnlyHostLeft => config.Start == LobbyStart.HostReady && HostSeat >= 0 && _seats[HostSeat] is { Ready: false, Rest: false } host
        && Players.Any(s => s.Ready) && Players.All(s => s.Ready || s == host || s.Leader == host.Token);

    private void HostStirred()
    {
        bool counting = _held >= config.HostWaitTicks;
        _held = 0;
        if (counting) SendLobby();
    }

    private Seat? Find(int connection) => _seats.Find(s => s.Connection == connection);

    private void Handle(int connection, MessageKind kind, BinaryReader r)
    {
        Seat? seat = Find(connection);
        // 等待室的位置沒在動也會隔一陣子重送，不算房主有動靜；他真的在按鍵時客戶端另外會送 Attire
        if (seat != null && Sim == null && kind is not (MessageKind.Input or MessageKind.Stroll) && seat == _seats[HostSeat]) HostStirred();
        switch (kind)
        {
            case MessageKind.Hello when seat == null && _pending.ContainsKey(connection):
                Join(connection, Wire.ReadHello(r));
                break;
            case MessageKind.Ready when seat != null && Sim == null:
                bool ready = r.ReadBoolean();
                if (ready == seat.Ready) break;
                seat.Ready = ready;
                if (ready) seat.Rest = false;
                SendLobby();
                break;
            // 結算時按「再來一局」：不能送大廳名單，否則客戶端會提早離開結算畫面。按了就不能收回，每人最多引發一次廣播
            case MessageKind.Ready when seat != null && Sim!.Phase == MatchPhase.Finished:
                if (!r.ReadBoolean() || seat.Ready) break;
                (seat.Ready, seat.Rest) = (true, false);
                _againStale = true;
                break;
            // 每人每個 tick 最多引發一次廣播，因為名單合併到下一個 tick 才送
            case MessageKind.Vote when seat != null && Sim is { Phase: MatchPhase.Finished }:
                int vote = Wire.ReadVote(r);
                if (vote >= _ballot.Length || vote == seat.Vote) break;
                seat.Vote = vote;
                _againStale = true;
                break;
            // 配對進來的房間是來打的，不能先觀戰
            case MessageKind.Rest when seat != null && Sim == null:
                bool rest = r.ReadBoolean();
                if (rest == seat.Rest || config.LengthLocked) break;
                (seat.Rest, seat.Ready) = (rest, false);
                SendLobby();
                break;
            case MessageKind.Pick when seat != null && Sim == null:
                Profession pick = Wire.ReadPick(r);
                if (pick == seat.Profession) break;
                seat.Profession = pick;
                SendLobby();
                break;
            case MessageKind.Attire when seat != null && Sim == null:
                (int, int, int, int) attire = Wire.ReadAttire(r);
                if (attire == (seat.Title, seat.Pal, seat.Dye, seat.Suits)) break;
                (seat.Title, seat.Pal, seat.Dye, seat.Suits) = attire;
                SendLobby();
                break;
            case MessageKind.Side when seat != null && Sim == null:
                int side = Wire.ReadSide(r);
                if (!_settings.Teamed || side == seat.Team) break;
                (seat.Team, seat.Ready) = (side, false);
                SendLobby();
                break;
            case MessageKind.Deal when seat != null && Sim == null:
                if (!_settings.Teamed || seat != _seats[HostSeat] || Players.Count() < Teams.DealFrom) break;
                DealSides();
                foreach (Seat s in Players) s.Ready = false;
                SendLobby();
                break;
            case MessageKind.Room when seat != null && Sim == null:
                // 先驗證再看權限，格式不合一律計入壞封包
                RoomSettings wanted = Wire.ReadRoom(r);
                if (wanted.MatchSeconds != _settings.MatchSeconds && !RoomSettings.Lengths.Contains(wanted.MatchSeconds)) throw new InvalidDataException("不能選的對局長度");
                if (wanted.FillTo != _settings.FillTo && wanted.FillTo is < MatchSim.MinPlayers or > MatchSim.MaxPlayers) throw new InvalidDataException("不能選的人數");
                if (seat == _seats[HostSeat]) Change(wanted);
                break;
            // 結算時也收，下一局才換上；這時按「再來一局」就是同意玩下一張
            case MessageKind.Arena when seat != null && Sim is null or { Phase: MatchPhase.Finished }:
                string code = Wire.ReadArena(r);
                if (Sim != null && code == "") break;
                if (CanEvict && config.MapIndex == null && seat == _seats[HostSeat]) Propose(code, seat);
                break;
            case MessageKind.Watch when seat is { PlayerId: < 0 } && Sim is { Phase: not MatchPhase.Finished }:
                int followed = Wire.ReadWatch(r, _cards.Length);
                if (followed == seat.Watches || _ticks < seat.WatchAt) break;
                seat.WatchAt = _ticks + WatchGapTicks;
                Follow(seat, followed);
                break;
            case MessageKind.Say when seat is { PlayerId: >= 0 } && Sim is { Phase: not MatchPhase.Finished }:
                int line = Wire.ReadSay(r);
                if (_ticks < _shoutReadyAt[seat.PlayerId]) break;
                _shoutReadyAt[seat.PlayerId] = _ticks + Shouts.HostGapTicks;
                SendShout(new(seat.PlayerId, line), except: seat);
                break;
            case MessageKind.Chat when seat != null:
                string text = Wire.ReadChat(r);
                // 內容不寫進伺服器紀錄
                if (text != "" && seat.Chat.TryUse()) Broadcast(Wire.Chatted(new(seat.Name, seat.PlayerId >= 0 ? seat.PlayerId : _seats.IndexOf(seat), text)));
                break;
            case MessageKind.Evict when seat != null && Sim == null:
                string name = Wire.ReadEvict(r);
                if (CanEvict && seat == _seats[HostSeat] && _seats.Find(s => s.Name == name) is { } target && target != seat) Evict(target);
                break;
            // 一個 tick 只收一次，客戶端本來就只照固定步調送
            case MessageKind.Stroll when seat != null && Sim == null && seat.StrolledAt != _ticks:
                (seat.Strolled, seat.StrolledAt, _yardStale) = (Yard.Clamp(Wire.ReadStroll(r, seat.Id)), _ticks, true);
                break;
            case MessageKind.Input when seat != null && Sim != null:
                var (newest, recent) = Wire.ReadInput(r);
                for (int i = 0; i < recent.Length; i++)
                {
                    long seq = (long)newest - recent.Length + 1 + i;
                    // 太舊的已處理；離目前太遠的不合理，直接忽略
                    if (seq > seat.AckSeq && seq <= seat.AckSeq + 600L) seat.Inputs.TryAdd((uint)seq, recent[i]);
                }
                break;
        }
    }

    /// <summary>朋友房才有真正的房主；公開房的房主只是最早進來的陌生人。</summary>
    private bool CanEvict => config.Start == LobbyStart.HostReady;

    private void Evict(Seat target)
    {
        _seats.Remove(target);
        Log?.Invoke($"{target.Name} 被房主請離");
        if (target.Connection is { } c)
        {
            Evicted?.Invoke(c, target.Token, target.GivenName);
            Refuse(c, RejectReason.Evicted);
        }
        EvictMates(target.Token);
        SendLobby();
    }

    /// <summary>帶他們進來的人不在了，同一台電腦的人也一起離開。</summary>
    private void EvictMates(ulong leader)
    {
        // 剛好斷線、還在等回來的也一樣不留，否則拿自己的憑證又坐回來
        _away.RemoveAll(s => s.Leader == leader);
        foreach (Seat mate in _seats.Where(s => s.Leader == leader).ToArray())
        {
            // 打到一半時座位留著給電腦代打
            if (Sim == null) _seats.Remove(mate);
            mate.Token = NewToken();
            if (mate.Connection is not { } c) continue;
            if (Sim != null) Disconnected(c);
            Refuse(c, RejectReason.Evicted);
        }
    }

    /// <summary>請這個帳號離開，打到一半就由電腦接手，也不能再用原本的憑證重連。不在這間房就沒事。</summary>
    /// <summary>被後端請出去的帳號。手上還有停用前拿到的票證，不擋的話同一個帳號一連回來就取回原座位。</summary>
    private readonly HashSet<Guid> _removed = [];

    public void Remove(Guid user)
    {
        _removed.Add(user);
        if (_seats.Find(s => s.UserId == user && s.Connection != null) is not { Connection: { } c } seat) return;
        ulong token = seat.Token;
        seat.Token = NewToken();
        Disconnected(c);
        // 大廳裡離線的位子會留五分鐘等他回來；被請離開的不留
        _away.RemoveAll(s => s.UserId == user);
        Refuse(c, RejectReason.Evicted);
        EvictMates(token);
    }

    /// <summary>內容是陌生人給的，而且最壞要算 0.1 秒，所以放到背景檢查，別間房才不會跟著頓。</summary>
    private void Propose(string code, Seat from)
    {
        if (code == "")
        {
            _checking = null;
            if (_arena != null) UseArena(null);
            return;
        }
        if (code == _arena?.Code || _checking != null || _ticks < _arenaAllowedAt) return;
        _arenaAllowedAt = _ticks + ArenaGapTicks;
        _forNext = Sim != null ? from : null;
        // 用自己的執行緒，執行緒池忙的時候才不會排不到
        _checking = Task.Factory.StartNew(() =>
        {
            lock (OneCheck)
            {
                if (ArenaDraft.FromCode(code) is not { } draft || ArenaCheck.Run(draft, out ArenaMap map, out NavGraph nav).Count > 0) return null;
                return new Arena(code, map, nav);
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    private void UseArena(Arena? arena)
    {
        _arena = arena;
        // 換場地和改設定一樣，先前的準備不能沿用；結算時送來的除外
        if (arena == null || _forNext == null) foreach (Seat s in _seats) s.Ready = false;
        SendLobby();
    }

    private void Change(RoomSettings wanted)
    {
        if (wanted == _settings || config.MapIndex != null && wanted.MapIndex != _settings.MapIndex
            || !config.CanOpen && wanted.Open
            || _lengthLocked && wanted.MatchSeconds != _settings.MatchSeconds
            || config.LengthLocked && (wanted.FillTo != _settings.FillTo || wanted.Teamed != _settings.Teamed || wanted.Bots != _settings.Bots || wanted.Twist != _settings.Twist || wanted.Series != _settings.Series
                // 配對來的陌生人房主不能替大家決定每局換隊友
                || wanted.Redeal != _settings.Redeal)) return;
        if (wanted.MapIndex != _settings.MapIndex) (_arena, _checking) = (null, null);
        // 個人和分隊的算法不同，分數不能混在一起；換場地、時間或玩法則接著算
        if (wanted.Series != _settings.Series || wanted.Teamed != _settings.Teamed) RestartSeries();
        bool sameGame = wanted == _settings with { Open = wanted.Open, Redeal = wanted.Redeal };
        _settings = wanted;
        _map = wanted.MapIndex ?? _map;
        FitMap();
        // 先前的準備是對舊設定的同意，不能沿用；只是開放加入或打完要不要重新分隊的話，這局怎麼打沒有變
        if (!sameGame) foreach (Seat s in _seats) s.Ready = false;
        SendLobby();
    }

    /// <summary>把下場的人重新抽成兩隊；人太少時不變。</summary>
    private void DealSides()
    {
        Seat[] dealt = [.. Players];
        foreach (var (who, to) in dealt.Zip(Teams.Deal([.. dealt.Select(s => s.Team)], _dealRng))) who.Team = to;
    }

    private void RestartSeries()
    {
        (_rounds, _final) = (0, null);
        foreach (Seat s in _seats.Concat(_away)) (s.Score, s.Played) = (0, false);
    }

    /// <summary>把剛打完的這局算進系列賽。每位真人累計自己的氣運，分隊時累計整隊的；離線由電腦代打的也算。</summary>
    private void ScoreSeries()
    {
        if (_settings.Series == 0) return;
        _rounds++;
        foreach (Seat s in _seats)
            if (s.PlayerId >= 0 && Sim!.Players[s.PlayerId] is var p)
                (s.Played, s.Score) = (true, Math.Min(s.Score + (p.Team == Teams.None ? p.Luck : Teams.Luck(Sim.Players.Select(o => (o.Team, o.Luck)), p.Team)), ushort.MaxValue));
        if (_rounds == _settings.Series) _final = Standings();
    }

    private (string, int)[] Standings() => [.. _seats.Concat(_away).Where(s => s.Played || _rounds == 0).OrderByDescending(s => s.Score).ThenBy(s => s.Order).Take(MatchSim.MaxPlayers).Select(s => (s.Name, s.Score))];

    private SeriesInfo Series => _settings.Series == 0 ? SeriesInfo.None : new(_rounds, _settings.Series, _final ?? Standings());

    /// <param name="user">已驗證的後端帳號。</param>
    /// <param name="leader">和誰坐在同一台電腦前，見 <see cref="Mates"/>；自己來的是 0。</param>
    public void Join(int connection, HelloInfo hello, Guid? user = null, ulong leader = 0)
    {
        if (hello.Version != Wire.Version) { Refuse(connection, RejectReason.WrongVersion); return; }
        if (user is { } who && _removed.Contains(who)) { Refuse(connection, RejectReason.Evicted); return; }
        Seat? seat = hello.Token == 0 ? null : _seats.Find(s => s.Token == hello.Token);
        // 同一個帳號再次進來就取回原座位，一場裡不會有兩個自己
        if (user != null) seat ??= _seats.Find(s => s.UserId == user);
        if (seat != null)
        {
            // 重連：舊連線若還掛著就換掉。從另一台裝置進來的話要說清楚，不然先前那台會自動重連，兩台搶個不停
            int? old = seat.Connection;
            // 先放開，踢掉舊連線時才不會把這個座位也當成離線收走
            seat.Connection = null;
            if (old is { } left && seat.Token == hello.Token) Kick(left);
            else if (old is { } moved)
            {
                // 換到另一台裝置：舊的那台整台離開，坐在那台旁邊的人不會跟到新的裝置
                Refuse(moved, RejectReason.Moved);
                EvictMates(seat.Token);
                seat.Token = NewToken();
            }
            // 同一台重開、沒帶憑證回來，坐在旁邊的人還是跟著他
            else if (seat.Token != hello.Token) Reissue(seat);
            seat.Inputs.Clear();
            (seat.AckSeq, seat.Last, seat.Idle) = (0, Buttons.None, 0);
        }
        else if (!CanJoin) { Refuse(connection, RejectReason.Full); return; }
        // 陌生人配對的房間一人一個位子
        else if (leader != 0 && (config.LengthLocked || !_seats.Exists(s => s.Token == leader && s.Leader == 0 && s.Connection != null) || _seats.Count(s => s.Leader == leader) >= Mates.Most)) { Refuse(connection, RejectReason.Full); return; }
        else
        {
            seat = Return(hello.Token, user);
            if (seat != null)
            {
                // 留著的位子還記著上一局的輸入編號與閒置：新的連線從 1 數起，不清掉的話輸入會被當成舊的丟掉好幾分鐘
                seat.Inputs.Clear();
                (seat.AckSeq, seat.Last, seat.Idle, seat.BusySeconds, seat.BusyAt) = (0, Buttons.None, 0, 0, -1);
                // 離開時可能換了職業或稱號，照這次帶來的
                (seat.Profession, seat.Title, seat.Pal, seat.Dye, seat.Suits) = (hello.Profession, hello.Title, hello.Pal, hello.Dye, hello.Suits);
            }
            else
            {
                // 坐在旁邊的人沒有自己的帳號，名字一律跟著帶他進來的人，不能自己取
                string name = leader != 0 ? _seats.Find(s => s.Token == leader)!.GivenName : hello.Name;
                seat = new() { Name = UniqueName(name), GivenName = name, Token = NewToken(), UserId = user, Order = _joined++ };
                (seat.Profession, seat.Title, seat.Pal, seat.Dye, seat.Suits, seat.Team) = (hello.Profession, hello.Title, hello.Pal, hello.Dye, hello.Suits, Teams.Smaller(_seats.Select(s => s.Team)));
                // 坐在一起的人多半想同一隊，要對打再自己換
                if (leader != 0 && _seats.Find(s => s.Token == leader) is { } his) (seat.Leader, seat.With, seat.Team) = (leader, his.UserId, his.Team);
            }
            int at = _seats.FindIndex(s => s.Order > seat.Order);
            _seats.Insert(at < 0 ? _seats.Count : at, seat);
            if (Sim == null && _seats.Count == 1) _timer = config.LobbyTicks;
            // 對局中加入：接手目前氣運最少的電腦。結算畫面時加入則等下一局
            // 沒有電腦座位可接手，也是等下一局
            // 先觀戰的人斷線又回來，還是觀戰
            if (!seat.Rest && Sim is { Phase: not MatchPhase.Finished } && _settings.Bots && BotToReplace(exclude: seat) is >= 0 and var bot)
            {
                seat.PlayerId = bot;
                PlayerState taken = Sim.Players[seat.PlayerId];
                taken.Name = seat.Name;
                // 用抽的那一局，中途下場就接手抽到的
                if (!Sim.Config.DrawLots) taken.Profession = seat.Profession;
                if (taken.Team != Teams.None) seat.Team = taken.Team;
                // 顏色在開局時就分好了，中途下場的人接手原本的顏色，大家看到的才會一樣
                _cards[seat.PlayerId] = new(seat.Name, taken.Profession, taken.Team, Title: seat.Title, Pal: seat.Pal, Dye: _cards[seat.PlayerId].Dye, Suits: seat.Suits);
            }
        }
        _pending.Remove(connection);
        seat.Connection = connection;
        Send(connection, Wire.Welcome(seat.Token), true);
        Log?.Invoke($"{seat.Name} 加入（{HumanCount} 人）");
        // 新來的人也要看到其他人站在哪裡，即使大家都沒在動
        if (Sim == null) { SendLobby(); _yardStale = true; return; }
        Mark(seat, away: false);
        SendStart(seat);
        _againStale = true;
        foreach (Seat s in _seats)
            if (s != seat && s.Connection is { } c) Send(c, Wire.Roster(_cards), true);
    }

    private static ulong NewToken() => BitConverter.ToUInt64(RandomNumberGenerator.GetBytes(8)) | 1;

    /// <summary>沒有電腦代打時，讓大家看得出這個人是離線才不動。重新進來時，名單由 <see cref="Join"/> 送。</summary>
    private void Mark(Seat seat, bool away)
    {
        if (_settings.Bots || seat.PlayerId < 0) return;
        _cards[seat.PlayerId] = _cards[seat.PlayerId] with { Away = away };
        if (away) Broadcast(Wire.Roster(_cards));
    }

    private int BotToReplace(Seat? exclude = null)
    {
        int[] free = [.. Sim!.Players.Select(p => p.Id).Where(id => !_seats.Exists(s => s != exclude && s.PlayerId == id))];
        return free.Length == 0 ? -1 : free.MinBy(id => Sim.Players[id].Luck);
    }

    private string UniqueName(string name)
    {
        // 預設的名字後面就有數字，直接接上去會像另一個人
        string result = name, gap = name.Length > 0 && char.IsAsciiDigit(name[^1]) ? "-" : "";
        // 剛離開、座位還留著的人也算：系列賽的累計會列出他，重名的話後來的人會把他的分數當成自己的
        for (int n = 2; _seats.Exists(s => s.Name == result) || _away.Exists(s => s.Name == result) || (Sim != null && Array.Exists(_cards, c => c.Name == result)); n++) result = $"{name}{gap}{n}";
        return result;
    }

    private void Refuse(int connection, RejectReason reason)
    {
        // 稍後才踢，讓拒絕原因有時間送到
        Send(connection, Wire.Reject(reason), true);
        _pending[connection] = Math.Min(_pending.GetValueOrDefault(connection, 15), 15);
    }

    public void Tick()
    {
        _ticks++;
        _away.RemoveAll(s => _ticks >= s.KeepUntil);
        foreach (Seat s in _seats) s.Chat.Advance(MatchConfig.Dt);
        foreach (int c in _pending.Keys.ToArray())
            if (--_pending[c] <= 0) { _pending.Remove(c); Kick(c); }

        _lobbyBudget = Math.Min(_lobbyBudget + 1, LobbyBurst * LobbyRefillTicks);
        if (Sim == null) TickLobby();
        else if (Sim.Phase == MatchPhase.Finished)
        {
            if (_againStale) SendAgain();
            // 結算時才進來的人就是在等下一局，跟著一起開始
            if (AgainAll) _seats.ForEach(s => s.Ready = !s.Rest);
            if (--_timer <= 0 || AgainAll) EndMatch();
        }
        else TickMatch();
    }

    /// <summary>打完這場還在線的人都按了「再來一局」，不必等結算時間走完。結算時才進來的人不擋大家。</summary>
    private bool AgainAll => _seats.Exists(s => s.Ready) && _seats.TrueForAll(s => s.Connection == null || s.PlayerId < 0 || s.Ready);

    /// <summary>伺服器要關了，打完這局就沒有下一局。關房由 <see cref="RoomDirectory"/> 負責，這裡只告訴大家。</summary>
    public void LastCall()
    {
        _lastCall = true;
        if (Sim != null) Announce(Sim.Phase == MatchPhase.Finished ? NoMore : "伺服器要更新或重開，打完這一局就會關閉");
    }

    private const string NoMore = "伺服器要更新或重開，這間房等一下就會關閉，不會有下一局";
    private bool _lastCall;

    /// <summary>伺服器對整間房說一句話，顯示在聊天的位置。</summary>
    private void Announce(string text) => Broadcast(Wire.Chatted(new("", ChatLine.Server, text)));

    /// <summary>合併到下一個 tick 才送：好幾個人同時離線時，處理到一半就送會送給已經斷開的連線。</summary>
    private void SendAgain()
    {
        _againStale = false;
        Broadcast(Wire.Again([.. Sim!.Players.Select(p => _seats.Find(s => s.PlayerId == p.Id && s.Connection != null)).Select(s => (s?.Ready, s?.Wins ?? 0))], [.. _ballot.Zip(Votes)], Series));
    }

    /// <summary>每個候選的票數，只算還在線的人；觀戰的人下一局會上場，所以也算。</summary>
    private int[] Votes => [.. _ballot.Select((_, i) => _seats.Count(s => s.Connection != null && s.Vote == i))];

    /// <summary>檢查好的場地在大廳才換上，結算時還要讓重連的人看到原本那張。</summary>
    private void TakeChecked()
    {
        if (_checking is not { IsCompleted: true } done) return;
        _checking = null;
        if (_forNext is { Connection: null }) return;
        if (done is { IsCompletedSuccessfully: true, Result: { } arena }) UseArena(arena);
    }

    private void TickLobby()
    {
        TakeChecked();
        if (_seats.Count == 0)
        {
            // 都走光了，下一批人從頭比
            if (_away.Count == 0) RestartSeries();
            return;
        }
        if (!OnlyHostLeft) _held = 0;
        // 一開始倒數就要重設時間，所以馬上送
        else if (++_held == config.HostWaitTicks) SendLobby();
        // 沒在倒數時繞一圈重來，名單仍每秒送一次
        if (--_timer <= 0 && !Counting) _timer = config.LobbyTicks;
        // 等場地檢查完再開局，但最多等到可以再送一次為止
        if (EnoughPeople && (_checking == null || _ticks >= _arenaAllowedAt) && (_timer <= 0 || Players.All(s => s.Ready))) StartMatch();
        else if (_timer % MatchConfig.TickRate == 0 || _lobbyStale) SendLobby();
        if (Sim == null && _yardStale && _ticks % Yard.SendEvery == 0) SendYard();
    }

    private bool _yardStale;

    /// <summary>有人走動才送；不必每個都送到，下一次就會補上，所以走不可靠的通道。</summary>
    private void SendYard()
    {
        _yardStale = false;
        byte[] packet = Wire.Yard([.. _seats.Where(s => s.Connection != null).Select(s => s.Strolled).OfType<Stroll>()]);
        foreach (Seat s in _seats) if (s.Connection is { } c) Send(c, packet, false);
    }

    /// <summary>每次變動都要送給全房間，所以連續濫改時合併，之後的 tick 再補送最新狀態。</summary>
    private void SendLobby()
    {
        // 準備、離線與換房主都會走到這裡；一開始倒數就給滿時間
        if (Counting && !_counting) _timer = config.LobbyTicks;
        // 倒數開始後不因有人進出而換場地
        if (!_counting) FitMap();
        _counting = Counting;
        _lobbyStale = _lobbyBudget < LobbyRefillTicks;
        if (_lobbyStale) return;
        _lobbyBudget -= LobbyRefillTicks;
        var info = new LobbyInfo([.. _seats.Select(s => new LobbySeat(s.Name, s.Profession, s.Ready, _settings.Teamed ? s.Team : Teams.None, s.Wins, s.Title, s.Rest, s.Dye, s.Pal, s.Suits, s.Id))],
            Counting ? Math.Clamp((_timer + MatchConfig.TickRate - 1) / MatchConfig.TickRate, 1, 255) : 0, _map, config.RoomCode,
            _settings, HostSeat, 0, config.MapIndex != null, _lengthLocked, config.LengthLocked, CanEvict, config.CanOpen, _arena?.Code ?? "", Series);
        for (int i = 0; i < _seats.Count; i++)
            if (_seats[i].Connection is { } c) Send(c, Wire.Lobby(info with { LocalSeat = i }), true);
    }

    /// <summary>輪替時，公布的場地不適合現在的人數就換到下一張適合的。</summary>
    private void FitMap()
    {
        int players = HeadCount();
        if (_settings.MapIndex == null && (_map < 0 || !Maps.Suits(Maps.All[_map], players))) _map = _order.Next(_map, players);
    }

    /// <summary>照現在的座位與設定，下一局含電腦會有幾人。</summary>
    private int HeadCount()
    {
        int people = Players.Count();
        if (!_settings.Bots) return people;
        int total = Math.Clamp(Math.Max(_settings.FillTo, people), 1, MatchSim.MaxPlayers);
        return _settings.Teamed ? Teams.Total([.. Players.Select(s => s.Team)], total) : total;
    }

    private void StartMatch()
    {
        // 總成績留到大家看完，再開局才是新的一輪
        if (_rounds >= _settings.Series) RestartSeries();
        int total = HeadCount();
        Seat[] players = [.. Players];
        List<PlayerCard> cards = [.. players.Select(s => new PlayerCard(s.Name, s.Profession, _settings.Teamed ? s.Team : Teams.None, Title: s.Title, Pal: s.Pal, Dye: s.Dye, Suits: s.Suits))];
        foreach (string bot in BotTrait.Cast.Select(b => b.Name).Where(b => !_seats.Exists(s => s.Name == b)).Take(total - cards.Count))
        {
            int team = _settings.Teamed ? Teams.Smaller(cards.Select(c => c.Team)) : Teams.None;
            cards.Add(new(bot, default, team, Pal: Pals.OfBot(bot)));
        }
        MatchConfig match = _lengthLocked ? config.Match : config.Match with { MatchTicks = _settings.MatchSeconds * MatchConfig.TickRate };
        _twist = _twists.Next(_settings.Twist);
        match = _twist.Apply(match);
        Profession[] cast = Professions.Cast([.. players.Select(s => s.Profession)], [.. cards.Select(c => c.Team)], _castRng, match.DrawLots);
        _cards = [.. cards.Select((c, i) => c with { Profession = cast[i] })];
        (_aloneTicks, _cutShort) = (0, false);
        NavGraph? nav = _arena?.Nav;
        if (nav == null && !_navs.TryGetValue(_map, out nav)) _navs[_map] = nav = new(Maps.All[_map]);
        _endsAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + (match.CountdownTicks + match.MatchTicks) / MatchConfig.TickRate;
        Sim = new(Place, [.. _cards.Select(c => c.Name)], _rng.NextULong(), match, [.. _cards.Select(c => c.Profession)], [.. _cards.Select(c => c.Team)]);
        _puppeteer = new(nav, _puppetRng.NextULong());
        _bots = [.. Enumerable.Range(0, total).Select(i => new BotBrain(i, nav, _rng.NextULong(), _settings.BotLevel, i < players.Length ? null : BotTrait.Of(_cards[i].Name)))];
        foreach (Seat s in _seats)
        {
            // 打完回到等待室，大家從頭站好
            (s.Ready, s.Strolled) = (false, null);
            (s.PlayerId, s.AckSeq, s.Last, s.BusySeconds, s.BusyAt, s.Idle) = (Array.IndexOf(players, s), 0, Buttons.None, 0, -1, 0);
            s.Inputs.Clear();
        }
        // 觀戰的人要跟著下場的人，所以等大家都排好才送
        foreach (Seat s in _seats) SendStart(s);
        Log?.Invoke($"開局：{players.Length} 名玩家、{total - players.Length} 名電腦，地圖 {Place.Name}");
    }

    private void SendStart(Seat s)
    {
        if (s.Connection is not { } c) return;
        if (s.PlayerId >= 0) { Send(c, Wire.MatchStart(new(s.PlayerId, _map, _cards, Arena: _arena?.Code ?? "", Twist: _twist)), true); return; }
        // 晚到的人跟著在場最久的人觀戰；已經在結算就等回大廳
        if (Sim!.Phase == MatchPhase.Finished) return;
        Follow(s, _seats.Find(p => p is { PlayerId: >= 0, Connection: not null })?.PlayerId ?? 0);
    }

    private void Follow(Seat s, int player)
    {
        if (s.Connection is not { } c) return;
        s.Watches = player;
        Send(c, Wire.MatchStart(new(s.Watches, _map, _cards, Watching: true, Arena: _arena?.Code ?? "", Twist: _twist)), true);
    }

    private void TickMatch()
    {
        var inputs = new Buttons[_cards.Length];
        for (int i = 0; i < inputs.Length; i++)
        {
            Seat? seat = _seats.Find(s => s.PlayerId == i);
            if (seat?.Connection == null) { inputs[i] = _settings.Bots ? _bots[i].Think(Sim!) : Buttons.None; continue; }
            Buttons before = seat.Last;
            inputs[i] = Attended(seat) ?? _bots[i].Think(Sim!);
            int second = Sim!.Tick / MatchConfig.TickRate;
            if (seat.Last != before && second != seat.BusyAt) (seat.BusySeconds, seat.BusyAt) = (seat.BusySeconds + 1, second);
        }
        // 只剩一方在場就沒得打了，不讓他對著不會動的角色耗到時間結束
        if (!_settings.Bots && Sim!.Phase == MatchPhase.Playing)
        {
            _aloneTicks = Sides(_seats.Where(s => s is { PlayerId: >= 0, Connection: not null })) < 2 ? _aloneTicks + 1 : 0;
            if (_aloneTicks == config.AloneTicks && Sim.TicksLeft > config.CutShortTicks) { Sim.CutShort(config.CutShortTicks); _cutShort = true; }
        }
        _puppeteer!.Drive(Sim!);
        Sim!.Step(inputs);

        SendSnapshots(reliable: false);
        if (Sim.Events.Count > 0) SendEvents();
        // 斷線的人由電腦代打，但不替他說話
        if (_settings.Bots && _botShouts.React(Sim.Events, id => !_seats.Exists(s => s.PlayerId == id)) is { } shout) SendShout(shout);
        if (Sim.Phase != MatchPhase.Finished) return;
        if (_lastCall) Announce(NoMore);

        _timer = config.ResultTicks;
        // 對手跑光才贏的不算，系列賽也重打這局
        if (!_cutShort) ScoreSeries();
        if (!_cutShort) foreach (int id in Teams.Winners(Sim.Players)) if (_seats.Find(s => s.PlayerId == id) is { Wins: < byte.MaxValue } s) s.Wins++;
        // 結束畫面不能依賴會掉的封包
        SendSnapshots(reliable: true);
        _ballot = _settings.MapIndex == null && _arena == null ? Ballot.Draw(_map, _order.Next(_map, HeadCount()), HeadCount(), _ballotRng) : [];
        foreach (Seat s in _seats) s.Vote = -1;
        _againStale = true;
        Log?.Invoke("終局：" + string.Join("、", Sim.Ranking().Select(r => $"{r.Rank}.{r.Name} {r.Luck}")));
        string[] why = [.. Oddities()];
        MatchEnded?.Invoke(new(Guid.NewGuid(), _arena != null ? MatchReport.OwnArena : _map, Sim.Config.MatchTicks / MatchConfig.TickRate, why.Length > 0, [.. Sim.Ranking().Select(Report)]) { Why = why, Series = _cutShort ? null : Decided(Series) });
    }

    /// <summary>這一局哪裡和一般的不同；有任何一項就不能和其他場比較，不列入戰績。</summary>
    private IEnumerable<string> Oddities()
    {
        if (_settings.Teamed) yield return "分隊";
        if (_twist != Twist.None) yield return Twists.All[(int)_twist].Name;
        if (_arena != null) yield return "自己畫的場地";
        if (Sim!.Config.MatchTicks != config.Match.MatchTicks) yield return "改過時間";
        if (_cards.Length < MatchSim.MinPlayers) yield return $"不到 {MatchSim.MinPlayers} 人";
        if (_cutShort) yield return "對手都離開了";
    }

    /// <summary>總冠軍出來了而且真的贏過人才值得說，標準和稱號一樣。</summary>
    private static SeriesResult? Decided(SeriesInfo s) =>
        s.Champions is { Length: > 0 } top && s.Crowns(top[0]) ? new(s.Games, [.. s.Standings.Select(p => new SeriesScore(p.Name, p.Score))]) : null;

    private ReportedPlayer Report(RankEntry r)
    {
        PlayerState p = Sim!.Players[r.PlayerId];
        Seat? seat = _seats.Find(s => s.PlayerId == r.PlayerId);
        return new(seat?.UserId, r.Name, (int)p.Profession, r.Luck, r.Rank, p.HitsLanded, p.HitsTaken, seat is { Connection: null },
            seat != null && seat.BusySeconds * IdleShare < Sim.Config.MatchTicks / MatchConfig.TickRate) { Team = p.Team, With = seat?.With };
    }

    /// <summary>每人一份：算命師看得到別人看不到的東西，不能共用同一個封包。</summary>
    private void SendSnapshots(bool reliable)
    {
        foreach (Seat s in _seats)
        {
            int id = s.PlayerId >= 0 ? s.PlayerId : s.Watches;
            if (id >= 0 && s.Connection is { } c)
                Send(c, Wire.Snapshot(MatchSnapshot.Capture(Sim!, id), s.AckSeq, Sim!.Players[id].Motion, s.PlayerId < 0 || Covered(s)), reliable);
        }
    }

    /// <summary>夜黑風高時每人只收看得到的事件，見 <see cref="Night.Shows"/>；其他玩法大家收一樣的。</summary>
    private void SendEvents()
    {
        if (Sim!.Config.Sight <= 0)
        {
            foreach (GameEvent[] chunk in Sim.Events.Chunk(200)) Broadcast(Wire.Events(Sim.Tick, chunk));
            return;
        }
        foreach (Seat s in _seats)
        {
            if (s.Connection is not { } c) continue;
            int id = s.PlayerId >= 0 ? s.PlayerId : s.Watches;
            GameEvent[] seen = [.. Sim.Events.Where(e => Night.Shows(Sim, id, e))];
            foreach (GameEvent[] chunk in seen.Chunk(200)) Send(c, Wire.Events(Sim.Tick, chunk), true);
        }
    }

    private bool Covered(Seat s) => _settings.Bots && s.Idle >= config.IdleTicks;

    /// <summary>
    /// 本人這一格的輸入；掛機中為 null。只看按鍵有沒有變化，所以一直按住同一方向也算掛機：
    /// 地圖有邊界，二十秒內真的在玩一定會轉向、跳或放爆竹，按住不變的多半是東西壓著鍵盤或類比卡住。
    /// 誤判的代價也很小，放開或按下任何鍵就立刻還手。
    /// </summary>
    private Buttons? Attended(Seat s)
    {
        bool covered = Covered(s);
        Buttons before = s.Last;
        // 代打時照常消化輸入，還手才不會多一段排隊的延遲
        if (Sim!.Phase == MatchPhase.Playing) s.Idle++;
        Buttons input = NextInput(s, out Buttons fresh);
        if (Covered(s)) return null;
        // 電腦上一格若正好按著同一個鍵，本人這一下會被當成還沒放開而失效，所以換回本人之前的按鍵
        if (covered) Sim.Players[s.PlayerId].Motion.Prev = before;
        // 放開又按下的鍵，上一格套用的可能還按著（合併時留下的），不清掉就看不出這是新的一下
        Sim.Players[s.PlayerId].Motion.Prev &= ~fresh;
        return input;
    }

    /// <summary>
    /// 每 tick 只套用一格輸入，所以灌封包不會變快。沒收到就沿用上一格；
    /// 積太多時把舊的合併掉，按下的瞬間（跳、放爆竹）不會遺失。
    /// 掉包或抖動會讓佇列變長當緩衝，網路恢復後一格一格收回，否則延遲會留到終局。
    /// </summary>
    /// <param name="fresh">這幾格裡新按下的跳、爆竹與技能。上一格套用的可能是合併過的，還帶著已經放開的鍵。</param>
    private static Buttons NextInput(Seat s, out Buttons fresh)
    {
        fresh = Buttons.None;
        if (s.Inputs.Count == 0) { s.Spare = 0; return s.Last; }
        Buttons merged = Buttons.None;
        int keep = MaxQueuedInputs;
        if (s.Spare >= SpareTicks) (keep, s.Spare) = (Math.Min(keep, Math.Max(s.Inputs.Count - 2, 0)), 0);
        do
        {
            (uint seq, Buttons b) = s.Inputs.First();
            s.Inputs.Remove(seq);
            s.AckSeq = seq;
            Buttons prev = s.Last;
            if (b != prev) s.Idle = 0;
            s.Last = b;
            merged |= b & (Buttons.Jump | Buttons.Bomb | Buttons.Skill);
            fresh |= b & ~prev & (Buttons.Jump | Buttons.Bomb | Buttons.Skill);
            // 向上和爆竹同時按才是拋，合併時要一起留下，否則會變成放在腳邊
            if (b.HasFlag(Buttons.Bomb)) merged |= b & Buttons.Up;
            // 按下跳躍的那一格若同時按著下，才是穿下平台；已按住跳躍後才按下不能變成穿下。
            // 合併了兩下跳時以後一下為準，後一下單純跳就不穿下
            if (b.HasFlag(Buttons.Jump) && !prev.HasFlag(Buttons.Jump)) merged = merged & ~Buttons.Down | b & Buttons.Down;
        }
        while (s.Inputs.Count > keep);
        s.Spare = s.Inputs.Count > 0 ? s.Spare + 1 : 0;
        return s.Last | merged;
    }

    private void EndMatch()
    {
        Sim = null;
        foreach (Seat s in _seats.Where(s => s.Connection == null).ToArray()) SetAside(s);
        // 結算時按過「再來一局」的人維持準備
        foreach (Seat s in _seats) s.PlayerId = s.Watches = -1;
        if (_settings is { Teamed: true, Redeal: true }) DealSides();
        _map = _settings.MapIndex ?? (Ballot.Winner(Votes) is { } chosen ? _ballot[chosen] : _order.Next(_map, HeadCount()));
        // 結算時人數變了，選中的可能不再適合就換掉。開打前的倒數還算著，SendLobby 不會替我們換
        FitMap();
        _timer = config.LobbyTicks;
        // 房主剛打完一整局，不是沒動靜；上一局因為等他太久才開的，這一局也從頭等
        _held = 0;
        TakeChecked();
        SendLobby();
    }

    /// <param name="except">喊話的人自己已經先顯示了，不必再送。</param>
    private void SendShout(Shout shout, Seat? except = null)
    {
        byte[] packet = Wire.Said(shout);
        foreach (Seat s in _seats) if (s != except && s.Connection is { } c) Send(c, packet, true);
    }

    private void Broadcast(byte[] packet)
    {
        foreach (Seat s in _seats) if (s.Connection is { } c) Send(c, packet, true);
    }
}
