using Godot;

namespace Luckfall.Client;

/// <summary>結算的氣運走勢：每秒記一次，畫成一條條折線，看得出是哪一段被翻盤。</summary>
/// <param name="all">每次記錄時各條線的氣運；最後一筆是結算的數字。</param>
/// <param name="seconds">從第一筆到最後一筆經過多久。</param>
/// <param name="lines">每條線的名字與顏色，順序與每筆記錄相同。</param>
/// <param name="mine">要畫粗的那一條；觀戰時為 -1。</param>
public sealed partial class LuckChart(IReadOnlyList<int[]> all, int seconds, (string Name, Color Color)[] lines, int mine) : Control
{
    /// <summary>存成圖片時，自己那條線原本寫「你」的改寫這個名字；null 照原本的寫。分隊時線是隊名，不換。</summary>
    public string? Told
    {
        get;
        set { field = value; QueueRedraw(); }
    }

    private const int FontSize = 24, Left = 60, Right = 132, Top = 14, Bottom = 40, RowGap = 28;
    private const float DrawSeconds = 1.2f;
    /// <summary>點太密會擠成一團鋸齒，整場最多取這麼多點。</summary>
    private const int Points = 50;
    /// <summary>氣運散落再撿起來大約花這麼久，算成同一次漲跌。</summary>
    private const int SwingSeconds = 3, WorthTelling = 20;
    private readonly int[][] _samples = all.Count <= Points ? [.. all] : [.. Enumerable.Range(0, Points).Select(i => all[i * (all.Count - 1) / (Points - 1)])];
    private float _shown;

