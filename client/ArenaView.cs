using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>靜態場地，只畫一次。</summary>
public partial class ArenaView(ArenaMap map) : Node2D
{
    private readonly Texture2D _tiles = Art.ThemeOf(map).Tiles;
    private const int S = ArenaMap.TileSize;

    public ArenaView() : this(Maps.Courtyard) { }

    public override void _Draw()
    {
        DrawDecor();
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
            {
                Tile tile = map.At(x, y);
                if (tile == Tile.Solid) DrawSolid(x, y);
                else if (tile == Tile.OneWay)
                {
                    bool left = map.At(x - 1, y) == Tile.OneWay, right = map.At(x + 1, y) == Tile.OneWay;
                    Blit(x, y, !left ? 5 : !right ? 7 : 6);
                }
            }
        // 場外（右側留給排行榜的空間）
        // 沿用牆面圖塊再壓暗，看起來是同一座牆往外延伸
        for (int y = 0; y < map.Height; y++)
            for (int x = map.Width; x < map.Width + 10; x++) Blit(x, y, (x * 7 + y * 13 + x * y) % 4);
        DrawRect(new Rect2(map.PixelWidth, 0, 400, map.PixelHeight), new Color(Palette.Ink, .6f));
    }

    private void Blit(int x, int y, int cell) =>
        DrawTextureRectRegion(_tiles, new Rect2(x * S, y * S, S, S), new Rect2(cell * S, 0, S, S));

    private void DrawSolid(int x, int y)
    {
        Blit(x, y, (x * 7 + y * 13 + x * y) % 4);
        var at = new Vector2(x * S, y * S);
        if (map.At(x - 1, y) != Tile.Solid) DrawRect(new Rect2(at, new(1, S)), Palette.Ink);
        if (map.At(x + 1, y) != Tile.Solid) DrawRect(new Rect2(at + new Vector2(S - 1, 0), new(1, S)), Palette.Ink);
        if (map.At(x, y + 1) != Tile.Solid) DrawRect(new Rect2(at + new Vector2(0, S - 1), new(S, 1)), Palette.Ink);
        if (map.At(x, y - 1) != Tile.Solid) Blit(x, y, 4);
    }

    /// <summary>擺飾由地形推算：平台兩端下方掛燈籠，地面空曠處擺石獅、香爐等。純裝飾，不影響碰撞。</summary>
    private void DrawDecor()
    {
        Art.Prop[] ground = [Art.Prop.Lion, Art.Prop.Bonsai, Art.Prop.Burner, Art.Prop.Urn, Art.Prop.Banner, Art.Prop.Censer];
        int floor = map.Height - 2;
        for (int x = 3, i = 0; x < map.Width / 2; x += 5, i++)
        {
            Art.DrawProp(this, ground[i % ground.Length], new((x + .5f) * S, floor * S));
            Art.DrawProp(this, ground[i % ground.Length], new((map.Width - x - .5f) * S, floor * S));
        }
        for (int y = 0; y < map.Height; y++)
            for (int x = 1; x < map.Width - 1; x++)
            {
                if (map.At(x, y) != Tile.OneWay) continue;
                bool end = map.At(x - 1, y) != Tile.OneWay || map.At(x + 1, y) != Tile.OneWay;
                int inward = map.At(x - 1, y) != Tile.OneWay ? 1 : -1;
                if (end && y % 4 == 0) Art.DrawProp(this, Art.Prop.Lantern, new((x + inward + .5f) * S, y * S + 5), hanging: true);
            }
    }
}

/// <summary>遠景，隨鏡頭緩慢移動。</summary>
public partial class Backdrop(ArenaMap map) : Node2D
{
    private readonly Art.Theme _theme = Art.ThemeOf(map);
    private const float Parallax = .3f;
    private Vector2 _size;

    public Backdrop() : this(Maps.Courtyard) { }

    public void Follow(Vector2 center, Vector2 view)
    {
        Vector2 corner = center - view / 2;
        // 鏡頭越高，山越往下沉
        float sink = Mathf.Max(0, map.PixelHeight - view.Y - corner.Y) * Parallax * .5f;
        Position = new Vector2(corner.X - corner.X * Parallax, corner.Y + sink).Round();
        if (_size == view) return;
        _size = view;
        QueueRedraw();
    }

    public override void _Draw()
    {
        Vector2 art = _theme.Backdrop.GetSize();
        float scale = Mathf.Max(1, Mathf.Ceil(_size.Y / art.Y));
        art *= scale;
        DrawRect(new Rect2(-20, -400, art.X * 3, 400 + art.Y + 20), _theme.Sky);
        // 左右交替鏡射，接縫處自然連續
        for (int i = 0; i < 3; i++)
            DrawTextureRect(_theme.Backdrop, new Rect2(i * art.X, 0, i % 2 == 1 ? -art.X : art.X, art.Y), false);
    }
}
