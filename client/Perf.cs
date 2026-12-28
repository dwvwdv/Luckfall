using System.Diagnostics;
using Godot;

namespace Luckfall.Client;

/// <summary>量每一格的運算時間；只給量測分支用。</summary>
public partial class Perf : Node
{
    public static long Sim;
    private static readonly List<double> Steps = [];
    private long _start, _end, _bytes;
    private int _frames;
    private double _since;
    private readonly List<double> _process = [], _draw = [];

    private static readonly Dictionary<string, (double Ms, int Count)> Items = [];
    private static readonly List<double> Before = [], After = [];
    private static long _first, _last, _ended;
    public static void Drawn(string who, long since)
    {
        _last = Stopwatch.GetTimestamp();
        if (_first == 0) _first = since;
        var (ms, count) = Items.GetValueOrDefault(who);
        Items[who] = (ms + Stopwatch.GetElapsedTime(since, _last).TotalMilliseconds, count + 1);
    }

    public static void Time(Action work)
    {
        long t = Stopwatch.GetTimestamp();
        work();
        Steps.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds);
    }

    public override void _Ready()
    {
        ProcessPriority = int.MinValue;
        AddChild(new Last(this) { ProcessPriority = int.MaxValue });
        RenderingServer.FramePreDraw += () =>
        {
            if (_first != 0) { Before.Add(Stopwatch.GetElapsedTime(_ended, _first).TotalMilliseconds); After.Add(Stopwatch.GetElapsedTime(_last).TotalMilliseconds); }
            _first = 0;
            if (_end != 0) _draw.Add(Stopwatch.GetElapsedTime(_end).TotalMilliseconds);
        };
        _bytes = GC.GetTotalAllocatedBytes();
    }

    public override void _Process(double delta)
    {
        _start = Stopwatch.GetTimestamp();
        _frames++;
        if (_frames % 5 == 1) Watch(GetTree().Root);
        if ((_since += delta) < 5) return;
        long bytes = GC.GetTotalAllocatedBytes();
        GD.Print($"PERF fps={_frames / _since:0} step[{Show(Steps)}] process[{Show(_process)}] draw[{Show(_draw)}] KB/frame={(bytes - _bytes) / 1024 / _frames} gc={GC.CollectionCount(0)}/{GC.CollectionCount(1)}/{GC.CollectionCount(2)}");
        GD.Print($"PERF items before[{Show(Before)}] after[{Show(After)}] {string.Join(" ", Items.OrderByDescending(i => i.Value.Ms).Select(i => $"{i.Key}={i.Value.Ms / _frames:0.00}ms/{(float)i.Value.Count / _frames:0.0}"))}");
        GD.Print("PERF redraw " + string.Join(" ", _drawn.OrderByDescending(d => d.Value).Take(14).Select(d => $"{d.Key}={(float)d.Value / _frames:0.0}")));
        _drawn.Clear();
        Items.Clear(); Before.Clear(); After.Clear();
        (_since, _frames, _bytes) = (0, 0, bytes);
        Steps.Clear(); _process.Clear(); _draw.Clear();
    }

    private readonly HashSet<ulong> _known = [];
    private readonly Dictionary<string, int> _drawn = [];
    /// <summary>引擎自己的控制項（字、圖、底板）有哪些一直在重畫。</summary>
    private void Watch(Node node)
    {
        if (node is CanvasItem item && _known.Add(item.GetInstanceId()))
        {
            string who = $"{item.GetType().Name}<{item.GetParent()?.GetType().Name}<{item.GetParent()?.GetParent()?.GetType().Name}";
            item.Draw += () => _drawn[who] = _drawn.GetValueOrDefault(who) + 1;
        }
        foreach (Node child in node.GetChildren(true)) Watch(child);
    }

    private static string Show(List<double> all)
    {
        if (all.Count == 0) return "-";
        all.Sort();
        return $"p50={all[all.Count / 2]:0.00} p95={all[all.Count * 95 / 100]:0.00} max={all[^1]:0.0} n={all.Count}";
    }

    private partial class Last(Perf owner) : Node
    {
        public Last() : this(null!) { }
        public override void _Process(double delta)
        {
            _ended = owner._end = Stopwatch.GetTimestamp();
            owner._process.Add(Stopwatch.GetElapsedTime(owner._start, owner._end).TotalMilliseconds);
        }
    }
}
