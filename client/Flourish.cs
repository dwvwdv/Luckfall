using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>戴著稱號的人，爆竹會炸出那個稱號的花樣，朋友一看就知道是誰炸的。純裝飾，不影響玩法。</summary>
public static class Flourish
{
    public const int Size = 9;
    private static readonly Texture2D Sheet = GD.Load<Texture2D>("res://assets/fx/flourish.png");
    /// <summary>圖的順序，見 tools/make_fx.py 的 flourish。</summary>
    private static readonly string[] Order = [Titles.Peaceful, Titles.Lucky, Titles.Bomber, Titles.Unlucky, Titles.Passing, Titles.Collector, Titles.Tourist, .. Titles.Mastery.Take(4), Titles.Conqueror, Titles.Mastery[4], Titles.Champion, Titles.Versatile, .. Titles.Mastery.Skip(5)];

    /// <summary>這個稱號是第幾格；沒戴就是空的。</summary>
    public static int? Of(string title) => Array.IndexOf(Order, title) is >= 0 and var i ? i : null;

    public static Rect2 Region(int frame) => new(frame * Size, 0, Size, Size);

    public static void Draw(CanvasItem c, int frame, Vector2 center, float alpha) =>
        c.DrawTextureRectRegion(Sheet, new Rect2((center - Vector2.One * Size / 2).Round(), Vector2.One * Size), Region(frame), new Color(1, 1, 1, alpha));

    /// <summary>稱號簿裡擺在名稱前面的小圖。</summary>
    public static TextureRect Picture(string title) => Ui.Picture(Texture(title), 2);

    public static AtlasTexture Texture(string title) => new() { Atlas = Sheet, Region = Region(Of(title) ?? 0) };
}
