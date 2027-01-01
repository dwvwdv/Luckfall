namespace Luckfall.Shared;

public enum NetState { Joining, Lobby, Playing, Rejected }

/// <summary>
/// 連線端邏輯：自己的角色與剛放的爆竹立刻預測、收到權威狀態後修正；其他東西稍微延後播放並內插。
/// 同樣不碰傳輸層。
/// </summary>
public sealed class NetClient(string name, ulong token = 0, Profession profession = Profession.Commoner, string room = "", string ticket = "", int title = 0, int pal = 0, int dye = 0, int suits = 0)
{
    /// <summary>比畫面舊這麼多的事件不再播放，只留和自己有關的，見 <see cref="Mine"/>。</summary>
    private const int StaleEventTicks = MatchConfig.TickRate;
    /// <summary>播放緩衝的上限（tick）、縮回速度，以及平時多留的一點餘裕。</summary>
    private const double MaxPlaybackDelay = 6, DelayDecay = .005, PlaybackMargin = .5;
    private const int HistoryTicks = 64, LateTicks = 8;
    private const int MaxPending = 90;
    /// <summary>
    /// 畫面位置每 tick 收回四分之一的誤差，但不超過這個距離（像素），大誤差才不會變成瞬移。
    /// 被炸後的僵直期間玩家本來就動不了，收得慢一點，看起來像被炸飛；其他時候要盡快回到真正的位置。
    /// </summary>
    private const float StunnedCorrection = 10, MaxCorrection = 16;
    /// <summary>誤差超過這個距離就不收斂了，例如斷訊很久之後。250 ms 來回加上抖動時，被炸的誤差最多約 150。</summary>
    private const float SnapDistance = 240;
    /// <summary>伺服器上的角色一個 tick 不可能走得比這更遠（最快是大鼓加翻滾，約 20）；超過就是傳送之類真正的跳躍。</summary>
    private const float MaxTravel = 24;

    private readonly List<(uint Seq, Buttons Input, double SentAt)> _unacked = [];
    private readonly List<SnapshotPacket> _buffer = [];
    private readonly Queue<(int Tick, GameEvent[] Events)> _eventQueue = [];
    private readonly List<GameEvent> _events = [];
    private uint _seq;
    private int _steps;
    private double _playhead, _lag;
    private double? _roundTrip;
    /// <summary>最近 64 個 tick 的快照有沒有收到，最低位是最新的一份。</summary>
    private ulong _received;
    private MotionState _predicted;
    /// <summary>最近一份快照裡自己的位置與 tick。</summary>
    private (Vec2 Pos, int Tick) _confirmed;
    /// <summary>畫面位置減去預測位置。只影響顯示，不會回到預測裡。</summary>
    private Vec2 _error;
    /// <summary>伺服器最後確認的那一格按鍵。</summary>
    private Buttons _ackedInput;
    /// <summary>上次推進之後，自己的角色在「預測」與「代打」之間切換過。</summary>
    private bool _switched;
    private PlayerCard[] _cards = [];
    /// <summary>這個人戴著的稱號，沒戴是空字串。</summary>
    public string TitleOf(int id) => id < _cards.Length ? Titles.Worn[_cards[id].Title] : "";
    /// <summary>這個人帶著的跟班，見 <see cref="Pals.Names"/>；沒帶是 0。</summary>
    public int PalOf(int id) => id < _cards.Length ? _cards[id].Pal : 0;
    /// <summary>這個人想要的顏色，0 是都可以；實際的顏色由畫面分配，撞色時編號小的先拿。</summary>
    public int DyeOf(int id) => id < _cards.Length ? _cards[id].Dye : 0;
    /// <summary>每個人要穿名家裝的職業，見 <see cref="PlayerCard.Suits"/>。</summary>
    public IEnumerable<int> Suits => _cards.Select(c => c.Suits);
    /// <summary>這一局的特別玩法。</summary>
    public Twist Twist { get; private set; }
    private readonly BombPrediction _bombs = new();
    private ShoutBox _shouts = new();
    private (bool? Ready, int Wins)[] _again = [];
    /// <summary>結算時可以投的下一張場地與目前票數；沒有投票時是空的。</summary>
    public IReadOnlyList<(int Map, int Votes)> NextMaps { get; private set; } = [];

    public required Action<byte[], bool> Send { private get; init; }
    /// <summary>毫秒時鐘，只用來估計延遲。沒給就以步數換算，準度是一個 tick。</summary>
    public Func<double>? Clock { private get; init; }

