using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>雲台：聚著時是一朵朵實心的雲，快散時變薄又發抖，散了只剩幾縷，讓人知道等等會從哪裡聚回來。</summary>
public partial class CloudView(ArenaMap map) : Node2D
{
    private const int S = ArenaMap.TileSize, Step = 2;
    /// <summary>散開後最後幾個 tick 慢慢聚攏。</summary>
    private const float GatherTicks = 24, Solid = Cloud.Period - Cloud.GoneTicks;
    private static readonly Color Top = new("f7f6ff"), Body = new("c9cbe8"), Belly = new("959bc9"), Edge = new("454a78");
    private List<(int Left, int Right, int Row)> _clouds = [.. Runs(map, new HashSet<(int, int)>())];
    private double _tick;
    private float _time;
    private bool _driven;

    public CloudView() : this(Maps.Courtyard) { }

    /// <summary>對局的時間；沒有人給的時候（編輯器裡）自己走。</summary>
    public double Tick { set => (_tick, _driven) = (value, true); }

    /// <summary>木匠拆開的那幾格沒有雲，剩下的各自成一朵，看得出中間會踩空。</summary>
    public void Gap(IReadOnlySet<(int X, int Y)> open)
    {
        _clouds = [.. Runs(map, open)];
        QueueRedraw();
    }

    /// <summary>左右相連的雲台算一朵。</summary>
    private static IEnumerable<(int, int, int)> Runs(ArenaMap map, IReadOnlySet<(int X, int Y)> open)
    {
        bool Here(int x, int y) => map.CloudAt(x, y) && !open.Contains((x, y));
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
            {
                if (!Here(x, y) || Here(x - 1, y)) continue;
                int right = x;
                while (Here(right + 1, y)) right++;
                yield return (x, right, y);
            }
    }

    public override void _Process(double delta)
    {
        if (_clouds.Count == 0) return;
        _time += (float)delta;
        if (!_driven) _tick += delta * MatchConfig.TickRate;
        QueueRedraw();
    }

    public override void _Draw()
    {
        foreach (var (left, right, row) in _clouds)
        {
            float phase = (float)Cloud.Phase(Math.Max(0, _tick), row), x = left * S, wide = (right - left + 1) * S, y = row * S;
            if (phase < Solid)
            {
                // 0 還很穩，1 馬上要散
                float worn = Mathf.Max(0, 1 - (Solid - phase) / Cloud.WarnTicks);
                float shake = worn > 0 ? Mathf.Round(Mathf.Sin(_time * 38 + row)) : 0;
                Puff(x + shake, y, wide, 1 - worn * .5f, worn > 0 && (int)(_time * 12) % 2 == 0 ? .62f : 1);
            }
            else Wisps(x, y, wide, (phase - Solid) / Cloud.GoneTicks, Mathf.Max(0, 1 - (Cloud.Period - phase) / GatherTicks));
        }
    }

    /// <summary>上緣平整、剛好在踩得到的高度，底下是圓鼓鼓的雲肚子。</summary>
    /// <param name="thick">雲有多厚，1 是平常。</param>
    private void Puff(float x, float y, float wide, float thick, float alpha)
    {
        for (float i = 0; i < wide; i += Step)
        {
            // 一個個大小不同的半圓接起來，兩端各收在最外面那個半圓
            float end = Mathf.Min(i, wide - Step - i), deep = 3;
            for (int k = 0, lumps = Mathf.Max(2, Mathf.RoundToInt(wide / 17)); k < lumps; k++)
            {
                float radius = 9 + (k * 5 + (int)x / S * 3) % 7, far = i + 1 - Mathf.Lerp(radius, wide - radius, k / (lumps - 1f));
                if (Mathf.Abs(far) < radius) deep = Mathf.Max(deep, Mathf.Sqrt(radius * radius - far * far));
            }
            deep = Mathf.Round(Mathf.Min(deep, 4 + end * 2) * thick);
            float top = end < 2 ? 2 : 0;
            void Bar(float from, float tall, Color c) { if (tall > 0) DrawRect(new Rect2(x + i, y + from, Step, tall), new Color(c, alpha)); }
            Bar(top - 1, deep - top + 2, Edge);
            Bar(top, deep - top, Belly);
            Bar(top, Mathf.Round((deep - top) * .65f), Body);
            Bar(top, Mathf.Min(3, deep - top), Top);
        }
    }

    /// <param name="age">散開多久，0 剛散、1 要聚回來。</param>
    /// <param name="gather">聚攏到幾成。</param>
    private void Wisps(float x, float y, float wide, float age, float gather)
    {
        float burst = Mathf.Max(0, 1 - age * 4);
        int count = (int)wide / 8;
        for (int i = 0; i < count; i++)
        {
            float spread = (1 - gather) * Mathf.Min(1, age * 4), home = x + (i + .5f) * 8;
            var at = new Vector2(home + Mathf.Sin(i * 2.4f + _time * .8f) * 5 * spread, y + 4 + Mathf.Sin(i * 1.7f + _time) * 5 * spread);
            float size = 3 + i % 3 + gather * 4 + burst * 3;
            DrawRect(new Rect2((at - new Vector2(size, size / 2) / 2).Round(), new Vector2(size, Mathf.Max(2, size / 2)).Round()), new Color(Top, .2f + gather * .35f + burst * .45f));
        }
    }
}
