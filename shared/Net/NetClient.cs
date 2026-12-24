namespace Luckfall.Shared;

public enum NetState { Joining, Lobby, Playing, Rejected }

/// <summary>
/// 連線端邏輯：自己的角色立刻預測、收到權威狀態後回溯重算；其他東西稍微延後播放並內插。
/// 同樣不碰傳輸層。
/// </summary>
public sealed class NetClient(string name, ulong token = 0, Profession profession = Profession.Commoner, string room = "", string ticket = "")
{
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
    private PlayerCard[] _cards = [];

    public required Action<byte[], bool> Send { private get; init; }
    /// <summary>毫秒時鐘，只用來估計延遲。沒給就以步數換算，準度是一個 tick。</summary>
    public Func<double>? Clock { private get; init; }

    public NetState State { get; private set; } = NetState.Joining;
    public RejectReason Rejection { get; private set; }
    public ulong Token { get; private set; } = token;
    public LobbyInfo? Lobby { get; private set; }
    public int LocalId { get; private set; }
    public ArenaMap Map { get; private set; } = Maps.All[0];
    /// <summary>第一份快照到達前為 null。</summary>
    public MatchSnapshot? Current { get; private set; }
    public IReadOnlyList<GameEvent> Events => _events;
    /// <summary>每次開局加一，畫面據此重建。</summary>
    public int MatchNumber { get; private set; }
    /// <summary>最近一次預測與伺服器的差距（像素），供診斷。</summary>
    public float LastCorrection { get; private set; }
    public int PendingInputs => _unacked.Count;
    /// <summary>其他東西正播放到哪個 tick（含小數），供診斷。</summary>
    public double PlaybackTick => _playhead;
    /// <summary>
    /// 按下按鍵到收到伺服器確認的平均毫秒數，含伺服器端的排隊；還沒有樣本時為 null。
    /// 完全斷訊時不會有新樣本，改回報已經等了多久。
    /// </summary>
    public double? RoundTripMs => _roundTrip is { } average && _unacked.Count > 0 && Now - _unacked[0].SentAt is var waited && waited > average + 500 ? waited : _roundTrip;
    /// <summary>最近約兩秒沒收到的快照比例。最新幾份可能只是遲到，不列入。</summary>
    public double SnapshotLoss => (HistoryTicks - LateTicks - System.Numerics.BitOperations.PopCount(_received >> LateTicks)) / (double)(HistoryTicks - LateTicks);

    private double Now => Clock?.Invoke() ?? _steps * 1000.0 / MatchConfig.TickRate;

    public void Connected() => Send(Wire.Hello(name, Token, profession, room, ticket), true);
    public void Pick(Profession p) => Send(Wire.Pick(p), true);
    public void SetReady(bool ready) => Send(Wire.Ready(ready), true);

    /// <summary>只有房主的會被接受。</summary>
    public void SetRoom(RoomSettings settings) => Send(Wire.Room(settings), true);

    public void Receive(byte[] packet)
    {
        var (kind, r) = Wire.Open(packet);
        using var _ = r;
        switch (kind)
        {
            case MessageKind.Welcome: Token = r.ReadUInt64(); break;
            case MessageKind.Reject: (State, Rejection) = (NetState.Rejected, (RejectReason)r.ReadByte()); break;
            case MessageKind.Lobby: (State, Lobby) = (NetState.Lobby, Wire.ReadLobby(r)); break;
            case MessageKind.MatchStart: Begin(Wire.ReadMatchStart(r)); break;
            case MessageKind.Roster when State == NetState.Playing:
                PlayerCard[] cards = Wire.ReadRoster(r);
                if (cards.Length == _cards.Length) _cards = cards;
                break;
            case MessageKind.Snapshot when State == NetState.Playing: Accept(Wire.ReadSnapshot(r, _cards)); break;
            case MessageKind.Events when State == NetState.Playing: _eventQueue.Enqueue(Wire.ReadEvents(r)); break;
        }
    }