    public NetState State { get; private set; } = NetState.Joining;
    public RejectReason Rejection { get; private set; }
    public ulong Token { get; private set; } = token;
    public LobbyInfo? Lobby { get; private set; }
    public int LocalId { get; private set; }
    public ArenaMap Map { get; private set; } = Maps.All[0];
    /// <summary>伺服器最後告知的地形：<see cref="Map"/> 加上木匠改過的地方。預測自己的移動與爆竹時用。</summary>
    private ArenaMap _ground = Maps.All[0];
    /// <summary>第一份快照到達前為 null。</summary>
    public MatchSnapshot? Current { get; private set; }
    public IReadOnlyList<GameEvent> Events => _events;
    /// <summary>這一步新出現的喊話，包含自己的。</summary>
    public IReadOnlyList<Shout> Said => _shouts.Current;
    /// <summary>
    /// 太久沒操作，自己的角色正由電腦代打。這時不預測，和其他人一樣內插播放；
    /// 本機按鍵一有變化就立刻恢復預測，不等伺服器確認。
    /// </summary>
    public bool Covered { get; private set; }
    /// <summary>沒有下場，正跟著 <see cref="LocalId"/> 觀戰；等同一直由別人操作，不送輸入也不能喊話。</summary>
    public bool Watching { get; private set; }
    /// <summary>結算時這個角色要不要再來一局：true 已準備，false 還沒按，null 是電腦、不在線或還沒結算。</summary>
    public bool? WantsAgain(int playerId) => playerId < _again.Length ? _again[playerId].Ready : null;
    /// <summary>結算時這個角色在這間房贏過幾局，包含剛打完的這局。</summary>
    /// <summary>晚到也要播的事件：和自己有關的，或終局。</summary>
    private bool Mine(GameEvent e) => e.Kind == EventKind.MatchEnded || e.PlayerId == LocalId || e.OtherId == LocalId;

    public int Wins(int playerId) => playerId < _again.Length ? _again[playerId].Wins : 0;
    /// <summary>結算時的系列賽成績，包含剛打完的這局。</summary>
    public SeriesInfo Series { get; private set; } = SeriesInfo.None;
    /// <summary>在大廳或對局中，伺服器至少每秒會送一次東西；結算時和等下一局時不會。</summary>
    public bool ExpectsPackets => State == NetState.Lobby || State == NetState.Playing && (_buffer.Count == 0 || _buffer[^1].State.Phase != MatchPhase.Finished);
    /// <summary>每次開局加一，畫面據此重建。</summary>
    public int MatchNumber { get; private set; }
    /// <summary>最近一次預測與伺服器的差距（像素），供診斷。</summary>
    public float LastCorrection { get; private set; }
    /// <summary>這一局先畫出來的爆竹數，以及其中伺服器沒有接受、已經收掉的，供診斷。</summary>
    public (int Shown, int Refused) PredictedBombs => (_bombs.Shown, _bombs.Refused);
    public int PendingInputs => _unacked.Count;
    /// <summary>其他東西正播放到哪個 tick（含小數），供診斷。</summary>
    public double PlaybackTick => _playhead;
    /// <summary>自己的角色預測到比其他東西早幾個 tick。間歇泉照自己的時間畫，才會在看到噴發的同時被沖起來。</summary>
    public double Lead => Covered || Watching || _buffer.Count == 0 || _buffer[^1].State.Phase != MatchPhase.Playing ? 0 : Math.Max(0, BombPrediction.Expected(_buffer[^1], _seq) - _playhead);
    /// <summary>
    /// 按下按鍵到收到伺服器確認的平均毫秒數，含伺服器端的排隊；還沒有樣本時為 null。
    /// 完全斷訊時不會有新樣本，改回報已經等了多久。
    /// </summary>
    public double? RoundTripMs => _roundTrip is { } average && _unacked.Count > 0 && Now - _unacked[0].SentAt is var waited && waited > average + 500 ? waited : _roundTrip;
    /// <summary>最近約兩秒沒收到的快照比例。最新幾份可能只是遲到，不列入。</summary>
    public double SnapshotLoss => (HistoryTicks - LateTicks - System.Numerics.BitOperations.PopCount(_received >> LateTicks)) / (double)(HistoryTicks - LateTicks);

