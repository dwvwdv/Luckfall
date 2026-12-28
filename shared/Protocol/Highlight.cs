namespace Luckfall.Shared;

/// <summary>邊打邊記住這一局最精彩的一串連炸，結算前重播。只看畫面本來就有的快照與事件，單機與連線共用，也不佔網路。</summary>
public sealed class Highlight
{
    /// <summary>同一個人前後兩次炸中相隔不超過這麼久，算同一串。</summary>
    private const int Window = 21;
    /// <summary>片段從第一次炸中前多久開始、最後一次炸中後多久結束。</summary>
    private const int Before = 45, After = 30;
    private const int Kept = 150;
    /// <summary>多炸到一個人抵得上打散多少氣運。</summary>
    private const int VictimWorth = 30;

    public readonly record struct Frame(MatchSnapshot State, GameEvent[] Events);

    private sealed class Run
    {
        public int First, Last, Luck, Hits;
        public Vec2 Sum;
        public readonly HashSet<int> Victims = [];
    }

    private readonly List<Frame> _recent = [];
    private readonly Dictionary<int, Run> _runs = [];
    private List<Frame> _clip = [];
    private int _step, _tail, _best;

    public Highlight() { }

    /// <summary>已經剪好的片段。</summary>
    public Highlight(IReadOnlyList<Frame> clip, int player, Vec2 center) => (_clip, PlayerId, Center) = ([.. clip], player, center);

    /// <summary>還沒有人一次炸到兩個人時是空的。</summary>
    public IReadOnlyList<Frame> Clip => _clip;
    public int PlayerId { get; private set; } = -1;
    public int Victims { get; private set; }
    /// <summary>這一串總共打散多少氣運。</summary>
    public int Luck { get; private set; }
    /// <summary>被炸的人平均在哪裡，鏡頭要看得到。</summary>
    public Vec2 Center { get; private set; }

    /// <summary>每個 tick 呼叫一次。</summary>
    public void Advance(MatchSnapshot now, IReadOnlyList<GameEvent> events)
    {
        _step++;
        var frame = new Frame(now, [.. events]);
        _recent.Add(frame);
        if (_recent.Count > Kept) _recent.RemoveAt(0);
        if (_tail > 0) { _tail--; _clip.Add(frame); }
        foreach (GameEvent e in events)
        {
            if (e.Kind != EventKind.PlayerHit || e.OtherId < 0 || e.OtherId == e.PlayerId) continue;
            if (!_runs.TryGetValue(e.OtherId, out Run? run) || _step - run.Last > Window) _runs[e.OtherId] = run = new() { First = _step };
            run.Last = _step;
            run.Luck += e.Amount;
            run.Hits++;
            run.Sum += e.Pos;
            run.Victims.Add(e.PlayerId);
            int score = run.Luck + run.Victims.Count * VictimWorth;
            if (run.Victims.Count < 2 || score <= _best) continue;
            _best = score;
            (PlayerId, Victims, Luck, _tail) = (e.OtherId, run.Victims.Count, run.Luck, After);
            Center = run.Sum * (1f / run.Hits);
            _clip = _recent[Math.Max(0, _recent.Count - 1 - (_step - run.First) - Before)..];
        }
    }
}
