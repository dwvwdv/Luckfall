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
        RenderingServer.FramePreDraw += () => { if (_end != 0) _draw.Add(Stopwatch.GetElapsedTime(_end).TotalMilliseconds); };
        _bytes = GC.GetTotalAllocatedBytes();
    }

    public override void _Process(double delta)
    {
        _start = Stopwatch.GetTimestamp();
        _frames++;
        if ((_since += delta) < 5) return;
        long bytes = GC.GetTotalAllocatedBytes();
        GD.Print($"PERF fps={_frames / _since:0} step[{Show(Steps)}] process[{Show(_process)}] draw[{Show(_draw)}] KB/frame={(bytes - _bytes) / 1024 / _frames} gc={GC.CollectionCount(0)}/{GC.CollectionCount(1)}/{GC.CollectionCount(2)}");
        (_since, _frames, _bytes) = (0, 0, bytes);
        Steps.Clear(); _process.Clear(); _draw.Clear();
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
            owner._end = Stopwatch.GetTimestamp();
            owner._process.Add(Stopwatch.GetElapsedTime(owner._start, owner._end).TotalMilliseconds);
        }
    }
}
