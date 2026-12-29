using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>喊話的小氣泡，浮在名字上方，不蓋住任何人的名字。畫在世界座標，每人最多一個。</summary>
public sealed class ShoutBubbles
{
    private const float Life = 2.5f, Fade = .3f;
    private const int TextSize = 12, PadX = 7, Height = 21, Tail = 4;
    private readonly Dictionary<int, (string Text, float Since)> _shouts = [];
    private readonly Dictionary<int, Rect2> _names = [];
    private readonly List<Rect2> _taken = [];
    private readonly StyleBoxTexture _paper = Ui.Skin("plate", 0);

    public void Say(IReadOnlyList<Shout> shouts, float time)
    {
        foreach (Shout s in shouts) _shouts[s.PlayerId] = (Shouts.Lines[s.Line], time);
    }

    /// <summary>打字聊天的內容；太長時只冒前幾個字，全文在左下角。</summary>
    public void Say(int playerId, string text, float time)
    {
        const int longest = 14;
        _shouts[playerId] = (text.Length > longest ? text[..longest] + "…" : text, time);
    }

    /// <summary>每一幀畫名字時回報位置，氣泡據此避開。</summary>
    public void Avoid(int playerId, Rect2 name) => _names[playerId] = name;
    /// <summary>這個人現在看不到，氣泡不能洩漏他在哪裡。</summary>
    public void Forget(int playerId) => _names.Remove(playerId);

    public void Draw(CanvasItem c, Font font, Rect2 view, float time)
    {
        _taken.Clear();
        _taken.AddRange(_names.Values);
        foreach (var (id, (text, since)) in _shouts.OrderBy(s => s.Key))
        {
            float left = since + Life - time;
            // 畫面外的人不顯示
            if (left <= 0 || !_names.TryGetValue(id, out Rect2 name) || !view.Intersects(name)) continue;
            float width = font.GetStringSize(text, HorizontalAlignment.Left, -1, TextSize).X + PadX * 2;
            float middle = name.GetCenter().X;
            var size = new Vector2(width, Height);
            float x = Mathf.Round(Mathf.Clamp(middle - width / 2, view.Position.X + 2, view.End.X - width - 2));
            Rect2 box = Settle(new(new(x, name.Position.Y - Height - Tail), size), up: true);
            // 頭上沒有空間就改放腳下
            bool above = box.Position.Y >= view.Position.Y + 2;
            if (!above) box = Settle(new(new(x, name.End.Y + 38), size), up: false);
            _taken.Add(box);

            // 字用名字的顏色，擠在一起往上疊時也認得出是誰
            float alpha = Mathf.Min(1, left / Fade);
            // 介面圖已放大兩倍，世界座標又放大兩倍，所以縮一半畫
            _paper.ModulateColor = new(1, 1, 1, alpha);
            c.DrawSetTransform(box.Position, 0, Vector2.One * .5f);
            c.DrawStyleBox(_paper, new(Vector2.Zero, size * 2));
            c.DrawSetTransform(Vector2.Zero);
            DrawTail(c, new(Mathf.Round(Mathf.Clamp(middle, box.Position.X + 8, box.End.X - 8)), above ? box.End.Y : box.Position.Y), above ? 1 : -1, alpha);
            c.DrawString(font, new(box.Position.X + PadX, box.Position.Y + 15), text, HorizontalAlignment.Left, -1, TextSize, new Color(Palette.Players[id].Darkened(.3f), alpha));
        }
    }

    /// <summary>撞到名字或別的氣泡就繼續往外挪。</summary>
    private Rect2 Settle(Rect2 box, bool up)
    {
        for (int i = 0; i < _taken.Count; i++)
        {
            // 尖角也算在內
            if (!box.GrowIndividual(0, up ? 0 : Tail, 0, up ? Tail : 0).Intersects(_taken[i])) continue;
            box.Position = new(box.Position.X, up ? _taken[i].Position.Y - Height - Tail : _taken[i].End.Y + Tail);
            i = -1;
        }
        return box;
    }

    /// <summary>指向說話者的尖角，從紙牌邊框接出去。</summary>
    private static void DrawTail(CanvasItem c, Vector2 root, int dir, float alpha)
    {
        for (int i = -1; i < Tail; i++)
        {
            int half = Tail - 1 - Math.Max(i, 0);
            float y = root.Y + (dir > 0 ? i : -i - 1);
            c.DrawRect(new(root.X - half - 1, y, half * 2 + 3, 1), new Color(Palette.Ink, alpha));
            if (i < Tail - 1) c.DrawRect(new(root.X - half, y, half * 2 + 1, 1), new Color(Palette.Paper, alpha));
        }
    }
}