    private double Now => Clock?.Invoke() ?? _steps * 1000.0 / MatchConfig.TickRate;

    public void Connected() => Send(Wire.Hello(name, Token, profession, room, ticket, title, pal, dye, suits), true);
    public void Pick(Profession p) => Send(Wire.Pick(p), true);
    public void SetReady(bool ready) => Send(Wire.Ready(ready), true);

    /// <summary>結算時投給 <see cref="NextMaps"/> 裡的第幾張，可以改投。</summary>
    /// <summary>在大廳換裝扮。斷線後重連也送新的。</summary>
    public void Dress(int newTitle, int newPal, int newDye, int newSuits)
    {
        (title, pal, dye, suits) = (newTitle, newPal, newDye, newSuits);
        Send(Wire.Attire(title, pal, dye, suits), true);
    }
    /// <summary>房主在大廳有動滑鼠或按鍵，讓伺服器知道人還在。重送一次裝扮，內容相同時伺服器不會廣播。</summary>
    public void Stir() => Send(Wire.Attire(title, pal, dye, suits), true);

    /// <summary>等待室裡其他人最後的樣子，伺服器轉來的；裡面也有自己的，畫自己時用本機算的就好。</summary>
    public IReadOnlyList<Stroll> Yard { get; private set; } = [];

    /// <summary>告訴大家自己在等待室走到哪裡。漏掉也沒關係，下一次會帶最新的。</summary>
    public void Stroll(Stroll s)
    {
        if (State == NetState.Lobby) Send(Wire.Stroll(s), false);
    }
    public void Rest(bool rest) => Send(Wire.Rest(rest), true);
    public void Vote(int choice) => Send(Wire.Vote(choice), true);

    /// <summary>分隊對戰時換到另一隊。</summary>
    public void PickSide(int team) => Send(Wire.Side(team), true);

    /// <summary>把大家重新抽成兩隊。只有房主的會被接受。</summary>
    public void DealSides() => Send(Wire.Deal(), true);

    /// <summary>請某人離開房間，以大廳名單上的名字指定。只有房主的會被接受。</summary>
    public void Evict(string seatName) => Send(Wire.Evict(seatName), true);

    /// <summary>只有房主的會被接受。</summary>
    public void SetRoom(RoomSettings settings) => Send(Wire.Room(settings), true);

    /// <summary>
    /// 房間改用自己做的場地，空字串表示不用了。只有能請人離開的房主會被接受；
    /// 伺服器檢查過才會出現在 <see cref="LobbyInfo.Arena"/>，不合格就維持原樣，所以送之前先用 <see cref="ArenaCheck"/> 看過。
    /// </summary>
    public void SetArena(string code) => Send(Wire.Arena(code), true);

    /// <summary>喊一句。太快的不會送出；自己的下一步就看得到。</summary>
    public void Say(int line)
    {
        if (State == NetState.Playing && !Watching && Current is { Phase: not MatchPhase.Finished } && _shouts.TrySay(LocalId, line)) Send(Wire.Say(line), true);
    }

    private readonly Queue<ChatLine> _chat = [];

    /// <summary>打字聊天。自己的話也等伺服器轉送回來才出現，大家看到的順序才會一樣。</summary>
    public void Chat(string text)
    {
        if (State is NetState.Lobby or NetState.Playing && Shared.Chat.Clean(text) is { Length: > 0 } clean) Send(Wire.Chat(clean), true);
    }

    /// <summary>取走還沒看過的話。</summary>
    public IEnumerable<ChatLine> TakeChat() { while (_chat.TryDequeue(out ChatLine line)) yield return line; }

    public void Receive(byte[] packet)
    {
        var (kind, r) = Wire.Open(packet);
        using var _ = r;
        switch (kind)
        {
            case MessageKind.Welcome: Token = r.ReadUInt64(); break;
            case MessageKind.Reject: (State, Rejection) = (NetState.Rejected, (RejectReason)r.ReadByte()); break;
            case MessageKind.Lobby: (State, Lobby) = (NetState.Lobby, Wire.ReadLobby(r)); break;
            case MessageKind.Yard when State == NetState.Lobby: Yard = Wire.ReadYard(r); break;
            case MessageKind.MatchStart: Begin(Wire.ReadMatchStart(r)); break;
            case MessageKind.Roster when State == NetState.Playing:
                PlayerCard[] cards = Wire.ReadRoster(r);
                if (cards.Length == _cards.Length) _cards = cards;
                break;
            case MessageKind.Snapshot when State == NetState.Playing: Accept(Wire.ReadSnapshot(r, _cards)); break;
            case MessageKind.Events when State == NetState.Playing: _eventQueue.Enqueue(Wire.ReadEvents(r)); break;
            case MessageKind.Said when State == NetState.Playing:
                Shout shout = Wire.ReadSaid(r);
                if (shout.PlayerId < _cards.Length) _shouts.Add(shout);
                break;
            case MessageKind.Chatted:
                ChatLine chat = Wire.ReadChatted(r);
                if (chat.Text != "" && _chat.Count < 64) _chat.Enqueue(chat);
                break;
            case MessageKind.Again when State == NetState.Playing: (_again, NextMaps, Series) = Wire.ReadAgain(r); break;
        }
    }

