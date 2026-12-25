using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>選場地用的縮圖與一句特色。縮圖直接由地圖資料畫出，改地圖時不必另外更新圖片。</summary>
public partial class MapCard : HBoxContainer
{
    // 順序與 Maps.All 相同
    private static readonly string[] Blurbs =
    [
        "平台分布平均，中央香煙可直上頂層",
        "地面會滾，把爆竹送進人堆，踩布棚彈上樓",
        "八層高塔，乘風直上，山頂還有橫風",
        "岩壁密道相通，底層是暗河，順著洞風能上頂",
        "水裡跳得更高，大鼓與江風帶你上樓",
        "送菜道樓上往內、樓下往外，四層都很近",
        "左右戲門相通，大鼓上二樓，適合少人",
        "地面往中央滾，兩道熱氣直上頂層，適合八人",
        "江面結冰煞不住腳，爆竹也會一路滑出去",
        "上層的風往內吹、中層往外吹，順風拋得更遠",
        "整張場地都在眼前，兩、三人對打最熱鬧",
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
        _blurb.Text = index < 0 ? "每一局隨機挑一張場地" : Blurb(index);
        _thumb.Show(index < 0 ? null : Maps.All[index]);
    }

    public static string Blurb(int index) => Blurbs[index];

    public partial class Thumb : Control
    {
        /// <summary>一格畫成幾個像素。畫框大小固定，比框高的地圖裁掉最上面幾格，不縮小以免變糊。</summary>
        private const int Cell = 3;
        private static readonly Vector2 Frame = new(60 * Cell, 34 * Cell);
        private ArenaMap? _map;

        public Thumb()
        {
            CustomMinimumSize = Frame + new Vector2(4, 4);
            SizeFlagsVertical = SizeFlags.ShrinkCenter;
            ClipContents = true;
        }

        /// <param name="map">沒有就畫問號。</param>
        public void Show(ArenaMap? map)
        {
            if (_map == map) return;
            _map = map;
            QueueRedraw();
        }

        public override void _Draw()
        {
            DrawRect(new Rect2(default, Frame + new Vector2(4, 4)), Palette.Ink);
            var inner = new Rect2(new(2, 2), Frame);
            if (_map == null)
            {
                DrawRect(inner, Palette.PaperShade);
                Font font = GetThemeDefaultFont();
                Vector2 size = font.GetStringSize("?", HorizontalAlignment.Left, -1, 72);
                DrawString(font, (inner.GetCenter() + new Vector2(-size.X / 2, 26)).Round(), "?", HorizontalAlignment.Left, -1, 72, Palette.InkSoft);
                return;
            }
            Art.Theme theme = Art.ThemeOf(_map);
            Vector2 art = theme.Backdrop.GetSize();
            // 等比裁切遠景填滿畫框
            float height = art.X * Frame.Y / Frame.X;
            DrawTextureRectRegion(theme.Backdrop, inner, new Rect2(0, art.Y - height, art.X, height));
            // 夜景太暗，墨線畫上去看不見，改用紙色
            Color line = IsDark(theme.Backdrop) ? Palette.PaperShade : Palette.Ink;
            int hidden = Math.Max(0, _map.Height - 34), pad = Math.Max(0, 34 - _map.Height), left = (60 - _map.Width) / 2;
            for (int y = hidden; y < _map.Height; y++)
                for (int x = 0; x < _map.Width; x++)
                {
                    var cell = new Rect2(2 + (x + left) * Cell, 2 + (y - hidden + pad) * Cell, Cell, Cell);
                    if (_map.WindAt(x, y)) DrawRect(cell, new Color(1, 1, 1, .55f));
                    if (_map.GustAt(x, y) != 0 && (x + y) % 4 != 0) DrawRect(cell with { Size = new(Cell, 1) }, new Color(1, 1, 1, .7f));
                    if (_map.WaterAt(x, y)) DrawRect(cell, new Color(WaterView.Water, .75f));
                    switch (_map.At(x, y))
                    {
                        case Tile.Solid: DrawRect(cell, _map.IceAt(x, y) ? ArenaView.Ice : _map.BeltAt(x, y) != 0 || _map.PassageAt(x, y) ? Palette.Gold : line); break;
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
