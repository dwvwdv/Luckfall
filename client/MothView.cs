using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>繞著燈籠飛的蛾，爆炸時四散，過一會兒再飛回來。只是裝飾，在平台與人物後面。</summary>
public partial class MothView(Vector2[] lamps) : Node2D
{
    private const float BlastReach = 110, Away = 5, Return = 3;
    private static readonly Color Wing = new("f4e6c0"), Dust = new("b89c78");

    private sealed class Moth
    {
        public Vector2 Lamp, Flee;
        public float Phase, Speed, Wide, Calm = Away + Return;
    }

    private readonly Moth[] _moths = [.. lamps.SelectMany((lamp, i) => Enumerable.Range(0, 1 + i % 2).Select(k => new Moth
    {
        Lamp = lamp, Phase = i * 2.4f + k * 3.1f, Speed = 1.5f + (i * 3 + k) % 5 * .22f, Wide = 11 + (i + k * 2) % 4 * 3,
    }))];
    private float _time;

    public MothView() : this([]) { }

    /// <summary>下雪、水底、天上，還有蝙蝠出沒的石窟都沒有蛾。</summary>
    public static bool Lives(ArenaMap map) => Skies.Dark(map) && !map.Sunken && map.Look is var look
        && look != Maps.FrozenRiver && look != Maps.NewYearEve && look != Maps.CloudSea && look != Maps.Grotto
        && Skies.On(map) is Weather.Usual or Weather.Night;

    public void Shake(Vector2 at, float force)
    {
        foreach (Moth m in _moths)
        {
            Vector2 from = m.Lamp - at;
            if (from.Length() > BlastReach * force) continue;
            (m.Flee, m.Calm) = (((from + new Vector2(0, -30)).Normalized() * 80).Rotated(Mathf.Sin(m.Phase * 5) * .8f), 0);
        }
    }

    public override void _Process(double delta)
    {
        _time += (float)delta;
        foreach (Moth m in _moths) m.Calm += (float)delta;
        QueueRedraw();
    }

    public override void _Draw() { long t0 = System.Diagnostics.Stopwatch.GetTimestamp(); Draw0(); Perf.Drawn(GetType().Name, t0); }
    private void Draw0()
    {
        foreach (Moth m in _moths)
        {
            // 兩個不成倍數的圈疊在一起，飛得才不規則
            float turn = _time * m.Speed + m.Phase;
            Vector2 at = m.Lamp + new Vector2(Mathf.Cos(turn) * m.Wide + Mathf.Sin(turn * 2.7f) * 4, Mathf.Sin(turn * 1.3f) * m.Wide * .7f + Mathf.Cos(turn * 3.1f) * 3);
            // 先快後慢地飛開，淡掉後再慢慢靠回來
            float gone = m.Calm < Away ? 1 - Mathf.Pow(1 - Mathf.Min(1, m.Calm), 3) : Mathf.Max(0, 1 - (m.Calm - Away) / Return);
            at = (at + m.Flee * gone).Round();
            bool open = (int)((_time + m.Phase) * 12) % 2 == 0;
            float seen = m.Calm < Away ? Mathf.Clamp(2 - m.Calm * 2, 0, 1) : 1 - gone;
            if (seen <= 0) continue;
            DrawRect(new Rect2(at, new(1, 2)), new Color(Dust, seen));
            if (open)
            {
                DrawRect(new Rect2(at + new Vector2(-2, -1), new(2, 2)), new Color(Wing, seen));
                DrawRect(new Rect2(at + new Vector2(1, -1), new(2, 2)), new Color(Wing, seen));
            }
            else
            {
                DrawRect(new Rect2(at + new Vector2(-1, 0), new(1, 2)), new Color(Wing, seen));
                DrawRect(new Rect2(at + new Vector2(1, 0), new(1, 2)), new Color(Wing, seen));
            }
        }
    }
}
