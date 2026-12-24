using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>選場地用的縮圖與一句特色。縮圖直接由地圖資料畫出，改地圖時不必另外更新圖片。</summary>
public partial class MapCard : HBoxContainer
{
    // 順序與 Maps.All 相同
    private static readonly string[] Blurbs =
    [
        "平台分布平均，適合熟悉操作",
        "地面會滾，把爆竹送進人堆",
        "九層高塔，人和爆竹都能乘風而上",
        "兩側岩壁有密道相通",
        "踩上大鼓，一次彈上兩層",
        "四層都很近，適合四人混戰",
        "左右戲門相通，大鼓上二樓，適合少人",
        "地面往中央滾，兩道熱氣直上頂層，適合八人",
    ];
    private readonly Thumb _thumb = new();
    private readonly Label _blurb = Ui.Text("", 24, Palette.InkSoft);

    public override void _Ready()
    {
        AddThemeConstantOverride("separation", 16);
        AddChild(_thumb);
        _blurb.AutowrapMode = TextServer.AutowrapMode.Arbitrary;
        _blurb.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _blurb.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        AddChild(_blurb);
    }

    /// <param name="index">地圖編號；負數代表隨機。</param>
    public void Show(int index)
    {
        _blurb.Text = index < 0 ? "每一局隨機挑一張場地" : Blurbs[index];
        _thumb.Map = index < 0 ? null : Maps.All[index];
        _thumb.QueueRedraw();
    }

    private partial class Thumb : Control
    {
        /// <summary>一格畫成幾個像素。畫框大小固定，比框高的地圖裁掉最上面幾格，不縮小以免變糊。</summary>
        private const int Cell = 3;
        private static readonly Vector2 Frame = new(60 * Cell, 34 * Cell);
        public ArenaMap? Map;

        public Thumb()
        {
            CustomMinimumSize = Frame + new Vector2(4, 4);
            SizeFlagsVertical = SizeFlags.ShrinkCenter;
            ClipContents = true;
        }

        public override void _Draw()
        {
            DrawRect(new Rect2(default, Frame + new Vector2(4, 4)), Palette.Ink);
            var inner = new Rect2(new(2, 2), Frame);
            if (Map == null)
            {
                DrawRect(inner, Palette.PaperShade);
                Font font = GetThemeDefaultFont();
                Vector2 size = font.GetStringSize("?", HorizontalAlignment.Left, -1, 72);
                DrawString(font, (inner.GetCenter() + new Vector2(-size.X / 2, 26)).Round(), "?", HorizontalAlignment.Left, -1, 72, Palette.InkSoft);
                return;
            }
            Art.Theme theme = Art.ThemeOf(Map);
            Vector2 art = theme.Backdrop.GetSize();
            // 等比裁切遠景填滿畫框
            float height = art.X * Frame.Y / Frame.X;
            DrawTextureRectRegion(theme.Backdrop, inner, new Rect2(0, art.Y - height, art.X, height));
            // 夜景太暗，墨線畫上去看不見，改用紙色
            Color line = IsDark(theme.Backdrop) ? Palette.PaperShade : Palette.Ink;
            int hidden = Math.Max(0, Map.Height - 34), pad = Math.Max(0, 34 - Map.Height), left = (60 - Map.Width) / 2;
            for (int y = hidden; y < Map.Height; y++)
                for (int x = 0; x < Map.Width; x++)
                {
                    var cell = new Rect2(2 + (x + left) * Cell, 2 + (y - hidden + pad) * Cell, Cell, Cell);
                    if (Map.WindAt(x, y)) DrawRect(cell, new Color(1, 1, 1, .55f));
                    switch (Map.At(x, y))
                    {
                        case Tile.Solid: DrawRect(cell, Map.BeltAt(x, y) != 0 || Map.PassageAt(x, y) ? Palette.Gold : line); break;
                        case Tile.OneWay: DrawRect(cell with { Size = new(Cell, 2) }, line); break;
                        case Tile.Drum: DrawRect(cell, Palette.Cinnabar); break;
                    }
                }
        }

        private static bool IsDark(Texture2D backdrop)
        {
            Image image = backdrop.GetImage();
            if (image.IsCompressed()) image.Decompress();
            image.Resize(1, 1, Image.Interpolation.Trilinear);
            return image.GetPixel(0, 0).Luminance < .35f;
        }
    }
}