    private void Begin(MatchStartInfo info)
    {
        Yard = [];
        (LocalId, Map, _cards, Watching) = (info.LocalId, info.BuildMap(), info.Cards, info.Watching);
        _ground = Map;
        _unacked.Clear();
        _buffer.Clear();
        _eventQueue.Clear();
        _events.Clear();
        _shouts = new();
        (_seq, _error, Current, _roundTrip, _received) = (0, Vec2.Zero, null, null, ulong.MaxValue);
        _bombs.Reset(LocalId, Twist = info.Twist);
        (_ackedInput, _switched, Covered) = (Buttons.None, false, false);
        (_again, NextMaps, Series) = ([], [], SeriesInfo.None);
        MatchNumber++;
        State = NetState.Playing;
    }

    private void Accept(SnapshotPacket packet)
    {
        int at = _buffer.FindLastIndex(b => b.State.Tick <= packet.State.Tick);
        if (at >= 0 && _buffer[at].State.Tick == packet.State.Tick) return;
        bool newest = at == _buffer.Count - 1;
        // 位移量超過 63 時 C# 會取餘數，所以隔太遠要自己歸零
        if (_buffer.Count == 0) (_playhead, _lag, _predicted, _confirmed) = (packet.State.Tick, _steps - packet.State.Tick, packet.Own, (packet.Own.Pos, packet.State.Tick));
        else if (packet.State.Tick - _buffer[^1].State.Tick is > 0 and var ahead) _received = (ahead < HistoryTicks ? _received << ahead : 0) | 1;
        else if (_buffer[^1].State.Tick - packet.State.Tick is < HistoryTicks and var late) _received |= 1ul << late;
        _buffer.Insert(at + 1, packet);
        if (!newest) return;
        _ground = packet.State.Ground(Map);
        Reconcile(packet);
        _bombs.Confirm(packet);
    }

    /// <summary>從伺服器確認的狀態出發，把還沒被確認的輸入重跑一遍。</summary>
    private void Reconcile(SnapshotPacket packet)
    {
        Vec2 before = _predicted.Pos;
        int acked = _unacked.FindIndex(u => u.Seq == packet.AckSeq);
        if (acked >= 0)
        {
            double sample = Now - _unacked[acked].SentAt;
            _roundTrip = _roundTrip is { } average ? average + (sample - average) * .05 : sample;
        }
        foreach (var u in _unacked) if (u.Seq <= packet.AckSeq) _ackedInput = u.Input;
        _unacked.RemoveAll(u => u.Seq <= packet.AckSeq);
        bool wasCovered = Covered;
        Replay(packet);
        // 代打時不看預測；切換那一刻的差距由 Step 處理
        Vec2 jump = wasCovered || Covered ? Vec2.Zero : before - _predicted.Pos;
        LastCorrection = jump.Length;
        // 看伺服器上的位置是不是連續的，才分得出「被炸飛但晚知道」與「真的被搬走」，兩者的誤差可以一樣大
        bool moved = packet.Own.Pos.DistanceTo(_confirmed.Pos) > MaxTravel * (packet.State.Tick - _confirmed.Tick);
        _confirmed = (packet.Own.Pos, packet.State.Tick);
        _error += jump;
        if (moved || _error.Length > SnapDistance) _error = Vec2.Zero;
    }

