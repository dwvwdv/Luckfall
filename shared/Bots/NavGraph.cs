namespace Luckfall.Shared;

/// <summary>
/// 平台地圖的尋路圖。邊不是手寫規則，而是拿真正的 PlayerMotion 逐 tick 試跑出來的，
/// 所以調整跳躍或速度後會自動跟著變。
/// </summary>
public sealed class NavGraph
{
    public enum Kind : byte { Walk, Jump, Drop, Bounce }

    /// <summary>從 From 照著 Input(t) 按鍵，Ticks 之後會落在 To。</summary>
    public readonly record struct Edge(int From, int To, Kind Kind, sbyte Dir, byte SteerDelay, byte JumpHold, byte Ticks)
    {
        /// <summary>踩到大鼓的 tick，0 表示這條邊不經過大鼓；之後改朝 BounceDir 移動。</summary>
        public byte BounceAt { get; init; }
        public sbyte BounceDir { get; init; }
        public byte BounceDelay { get; init; }

        public Buttons Input(int t)
        {
            Buttons b = Buttons.None;
            if (BounceAt > 0 && t >= BounceAt)
                return BounceDir == 0 || t < BounceAt + BounceDelay ? b : BounceDir > 0 ? Buttons.Right : Buttons.Left;
            if (Dir != 0 && t >= SteerDelay) b |= Dir > 0 ? Buttons.Right : Buttons.Left;
            if (Kind == Kind.Jump && t < JumpHold) b |= Buttons.Jump;
            if (Kind == Kind.Drop && t == 0) b |= Buttons.Jump | Buttons.Down;
            return b;
        }
    }

    private const int MaxTicks = 60;
    private readonly ArenaMap _map;
    private readonly int[] _nodeAt;
    private readonly List<Vec2> _feet = [];
    private readonly List<bool> _drum = [];
    private readonly List<Edge>[] _out;
    private readonly List<Edge>[] _in;
    private readonly Edge?[]?[] _nextByGoal;
    private readonly int[]?[] _costByGoal;

    public int Count => _feet.Count;
    public Vec2 Feet(int node) => _feet[node];
    /// <summary>鼓面只能當目的地（例如去撿上面的氣運），踩上去就會彈走，不會停在那裡。</summary>
    public bool CanStand(int node) => !_drum[node];
    public IReadOnlyList<Edge> EdgesFrom(int node) => _out[node];

    public NavGraph(ArenaMap map)
    {
        _map = map;
        _nodeAt = new int[map.Width * map.Height];
        Array.Fill(_nodeAt, -1);
        for (int y = 1; y < map.Height - 1; y++)
            for (int x = 0; x < map.Width; x++)
            {
                if (map.At(x, y) == Tile.Solid || map.At(x, y - 1) == Tile.Solid || map.At(x, y + 1) == Tile.Empty) continue;
                _nodeAt[y * map.Width + x] = _feet.Count;
                _feet.Add(new((x + .5f) * ArenaMap.TileSize, (y + 1) * ArenaMap.TileSize));
                _drum.Add(map.At(x, y + 1) == Tile.Drum);
            }
        _out = [.. _feet.Select(_ => new List<Edge>())];
        _in = [.. _feet.Select(_ => new List<Edge>())];
        _nextByGoal = new Edge?[]?[Count];
        _costByGoal = new int[]?[Count];
        for (int n = 0; n < Count; n++) if (CanStand(n)) BuildEdges(n);
    }