    public LuckChart() : this([], 0, [], -1) { }

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        // 每次翻到這一頁都重新畫一次，由左到右像重演一遍
        VisibilityChanged += () => _shown = 0;
    }

    public override void _Process(double delta)
    {
        if (!Visible || _shown >= 1) return;
        _shown = Mathf.Min(1, _shown + (float)delta / DrawSeconds);
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (_samples.Length < 2) return;
        Font font = GetThemeDefaultFont();
        var plot = new Rect2(Left, Top, Size.X - Left - Right, Size.Y - Top - Bottom);
        int low = _samples.Min(s => s.Min()), high = Math.Max(_samples.Max(s => s.Max()), low + 10);
        int step = Step(high - low);
        (low, high) = (low / step * step, (high + step - 1) / step * step);
        float Y(float luck) => Mathf.Round(plot.End.Y - (luck - low) / (high - low) * plot.Size.Y);
        float X(float sample) => Mathf.Round(plot.Position.X + sample / (_samples.Length - 1) * plot.Size.X);

        for (int luck = low; luck <= high; luck += step)
        {
            DrawRect(new Rect2(plot.Position.X, Y(luck) - 1, plot.Size.X, 2), Palette.PaperShade);
            DrawString(font, new(0, Y(luck) + 8), $"{luck}", HorizontalAlignment.Right, Left - 10, FontSize, Palette.InkSoft);
        }
        // 開始、一半、結束；整場多長一眼就知道
        foreach (int half in (int[])[0, 1, 2])
        {
            int at = seconds * half / 2;
            DrawString(font, new(X((_samples.Length - 1) * half / 2f) - 40, Size.Y - 8), $"{at / 60}:{at % 60:00}", HorizontalAlignment.Center, 80, FontSize, Palette.InkSoft);
        }

        float until = _shown * (_samples.Length - 1);
        // 自己的最後畫，才不會被別人蓋住
        foreach (int i in Enumerable.Range(0, lines.Length).OrderBy(i => i == mine))
        {
            var path = new List<Vector2>();
            for (int k = 0; k <= (int)until; k++) path.Add(new(X(k), Y(_samples[k][i])));
            int next = Math.Min((int)until + 1, _samples.Length - 1);
            path.Add(new(X(until), Y(Mathf.Lerp(_samples[(int)until][i], _samples[next][i], until - (int)until))));
            if (i == mine) DrawPolyline([.. path], Palette.Ink, 10);
            DrawPolyline([.. path], lines[i].Color, i == mine ? 6 : 3);
            Vector2 tip = path[^1];
            DrawRect(new Rect2(tip - new Vector2(5, 5), new(10, 10)), i == mine ? Palette.Ink : lines[i].Color);
            DrawRect(new Rect2(tip - new Vector2(3, 3), new(6, 6)), lines[i].Color);
        }
        if (_shown < 1) return;
        if (mine >= 0)
        {
            Mark(Swing(-1), Palette.Cinnabar);
            Mark(Swing(1), Palette.Jade);
        }
        // 圓點落在線上，數字寫在外側：跌的在下、漲的在上，貼著邊時往裡面收
        void Mark((int At, int By) swing, Color color)
        {
            if (swing.By == 0) return;
            float sample = swing.At * (_samples.Length - 1f) / (all.Count - 1);
            int from = Math.Min((int)sample, _samples.Length - 2);
            var at = new Vector2(X(sample), Y(Mathf.Lerp(_samples[from][mine], _samples[from + 1][mine], sample - from)));
            string text = $"{swing.By:+0;-0}";
            float width = font.GetStringSize(text, HorizontalAlignment.Left, -1, FontSize).X;
            var spot = new Vector2(Mathf.Clamp(at.X - width / 2, plot.Position.X + 4, plot.End.X - width - 4), Mathf.Clamp(at.Y + (swing.By < 0 ? 34 : -16), plot.Position.Y + 22, plot.End.Y - 4));
            DrawRect(new Rect2(at - new Vector2(8, 8), new(16, 16)), Palette.Ink);
            DrawRect(new Rect2(at - new Vector2(5, 5), new(10, 10)), color);
            DrawStringOutline(font, spot, text, HorizontalAlignment.Left, -1, FontSize, 12, Palette.Paper);
            DrawString(font, spot, text, HorizontalAlignment.Left, -1, FontSize, color);
        }
        // 名字寫在線的右端，氣運相近時往下讓開；碰到底就整串往上推，不蓋到時間
        int[] order = [.. Enumerable.Range(0, lines.Length).OrderByDescending(i => _samples[^1][i])];
        var rows = new float[order.Length];
        for (int k = 0; k < order.Length; k++) rows[k] = Math.Max(Y(_samples[^1][order[k]]), k == 0 ? Top : rows[k - 1] + RowGap);
        for (int k = order.Length - 1; k >= 0; k--) rows[k] = Math.Min(rows[k], k == order.Length - 1 ? plot.End.Y : rows[k + 1] - RowGap);
        for (int k = 0; k < order.Length; k++)
        {
            var line = lines[order[k]];
            DrawLine(new(plot.End.X + 7, Y(_samples[^1][order[k]])), new(plot.End.X + 20, rows[k]), line.Color, 2);
            DrawString(font, new(plot.End.X + 26, rows[k] + 8), Fit(font, order[k] == mine && line.Name == "你" && Told is { } told ? told : line.Name), HorizontalAlignment.Left, -1, FontSize, line.Color);
        }
    }

    /// <summary>自己的氣運在 <see cref="SwingSeconds"/> 秒內漲或跌得最多的那一次；不夠大就是 0。</summary>
    /// <param name="sign">1 找漲最多，-1 找跌最多。</param>
    private (int At, int By) Swing(int sign)
    {
        (int At, int By) best = default;
        for (int i = SwingSeconds; i < all.Count; i++)
        {
            int by = all[i][mine] - all[i - SwingSeconds][mine];
            if (by * sign > best.By * sign) best = (i, by);
        }
        return Math.Abs(best.By) >= WorthTelling ? best : default;
    }

    /// <summary>橫線大約四到六條，數字取整。</summary>
    private static int Step(int range) => ((int[])[5, 10, 20, 50, 100, 200, 500]).First(s => range / s <= 5 || s == 500);

    private static string Fit(Font font, string name)
    {
        float Wide(string text) => font.GetStringSize(text, HorizontalAlignment.Left, -1, FontSize).X;
        if (Wide(name) <= Right - 26) return name;
        while (name.Length > 1 && Wide(name + "…") > Right - 26) name = name[..^1];
        return name + "…";
    }
}
