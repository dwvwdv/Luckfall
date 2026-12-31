using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>結算的炸點：縮小的場地上標出這一局在哪裡炸中人、在哪裡中招，最常中招的一帶圈起來。</summary>
/// <param name="blows">這一局的每一次命中；自然爆竹的 By 是 -1。</param>
/// <param name="ours">這台裝置上的玩家與名字；好幾個人時各用各的顏色。觀戰時給空的，全部畫成中招。</param>
public sealed partial class BlastChart(ArenaMap map, IReadOnlyList<(Vec2 Pos, int By, int On)> blows, IReadOnlyList<(int Id, string Name)> ours) : Control
{
    private const int FontSize = 24, Gap = 16, Legend = 148;
    /// <summary>一帶是指多近、至少幾次才圈，太少次只是碰巧。</summary>
    private const float Near = 72;
    private const int WorthTelling = 3;
    private readonly Control _marks = new() { MouseFilter = MouseFilterEnum.Ignore };
    private MapCard.Thumb? _thumb;
    private int _cell;

    public BlastChart() : this(Maps.All[0], [], []) { }

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        AddChild(_marks);
        _marks.Draw += DrawMarks;
        Resized += Fit;
        Fit();
    }

    private void Fit()
    {
        int cell = (int)Math.Min((Size.X - Legend - Gap - 4) / 60, (Size.Y - 4) / map.Height);
        if (cell < 1) return;
        if (cell != _cell)
        {
            _cell = cell;
            _thumb?.QueueFree();
            AddChild(_thumb = new MapCard.Thumb(cell, map.Height) { Modulate = new(1, 1, 1, .8f) });
            _thumb.Show(map);
            MoveChild(_marks, -1);
            _marks.QueueRedraw();
        }
        // 標記和縮圖一起放在正中間
        _thumb!.Position = _marks.Position = new Vector2((Size.X - 60 * cell - 4 - Gap - Legend) / 2, (Size.Y - map.Height * cell - 4) / 2).Round();
    }

    private void DrawMarks()
    {
        if (_cell == 0) return;
        float scale = (float)_cell / ArenaMap.TileSize, left = 2 + (60 - map.Width) / 2 * _cell;
        // 事件記的已經是身體中間（PlayerMotion.Center），不必再往上移
        Vector2 At(Vec2 p) => new Vector2(left + p.X * scale, 2 + p.Y * scale).Round();
        bool Taken((Vec2 Pos, int By, int On) b) => ours.Count == 0 || ours.Any(o => o.Id == b.On);
        Color Hue(int id) => ours.Count > 1 ? Palette.Players[id] : Palette.Cinnabar;
        (Vec2 Pos, int By, int On)[] hits = [.. blows.Where(Taken)];
        Vec2[] hurt = [.. hits.Select(b => b.Pos)], landed = [.. blows.Where(b => !Taken(b) && ours.Any(o => o.Id == b.By)).Select(b => b.Pos)];

        // 圈是以那一次為中心、Near 為半徑數的，畫在同一個中心，圈外的才不會被數進「圈內」
        (Vec2 At, Vec2[] Near)? most = hurt.Length == 0 ? null : hurt.Select(p => (p, hurt.Where(q => p.DistanceTo(q) <= Near).ToArray())).MaxBy(c => c.Item2.Length);
        Vec2[] worst = most?.Near ?? [];
        bool telling = worst.Length >= WorthTelling;
        if (telling)
        {
            Vector2 middle = At(most!.Value.At);
            float ring = Math.Max(14, Near * scale + 6);
            _marks.DrawArc(middle, ring, 0, Mathf.Tau, 48, Palette.Ink, 7);
            _marks.DrawArc(middle, ring, 0, Mathf.Tau, 48, Palette.Paper, 3);
        }
        // 同一個地方好幾次會疊成一個，往旁邊挪開才數得出來
        List<Vector2> taken = [];
        foreach (Vec2 p in hurt) taken.Add(Free(At(p)));
        int crosses = taken.Count;
        foreach (Vec2 p in landed) taken.Add(Free(At(p)));
        for (int i = crosses; i < taken.Count; i++) Dot(taken[i]);
        for (int i = 0; i < crosses; i++) Cross(taken[i], Hue(hits[i].On));
        Vector2 Free(Vector2 at)
        {
            for (int k = 0; k < 24; k++)
            {
                Vector2 spot = (at + Vector2.FromAngle(k * 2.4f) * 5 * Mathf.Sqrt(k)).Round();
                if (taken.All(t => t.DistanceTo(spot) >= 9)) return spot;
            }
            return at;
        }

        // 說明寫在右邊，形狀不同，分不出紅綠的人也看得懂
        Font font = GetThemeDefaultFont();
        float x = 60 * _cell + 4 + Gap, y = 28;
        // 都是自己人對打時沒有別人可炸，不寫 0 次
        if (ours.Count == 1 || landed.Length > 0)
        {
            Dot(new(x + 8, y - 8));
            Write($"炸中 {landed.Length} 次", Palette.Ink);
        }
        foreach (var (id, name) in ours.Count > 1 ? ours : [(-1, "")])
        {
            Cross(new(x + 8, y - 8), id < 0 ? Palette.Cinnabar : Hue(id));
            Write(id < 0 ? $"中招 {hurt.Length} 次" : $"{name} {hits.Count(b => b.On == id)} 次", Palette.Ink);
        }
        if (telling)
        {
            _marks.DrawArc(new(x + 8, y - 8), 7, 0, Mathf.Tau, 24, Palette.Ink, 3);
            Write($"圈內 {worst.Length} 次", Palette.InkSoft);
        }

        void Write(string text, Color color, float indent = 28)
        {
            _marks.DrawString(font, new(x + indent, y), text, HorizontalAlignment.Left, -1, FontSize, color);
            y += 36;
        }
        void Dot(Vector2 at)
        {
            _marks.DrawRect(new Rect2(at - new Vector2(6, 6), new(12, 12)), Palette.Paper);
            _marks.DrawRect(new Rect2(at - new Vector2(4, 4), new(8, 8)), Palette.Jade);
        }
        void Cross(Vector2 at, Color ink)
        {
            foreach (var (color, width, reach) in ((Color, float, float)[])[(Palette.Paper, 8, 8), (ink, 4, 6)])
            {
                _marks.DrawLine(at - new Vector2(reach, reach), at + new Vector2(reach, reach), color, width);
                _marks.DrawLine(at + new Vector2(-reach, reach), at + new Vector2(reach, -reach), color, width);
            }
        }
    }
}
