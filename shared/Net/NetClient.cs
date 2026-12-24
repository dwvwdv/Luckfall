namespace Luckfall.Shared;

public enum NetState { Joining, Lobby, Playing, Rejected }

/// <summary>
/// 連線端邏輯：自己的角色立刻預測、收到權威狀態後回溯重算；其他東西稍微延後播放並內插。
/// 同樣不碰傳輸層。
/// </summary>
public sealed class NetClient(string name, ulong token = 0, Profession profession = Profession.Commoner, string room = "", string ticket = "")
{
    /// <summary>播放落後最新快照的 tick 數，用來吸收網路抖動。</summary>
    private const double PlaybackDelay = 2.5;
    private const int MaxPending = 90;

    private readonly List<(uint Seq, Buttons Input)> _unacked = [];
    private readonly List<SnapshotPacket> _buffer = [];
    private readonly Queue<(int Tick, GameEvent[] Events)> _eventQueue = [];
    private readonly List<GameEvent> _events = [];
    private uint _seq;
    private double _playhead;
    private MotionState _predicted;
    private Vec2 _error;
    private PlayerCard[] _cards = [];

    public required Action<byte[], bool> Send { private get; init; }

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

    public void Connected() => Send(Wire.Hello(name, Token, profession, room, ticket), true);
    public void Pick(Profession p) => Send(Wire.Pick(p), true);
    public void SetReady(bool ready) => Send(Wire.Ready(ready), true);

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
        (_seq, _error, Current) = (0, Vec2.Zero, null);
        MatchNumber++;
        State = NetState.Playing;
    }

    private void Accept(SnapshotPacket packet)
    {
        int at = _buffer.FindLastIndex(b => b.State.Tick <= packet.State.Tick);
        if (at >= 0 && _buffer[at].State.Tick == packet.State.Tick) return;
        bool newest = at == _buffer.Count - 1;
        if (_buffer.Count == 0) (_playhead, _predicted) = (packet.State.Tick, packet.Own);
        _buffer.Insert(at + 1, packet);
        if (newest) Reconcile(packet);
    }

    /// <summary>從伺服器確認的狀態出發，把還沒被確認的輸入重跑一遍。</summary>
    private void Reconcile(SnapshotPacket packet)
    {
        Vec2 before = _predicted.Pos;
        _unacked.RemoveAll(u => u.Seq <= packet.AckSeq);
        _predicted = packet.Own;
        if (packet.State.Phase == MatchPhase.Playing)
            foreach (var (_, input) in _unacked) PlayerMotion.Step(ref _predicted, input, Map);
        Vec2 jump = before - _predicted.Pos;
        LastCorrection = jump.Length;
        // 小誤差慢慢收斂；差太多（被炸飛、重連）就直接跳過去
        _error += jump;
        if (_error.Length > 48) _error = Vec2.Zero;
    }

    /// <summary>以固定 30Hz 呼叫。</summary>
    public void Step(Buttons input)
    {
        _events.Clear();
        if (State != NetState.Playing || _buffer.Count == 0) return;

        MatchPhase phase = _buffer[^1].State.Phase;
        if (phase == MatchPhase.Playing)
        {
            _unacked.Add((++_seq, input));
            if (_unacked.Count > MaxPending) _unacked.RemoveAt(0);
            PlayerMotion.Step(ref _predicted, input, Map);
            Send(Wire.Input(_seq, [.. _unacked.TakeLast(Wire.InputRedundancy).Select(u => u.Input)]), false);
        }
        _error *= .75f;

        double drift = _buffer[^1].State.Tick - PlaybackDelay - _playhead;
        _playhead = phase == MatchPhase.Finished ? Math.Min(_playhead + 1, _buffer[^1].State.Tick)
            : Math.Abs(drift) > 30 ? _playhead + drift
            : _playhead + Math.Clamp(1 + drift * .1, .5, 2);
        while (_buffer.Count > 2 && _buffer[1].State.Tick <= _playhead) _buffer.RemoveAt(0);

        MatchSnapshot shown = Blend(_buffer[0].State, _buffer.Count > 1 ? _buffer[1].State : _buffer[0].State, _playhead);
        if (shown.Phase == MatchPhase.Playing)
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
        Vec2 Mix(Vec2 x, Vec2 y) => x + (y - x) * t;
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
