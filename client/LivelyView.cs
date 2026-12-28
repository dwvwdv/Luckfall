using Godot;

namespace Luckfall.Client;

/// <summary>會自己動的擺飾：玉兔搗藥、熊貓嚼竹葉、竹管的水往下流，火、煙與海草輕輕搖。附近爆炸時玉兔與熊貓愣住一會。純裝飾。</summary>
public partial class LivelyView : Node2D
{
    private const float BlastReach = 150, StartledSeconds = 1.6f;
    private static readonly Color Faded = new(1, 1, 1, .5f);

    private sealed class Item(Art.Prop prop, Vector2 foot)
    {
        public readonly Art.Prop Prop = prop;
        public readonly Vector2 Foot = foot;
        /// <summary>自己的時間；愣住時停著。各從不同的地方開始，兩隻才不會同步。</summary>
        public float Time = GD.Randf() * 4, Startled;
        /// <summary>現在畫的是哪一格，沒變就不必重畫。</summary>
        public int Frame;
    }

    private readonly List<Item> _items = [];

    /// <summary>上半截會搖的擺飾：搖到第幾列為止、一秒幾格、最多偏幾像素。</summary>
    private static readonly Dictionary<Art.Prop, (int Rows, float Rate, float Most)> Wavy = new()
    {
        [Art.Prop.Brazier] = (14, 11, 1), [Art.Prop.LotusLamp] = (10, 9, 1),
        [Art.Prop.Steamer] = (8, 6, 1), [Art.Prop.SpringEggs] = (13, 6, 1), [Art.Prop.PillFurnace] = (10, 6, 1),
        [Art.Prop.Kelp] = (27, 4, 2),
    };
    private const int Beats = 12;

    public static bool Moves(Art.Prop prop) => Wavy.ContainsKey(prop) || prop is Art.Prop.JadeRabbit or Art.Prop.Panda or Art.Prop.BambooFountain or Art.Prop.SpringSpout;

    public void Add(Art.Prop prop, Vector2 foot) => _items.Add(new(prop, foot));

    public void Shake(Vector2 at, float force)
    {
        foreach (Item i in _items) if (i.Prop is Art.Prop.JadeRabbit or Art.Prop.Panda && i.Foot.DistanceTo(at) < BlastReach * force) i.Startled = StartledSeconds;
    }

    public override void _Process(double delta)
    {
        bool changed = false;
        foreach (Item i in _items)
        {
            if (i.Startled > 0) i.Startled -= (float)delta;
            else i.Time += (float)delta;
            int frame = FrameOf(i);
            changed |= frame != i.Frame;
            i.Frame = frame;
        }
        if (changed) QueueRedraw();
    }

    private static int FrameOf(Item i)
    {
        switch (i.Prop)
        {
            // 藥杵慢慢舉起、很快落下，在臼裡停一下；愣住時舉在半空
            case Art.Prop.JadeRabbit:
                if (i.Startled > 0) return 4;
                float beat = i.Time % 1.1f;
                return beat < .5f ? Mathf.RoundToInt(beat * 8) : beat < .6f ? 4 : beat < .66f ? 2 : 0;
            // 嚼幾口歇一會
            case Art.Prop.Panda:
                return i.Startled <= 0 && i.Time % 3.6f is < 1.5f and var bite ? (int)(bite / .15f) % 2 : 0;
            default:
                return (int)(i.Time * (Wavy.TryGetValue(i.Prop, out var wave) ? wave.Rate : 14)) % Beats;
        }
    }

    public override void _Draw() { long t0 = System.Diagnostics.Stopwatch.GetTimestamp(); Draw0(); Perf.Drawn(GetType().Name, t0); }
    private void Draw0()
    {
        foreach (Item i in _items)
        {
            Vector2 at = i.Foot - new Vector2(16, 32), cell = Art.CellOf(i.Prop).Position;
            switch (i.Prop)
            {
                case Art.Prop.JadeRabbit:
                    // 藥杵是斜的，左邊兩欄下半是兔子的手，不跟著動
                    Part(new(0, 0, 18, 32));
                    Part(new(23, 0, 9, 32));
                    Part(new(18, 15, 2, 7));
                    Part(new(18, 22, 5, 10));
                    Lift(new(18, 6, 2, 9), i.Frame);
                    Lift(new(20, 6, 3, 16), i.Frame);
                    break;
                case Art.Prop.Panda:
                    Part(new(0, 16, 32, 16));
                    Lift(new(0, 3, 32, 13), i.Frame);
                    break;
                case Art.Prop.BambooFountain:
                    Part(new(0, 0, 32, 32));
                    Drop(16, 13, 7, 1);
                    break;
                case Art.Prop.SpringSpout:
                    Part(new(0, 0, 32, 32));
                    Drop(17, 14, 9, 2);
                    break;
                default:
                    Sway(Wavy[i.Prop].Rows, Wavy[i.Prop].Most);
                    break;
            }

            void Part(Rect2 part, int up = 0) =>
                DrawTextureRectRegion(Art.Scenery, new Rect2(at + part.Position - new Vector2(0, up), part.Size), new Rect2(cell + part.Position, part.Size), Faded);

            // 往上移，底下空出來的地方照原圖補滿
            void Lift(Rect2 part, int up)
            {
                Part(part, up);
                if (up > 0) Part(new(part.Position.X, part.End.Y - up, part.Size.X, up));
            }

            // 底下不動，愈往上偏得愈多，波往上走；偏移相同的幾列一起畫
            void Sway(int rows, float most)
            {
                Part(new(0, rows, 32, 32 - rows));
                int Shift(int y) => Mathf.RoundToInt(Mathf.Sin(y * .55f + i.Frame * Mathf.Tau / Beats) * most * Mathf.Min(1, (rows - y) / (rows * .4f)));
                for (int from = 0, y = 1; y <= rows; y++)
                {
                    if (y < rows && Shift(y) == Shift(from)) continue;
                    DrawTextureRectRegion(Art.Scenery, new Rect2(at + new Vector2(Shift(from), from), new(32, y - from)), new Rect2(cell + new Vector2(0, from), new(32, y - from)), Faded);
                    from = y;
                }
            }

            // 水柱裡一段亮光往下流
            void Drop(int x, int top, int length, int width)
            {
                int head = Mathf.Min(i.Frame, length), tail = Mathf.Max(0, i.Frame - 3);
                if (head > tail) DrawRect(new(at + new Vector2(x, top + tail), new(width, head - tail)), Faded);
            }
        }
    }
}
