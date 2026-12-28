using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>屏風（染坊是曬著的染布）：立著時擋爆炸，被炸到往爆炸的另一側倒下，快立起來時先在地上晃幾下，時間到再立起來。</summary>
public partial class ScreenView(ArenaMap map) : Node2D
{
    private const float FallSeconds = .22f, RiseSeconds = .35f;
    /// <summary>倒平後看到的是側面，壓扁到這個比例。</summary>
    private const float FlatScale = .35f;
    /// <summary>0 為立著，1 為倒平。</summary>
    private readonly float[] _tilt = new float[map.Screens.Count];
    private readonly int[] _side = [.. map.Screens.Select(_ => 1)];
    /// <summary>立起來之前晃多久。</summary>
    private const int StirTicks = 36;
    private static readonly int DownTicks = new MatchConfig().ScreenDownTicks;
    /// <summary>各在哪一個 tick 倒下；從中途看起不知道，就不預告。</summary>
    private readonly int?[] _since = new int?[map.Screens.Count];
    private byte _fallen;
    private int _tick;
    private float _time;

    public ScreenView() : this(Maps.Teahouse) { }

    /// <summary>這一步剛倒下的屏風中心。</summary>
    public IEnumerable<Vector2> JustFell { get; private set; } = [];

    /// <summary>從中途開始看（接手、重播）時，已倒的直接躺著。</summary>
    public void Begin(byte fallen)
    {
        _fallen = fallen;
        for (int i = 0; i < _tilt.Length; i++) _tilt[i] = fallen >> i & 1;
    }

    public void Advance(byte fallen, IReadOnlyList<GameEvent> events, int tick)
    {
        _tick = tick;
        int fell = fallen & ~_fallen;
        _fallen = fallen;
        Vec2[] hit = [.. Enumerable.Range(0, _tilt.Length).Where(i => (fell >> i & 1) != 0).Select(i => map.Screens[i])];
        JustFell = [.. hit.Select(s => new Vector2(s.X, s.Y))];
        for (int i = 0; i < _tilt.Length; i++)
        {
            if ((fell >> i & 1) == 0) continue;
            _since[i] = tick;
            Vec2 at = map.Screens[i];
            GameEvent[] blasts = [.. events.Where(e => e.Kind == EventKind.Exploded)];
            if (blasts.Length > 0) _side[i] = blasts.MinBy(e => e.Pos.DistanceTo(at)).Pos.X > at.X ? -1 : 1;
        }
    }

    /// <summary>快立起來了：0 還早，越接近越大，最多 1。</summary>
    private float Stir(int i) => (_fallen >> i & 1) != 0 && _since[i] is { } fell
        ? Mathf.Clamp(1 - (DownTicks - (_tick - fell)) / (float)StirTicks, 0, 1) : 0;

    public override void _Process(double delta)
    {
        _time += (float)delta;
        bool moved = false;
        for (int i = 0; i < _tilt.Length; i++)
        {
            bool down = (_fallen >> i & 1) != 0;
            float next = Mathf.MoveToward(_tilt[i], down ? 1 : 0, (float)delta / (down ? FallSeconds : RiseSeconds));
            moved |= next != _tilt[i] || Stir(i) > 0;
            _tilt[i] = next;
        }
        if (moved) QueueRedraw();
    }

    public override void _Draw() { long t0 = System.Diagnostics.Stopwatch.GetTimestamp(); Draw0(); Perf.Drawn(GetType().Name, t0); }
    private void Draw0()
    {
        // 同一列左右對稱的兩塊同色
        bool cloth = map.Look == Maps.Dyeworks;
        for (int i = 0; i < _tilt.Length; i++)
        {
            float stir = Stir(i), tilt = _tilt[i] * _tilt[i] * (1 - stir * .16f * Mathf.Abs(Mathf.Sin(_time * 14)));
            Vector2 size = Art.Screen.GetSize(), foot = new(map.Screens[i].X, map.Screens[i].Y + size.Y / 2);
            // 以腳邊為軸轉過去，倒平後貼在地上並壓暗，看得出現在不擋爆炸
            DrawSetTransform(foot, _side[i] * tilt * Mathf.Pi / 2, new(Mathf.Lerp(1, FlatScale, tilt), 1));
            float across = Mathf.Lerp(-size.X / 2, _side[i] > 0 ? -size.X : 0, tilt);
            DrawTextureRectRegion(cloth ? Art.DyedCloth : Art.Screen, new Rect2(across, -size.Y, size), new Rect2(cloth ? i / 2 % 3 * size.X : 0, 0, size), Colors.White.Lerp(new Color(.62f, .6f, .62f, .9f), tilt * (1 - stir * .6f)));
        }
        DrawSetTransform(Vector2.Zero);
    }
}