    /// <summary>
    /// 伺服器正在代打時，會在收到第一個有變化的輸入那一格還手，所以只重跑從那一格開始的輸入；
    /// 還沒有變化就完全照伺服器的狀態。
    /// </summary>
    private void Replay(SnapshotPacket packet)
    {
        _predicted = packet.Own;
        bool playing = packet.State.Phase == MatchPhase.Playing;
        int from = packet.Covered ? _unacked.FindIndex(u => u.Input != _ackedInput) : 0;
        bool covered = packet.Covered && (from < 0 || !playing);
        _switched |= covered != Covered;
        Covered = covered;
        if (covered || !playing) return;
        // 和伺服器還手時的處理一致，第一下按鍵才不會被當成電腦按著的那一個
        if (packet.Covered) _predicted.Prev = _ackedInput;
        foreach (var (seq, input, _) in _unacked.Skip(from)) PlayerMotion.Step(ref _predicted, input, _ground, BombPrediction.Expected(packet, seq));
    }

    private Buttons _lastKeys;

    /// <summary>觀戰時按左右換人看。伺服器會重送一次開局訊息，畫面跟著重開。</summary>
    private void SwitchView(Buttons pressed)
    {
        int step = pressed.HasFlag(Buttons.Right) ? 1 : pressed.HasFlag(Buttons.Left) ? -1 : 0;
        if (step != 0) Send(Wire.Watch((LocalId + step + _cards.Length) % _cards.Length), true);
    }

    private void ShrinkError()
    {
        float limit = _predicted.Stun > 0 ? StunnedCorrection : MaxCorrection, length = _error.Length;
        _error *= length * .25f <= limit ? .75f : 1 - limit / length;
    }

    /// <summary>以固定 30Hz 呼叫。</summary>
    public void Step(Buttons input)
    {
        _events.Clear();
        if (State != NetState.Playing || _buffer.Count == 0) return;

        _steps++;
        _shouts.Step();
        MatchPhase phase = _buffer[^1].State.Phase;
        Buttons pressed = input & ~_lastKeys;
        _lastKeys = input;
        if (phase == MatchPhase.Playing && !Watching)
        {
            _unacked.Add((++_seq, input, Now));
            if (_unacked.Count > MaxPending) _unacked.RemoveAt(0);
            // 代打中的第一下按鍵要和本人先前的按鍵比，不是和電腦按著的比
            bool bomb = input.HasFlag(Buttons.Bomb) && !(Covered ? _ackedInput : _predicted.Prev).HasFlag(Buttons.Bomb);
            bool stunned = _predicted.Stun > 0;
            if (Covered) Replay(_buffer[^1]);
            else PlayerMotion.Step(ref _predicted, input, _ground, BombPrediction.Expected(_buffer[^1], _seq));
            if (!Covered) _bombs.Step(_seq, input, bomb, stunned, _predicted, _error, _buffer[^1], _ground);
            Send(Wire.Input(_seq, [.. _unacked.TakeLast(Wire.InputRedundancy).Select(u => u.Input)]), false);
        }

        // 最新快照的「年齡」同時反映抖動與掉包。緩衝取近期最老的年齡：變差立刻加，變好慢慢縮。
        // 縮的速度與多餘量的平方成正比，偶發的一次大卡頓才不會讓畫面落後好幾秒
        int newest = _buffer[^1].State.Tick;
        double age = _steps - newest;
        double spare = Math.Clamp(_lag - age, 0, MaxPlaybackDelay);
        _lag = age + spare - spare * spare * DelayDecay;
        double drift = _steps - _lag - PlaybackMargin - (_playhead + 1);
        _playhead = Math.Min(newest, phase == MatchPhase.Finished ? _playhead + 1
            : Math.Abs(drift) > 30 ? _playhead + 1 + drift
            : _playhead + Math.Clamp(1 + drift * .1, .5, 2));
        while (_buffer.Count > 2 && _buffer[1].State.Tick <= _playhead) _buffer.RemoveAt(0);

        MatchSnapshot shown = Blend(_buffer[0].State, _buffer.Count > 1 ? _buffer[1].State : _buffer[0].State, _playhead);
        if (_switched && Current is { } last)
        {
            // 從剛才畫面上的位置滑過去，換手時才不會跳一下
            _error = last.Players[LocalId].Pos - (Covered ? shown.Players[LocalId].Pos : _predicted.Pos);
            if (_error.Length > SnapDistance) _error = Vec2.Zero;
        }
        _switched = false;
        ShrinkError();
        // 終局後也沿用，否則結束那一刻會從預測位置跳回伺服器位置
        if (Covered) shown.Players[LocalId] = shown.Players[LocalId] with { Pos = shown.Players[LocalId].Pos + _error };
        else if (shown.Phase != MatchPhase.Countdown)
            shown.Players[LocalId] = shown.Players[LocalId] with
            {
                Pos = _predicted.Pos + _error, Vel = _predicted.Vel, Facing = _predicted.Facing, OnGround = _predicted.OnGround, Rolling = _predicted.Roll > 0,
            };
        _bombs.Apply(shown, _playhead);
        Current = shown;
        shown.SkillCooldown = _predicted.SkillCooldown;
        while (_eventQueue.TryPeek(out var e) && e.Tick <= _playhead + .5)
        {
            _eventQueue.Dequeue();
            // 停住很久再恢復時，積下來的爆炸不要全部同時播出來。手機網路掉包時事件重送也可能晚到一兩秒，
            // 這時別人的爆炸晚了就算了，自己被炸、炸到人或終局還是要有
            if (e.Tick >= _playhead - StaleEventTicks) _events.AddRange(e.Events);
            else _events.AddRange(e.Events.Where(Mine));
        }
        if (Watching && phase != MatchPhase.Finished) SwitchView(pressed);
    }