    private void Begin(MatchStartInfo info)
    {
        (LocalId, Map, _cards) = (info.LocalId, Maps.All[info.MapIndex], info.Cards);
        _unacked.Clear();
        _buffer.Clear();
        _eventQueue.Clear();
        _events.Clear();
        (_seq, _error, Current, _roundTrip, _received) = (0, Vec2.Zero, null, null, ulong.MaxValue);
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
        if (newest) Reconcile(packet);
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
        _unacked.RemoveAll(u => u.Seq <= packet.AckSeq);
        _predicted = packet.Own;
        if (packet.State.Phase == MatchPhase.Playing)
            foreach (var (_, input, _) in _unacked) PlayerMotion.Step(ref _predicted, input, Map);
        Vec2 jump = before - _predicted.Pos;
        LastCorrection = jump.Length;
        // 看伺服器上的位置是不是連續的，才分得出「被炸飛但晚知道」與「真的被搬走」，兩者的誤差可以一樣大
        bool moved = packet.Own.Pos.DistanceTo(_confirmed.Pos) > MaxTravel * (packet.State.Tick - _confirmed.Tick);
        _confirmed = (packet.Own.Pos, packet.State.Tick);
        _error += jump;
        if (moved || _error.Length > SnapDistance) _error = Vec2.Zero;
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
        MatchPhase phase = _buffer[^1].State.Phase;
        if (phase == MatchPhase.Playing)
        {
            _unacked.Add((++_seq, input, Now));
            if (_unacked.Count > MaxPending) _unacked.RemoveAt(0);
            PlayerMotion.Step(ref _predicted, input, Map);
            Send(Wire.Input(_seq, [.. _unacked.TakeLast(Wire.InputRedundancy).Select(u => u.Input)]), false);
        }
        ShrinkError();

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
        // 終局後也沿用，否則結束那一刻會從預測位置跳回伺服器位置
        if (shown.Phase != MatchPhase.Countdown)
            shown.Players[LocalId] = shown.Players[LocalId] with
            {
                Pos = _predicted.Pos + _error, Vel = _predicted.Vel, Facing = _predicted.Facing, OnGround = _predicted.OnGround, Rolling = _predicted.Roll > 0,
            };
        Current = shown;
        shown.SkillCooldown = _predicted.SkillCooldown;
        while (_eventQueue.TryPeek(out var e) && e.Tick <= _playhead + .5) _events.AddRange(_eventQueue.Dequeue().Events);
    }

    private static MatchSnapshot Blend(MatchSnapshot a, MatchSnapshot b, double at)
    {
        float t = b.Tick == a.Tick ? 0 : (float)Math.Clamp((at - a.Tick) / (b.Tick - a.Tick), 0, 1);
        // 穿過密道時直接換位置，不要滑過整張圖
        Vec2 Mix(Vec2 x, Vec2 y) => x.DistanceTo(y) > ArenaMap.Teleport ? Nearer(x, y) : x + (y - x) * t;
        Vec2 Nearer(Vec2 x, Vec2 y) => t < 1 ? x : y;
        var bombs = b.Bombs.ToDictionary(x => x.Id);
        var orbs = b.Orbs.ToDictionary(x => x.Id);
        MatchSnapshot near = t < 1 ? a : b;
        return new()
        {
            Tick = near.Tick, Phase = near.Phase, CountdownLeft = near.CountdownLeft, TicksLeft = near.TicksLeft,
            PendingNatural = near.PendingNatural, Zones = near.Zones, SkillCooldown = near.SkillCooldown,
            Players = [.. near.Players.Select((p, i) => p with { Pos = Mix(a.Players[i].Pos, b.Players[i].Pos) })],
            Bombs = [.. near.Bombs.Select(x => t < 1 && bombs.TryGetValue(x.Id, out BombView y) ? x with { Pos = Mix(x.Pos, y.Pos) } : x)],
            Orbs = [.. near.Orbs.Select(x => t < 1 && orbs.TryGetValue(x.Id, out OrbView y) ? x with { Pos = Mix(x.Pos, y.Pos) } : x)],
        };
    }
}