    private void BuildEdges(int from)
    {
        var best = new Dictionary<int, Edge>();
        for (sbyte dir = -1; dir <= 1; dir += 2)
        {
            Try(new(from, -1, Kind.Walk, dir, 0, 0, 0));
            foreach (byte hold in (byte[])[4, 16, 30])
                foreach (byte delay in (byte[])[0, 6, 12])
                    Try(new(from, -1, Kind.Jump, dir, delay, hold, 0));
        }
        Try(new(from, -1, Kind.Jump, 0, 0, 30, 0));
        Try(new(from, -1, Kind.Drop, 0, 0, 0, 0));
        foreach (Edge e in best.Values) { _out[from].Add(e); _in[e.To].Add(e); }

        void Try(Edge e)
        {
            var s = new MotionState { Pos = _feet[from], Facing = 1, OnGround = true };
            for (int t = 0; t < MaxTicks; t++)
            {
                float falling = s.Vel.Y;
                PlayerMotion.Step(ref s, e.Input(t), _map);
                if (falling >= 0 && s.Vel.Y == -PlayerMotion.DrumSpeed)
                {
                    // 重跑同一段到第一次彈起時繼續，再彈第二次就不算
                    if (t + 1 == e.BounceAt) continue;
                    if (e.BounceAt > 0) return;
                    if (NodeUnder(s.Pos) is >= 0 and var drum) Keep(e with { To = drum, Ticks = (byte)(t + 1) });
                    for (sbyte dir = -1; dir <= 1; dir++)
                        foreach (byte delay in (byte[])(dir == 0 ? [0] : [0, 8, 16]))
                            Try(e with { Kind = Kind.Bounce, BounceAt = (byte)(t + 1), BounceDir = dir, BounceDelay = delay });
                    return;
                }
                if (!s.OnGround) continue;
                int at = NodeUnder(s.Pos);
                if (at < 0 || at == from) { if (e.Kind == Kind.Walk || t < 3) continue; return; }
                Keep(e with { To = at, Ticks = (byte)(t + 1) });
                return;
            }
        }

        void Keep(in Edge e)
        {
            if (!best.TryGetValue(e.To, out Edge old) || Cost(e) < Cost(old)) best[e.To] = e;
        }
    }

    // 非走路的動作要先對準格子中心，稍微加價
    private static int Cost(in Edge e) => e.Ticks + (e.Kind == Kind.Walk ? 0 : 5);

    public int NodeUnder(Vec2 feet)
    {
        int y = ArenaMap.ToTile(feet.Y - 1);
        int x = ArenaMap.ToTile(feet.X);
        int n = At(x, y);
        // 站在平台邊緣、中心懸空時，歸到仍有支撐的那一格
        if (n < 0) n = At(ArenaMap.ToTile(feet.X - PlayerMotion.HalfWidth), y);
        if (n < 0) n = At(ArenaMap.ToTile(feet.X + PlayerMotion.HalfWidth - .01f), y);
        return n;
    }

    private int At(int x, int y) =>
        x < 0 || y < 0 || x >= _map.Width || y >= _map.Height ? -1 : _nodeAt[y * _map.Width + x];

    /// <summary>某點正下方最近的可站立節點（氣運、爆竹可能在半空）。</summary>
    public int NodeBelow(Vec2 p)
    {
        int x = ArenaMap.ToTile(p.X);
        for (int y = ArenaMap.ToTile(p.Y); y < _map.Height; y++)
        {
            int n = At(x, y);
            if (n >= 0) return n;
        }
        return -1;
    }

    public Edge? Next(int from, int goal) { Solve(goal); return _nextByGoal[goal]![from]; }

    /// <summary>預估 tick 數；到不了為 int.MaxValue。</summary>
    public int CostTo(int from, int goal) { Solve(goal); return _costByGoal[goal]![from]; }

    private void Solve(int goal)
    {
        if (_costByGoal[goal] != null) return;
        var cost = new int[Count];
        var next = new Edge?[Count];
        Array.Fill(cost, int.MaxValue);
        cost[goal] = 0;
        var queue = new PriorityQueue<int, int>();
        queue.Enqueue(goal, 0);
        while (queue.TryDequeue(out int n, out int c))
        {
            if (c > cost[n]) continue;
            foreach (Edge e in _in[n])
            {
                int nc = c + Cost(e);
                if (nc >= cost[e.From]) continue;
                cost[e.From] = nc;
                next[e.From] = e;
                queue.Enqueue(e.From, nc);
            }
        }
        _nextByGoal[goal] = next;
        _costByGoal[goal] = cost;
    }
}