    /// <summary>身體一個 tick 最多移動多遠（像素），取鼓彈起再加一點餘裕。</summary>
    public const float MaxStride = 20;

    private static MatchSnapshot Blend(MatchSnapshot a, MatchSnapshot b, double at)
    {
        float t = b.Tick == a.Tick ? 0 : (float)Math.Clamp((at - a.Tick) / (b.Tick - a.Tick), 0, 1);
        // 穿過密道時直接換位置，不要滑過整張圖
        Vec2 Mix(Vec2 x, Vec2 y) => x.DistanceTo(y) > ArenaMap.Teleport ? Nearer(x, y) : x + (y - x) * t;
        Vec2 Nearer(Vec2 x, Vec2 y) => t < 1 ? x : y;
        var bombs = b.Bombs.ToDictionary(x => x.Id);
        var orbs = b.Orbs.ToDictionary(x => x.Id);
        var bags = b.Bags.ToDictionary(x => x.Id);
        var decoys = b.Decoys.ToDictionary(x => x.Id);
        // 更夫倒更也是直接換過去。有分身的人露餡時，本尊和分身會在快照裡對調位子；跳得比跑得還遠就直接換過去，不要滑過去洩漏是誰換誰
        float stride = Math.Max(1, b.Tick - a.Tick) * MaxStride;
        Vec2 Step(int owner, Vec2 x, Vec2 y) => (b.Players[owner].Profession == Profession.NightWatchman || a.Decoys.Any(d => d.OwnerId == owner) || b.Decoys.Any(d => d.OwnerId == owner)) && x.DistanceTo(y) > stride ? Nearer(x, y) : Mix(x, y);
        MatchSnapshot near = t < 1 ? a : b;
        return new()
        {
            Tick = near.Tick, Phase = near.Phase, CountdownLeft = near.CountdownLeft, TicksLeft = near.TicksLeft,
            PendingNatural = near.PendingNatural, Fallen = near.Fallen, Zones = near.Zones, Traps = near.Traps, Works = near.Works, SkillCooldown = near.SkillCooldown,
            Players = [.. near.Players.Select((p, i) => p with { Pos = Step(i, a.Players[i].Pos, b.Players[i].Pos) })],
            Bombs = [.. near.Bombs.Select(x => t < 1 && bombs.TryGetValue(x.Id, out BombView y) ? x with { Pos = Mix(x.Pos, y.Pos) } : x)],
            Orbs = [.. near.Orbs.Select(x => t < 1 && orbs.TryGetValue(x.Id, out OrbView y) ? x with { Pos = Mix(x.Pos, y.Pos) } : x)],
            Bags = [.. near.Bags.Select(x => t < 1 && bags.TryGetValue(x.Id, out BagView y) ? x with { Pos = Mix(x.Pos, y.Pos) } : x)],
            Bowl = a.Bowl is { HolderId: < 0 } from && b.Bowl is { HolderId: < 0 } to ? new(-1, Mix(from.Pos, to.Pos)) : near.Bowl,
            Decoys = [.. near.Decoys.Select(x => t < 1 && decoys.TryGetValue(x.Id, out DecoyView y) ? x with { Pos = Step(x.OwnerId, x.Pos, y.Pos) } : x)],
        };
    }
}
