using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>場地的縮圖與一句特色。縮圖直接由地圖資料畫出，改地圖時不必另外更新圖片。</summary>
public static partial class MapCard
{
    // 順序與 Maps.All 相同
    private static readonly string[] Blurbs =
    [
        "三道香煙帶你上樓，中央那道直上頂層",
        "地面與屋簷會滾，把爆竹送進人堆，踩布棚上樓",
        "八層高塔，乘風直上，山頂還有橫風",
        "岩壁密道相通，底層是暗河，順著洞風能上頂",
        "水裡跳得更高，大鼓與江風帶你上樓",
        "送菜道樓上往內、樓下往外，屏風擋得住爆炸",
        "左右戲門相通，大鼓上二樓，屏風擋得住爆炸",
        "地面往中央滾，兩道熱氣直上頂層，適合八人",
        "江面結冰煞不住腳，爆竹也會一路滑出去",
        "上層風往內、中層往外，乘風或踩戰鼓上樓",
        "整張場地都在眼前，兩、三人對打最熱鬧",
        "曬著的染布擋得住爆炸，踩染缸或乘風上樓",
        "竹台高低錯落，踩竹床上樓，林梢有橫風",
        "街門相通，爆竹往牌樓下滾，兩、三人對打最熱鬧",
        "整張在水底，跳得高、落得慢，順著氣泡上樓",
        "間歇泉每隔幾秒一起噴，把人和爆竹沖上屋頂",
        "雲台每隔幾秒會散開，中央兩道氣流送你上樓",
    ];

    public static string Blurb(int index) => Blurbs[index];

    /// <summary>自己指定的場地不適合這個人數時改寫這一句；隨機與輪替本來就會避開。</summary>
    /// <param name="random">不指定場地的那個選項叫什麼；換不了場地的人給 null，只說人數不合。</param>
    public static string Misfit(ArenaMap map, int players, string? random) =>
        players < 2 || !Maps.All.Contains(map) || Maps.Suits(map, players) ? "" : $"{players} 個人打{(players <= 3 ? "偏空" : "很擠")}{(random != null ? $"，選「{random}」會挑適合的" : "")}";

    /// <summary>不是內建的場地沒有寫好的說明，改列出有哪些機關。</summary>
    public static string Gimmicks(ArenaMap map)
    {
        string all = string.Concat(map.Rows);
        string[] found = [.. new (string Chars, string Name)[]
        {
            ("O", "大鼓"), ("^", map.Sunken ? "氣泡柱" : "上升氣流"), ("><", "滾貨道"), ("@", "密道"), ("~", "冰面"), ("w", map.Sunken ? "整張在水底" : "水"), ("!", "間歇泉"), ("*", "雲台"), ("{}", "橫風"), ("|", "屏風"),
        }.Where(g => all.AsSpan().ContainsAny(g.Chars)).Select(g => g.Name)];
        return found.Length == 0 ? "沒有機關，純比身手" : $"這張有：{string.Join("、", found)}";
    }

    private static PanelContainer? _peek;

    /// <summary>選到或指到這顆按鈕時，在上方浮出那張場地的縮圖與特色；離開就收起來。一次只開一張，滑鼠與鍵盤停在不同按鈕時看最後動的那個。</summary>
    public static void PeekFrom(Button button, int index)
    {
        PanelContainer? card = null;
        void Close()
        {
            if (card != null && _peek == card) { card.QueueFree(); _peek = null; }
            card = null;
        }
        // 紙牌關掉時一起消失，不要留著已經釋放的
        button.TreeExiting += Close;
        void Open()
        {
            if (card != null && _peek == card) return;
            _peek?.QueueFree();
            var thumb = new Thumb { SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter };
            thumb.Show(Maps.All[index]);
            var box = new VBoxContainer();
            box.AddThemeConstantOverride("separation", 8);
            box.AddChild(thumb);
            box.AddChild(Ui.Centered(Blurb(index), 24, Palette.Ink));
            card = Ui.Plate(box);
            // 脫離版面，紙牌才不會被撐開；不擋滑鼠，否則會在按鈕邊緣一閃一閃
            (card.TopLevel, card.ZIndex, card.MouseFilter) = (true, 2, Control.MouseFilterEnum.Ignore);
            box.MouseFilter = Control.MouseFilterEnum.Ignore;
            _peek = card;
            button.AddChild(card);
            Place();
        }
        // 旁邊的字變長變短時整列會重新置中，按鈕跟著移，開著的小卡也要跟上
        void Place()
        {
            if (card == null || _peek != card) return;
            Rect2 from = button.GetGlobalRect();
            Vector2 size = card.GetCombinedMinimumSize(), screen = button.GetViewportRect().Size;
            float above = from.Position.Y - size.Y - 8;
            // 上面放不下就放到按鈕下面
            float y = above >= 8 ? above : Mathf.Min(from.End.Y + 8, screen.Y - size.Y - 8);
            card.Position = new Vector2(Mathf.Clamp(from.GetCenter().X - size.X / 2, 8, screen.X - size.X - 8), y).Round();
        }
        button.ItemRectChanged += Place;
        button.FocusEntered += Open;
        button.MouseEntered += Open;
        button.FocusExited += Close;
        button.MouseExited += () => { if (!button.HasFocus()) Close(); };
    }

    public partial class Thumb : Control
    {
        /// <summary>一格畫成幾個像素。畫框大小固定，比框高的地圖裁掉最上面幾格，不縮小以免變糊。</summary>
        private readonly int Cell, Tall;
        private Vector2 Frame => new(60 * Cell, Tall * Cell);
        private ArenaMap? _map;
        /// <summary>沒有地圖時畫的字。</summary>
        public string Mark { private get; init; } = "?";

        public Thumb() : this(3) { }

        /// <param name="tall">畫框高幾格。</param>
        public Thumb(int cell, int tall = 34)
        {
            (Cell, Tall) = (cell, tall);
            MouseFilter = MouseFilterEnum.Ignore;
            CustomMinimumSize = Frame + new Vector2(4, 4);
            SizeFlagsVertical = SizeFlags.ShrinkCenter;
            ClipContents = true;
        }

        /// <summary>蓋在右上角的一個字的印章；沒有就不蓋。</summary>
        public string Seal { private get; init; } = "";
        /// <summary>學會這張場地的絕活，左上角也蓋個章。</summary>
        public bool Skilled { private get; set { field = value; QueueRedraw(); } }
        /// <summary>絕活練熟了，章換成金色。</summary>
        public bool Expert { private get; set { field = value; QueueRedraw(); } }
        /// <summary>今天為什麼該去這張場地：「差事」或節日名，左下角蓋章；沒有就不蓋。</summary>
        public string Reason { private get; init; } = "";
        /// <summary>選「隨機」時不會抽到，畫淡一點，右下角蓋章。</summary>
        public bool Skipped { get; set { field = value; QueueRedraw(); } }

        /// <param name="map">沒有就畫 <see cref="Mark"/>。</param>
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
                Vector2 size = font.GetStringSize(Mark, HorizontalAlignment.Left, -1, 24 * Cell);
                DrawString(font, (inner.GetCenter() + new Vector2(-size.X / 2, 26 * Cell / 3)).Round(), Mark, HorizontalAlignment.Left, -1, 24 * Cell, Palette.InkSoft);
                return;
            }
            Art.Theme theme = Art.ThemeOf(_map);
            Vector2 art = theme.Backdrop.GetSize();
            bool night = _map.Sky == Weather.Night && Skies.On(_map) == Weather.Night;
            // 等比裁切遠景填滿畫框
            float height = art.X * Frame.Y / Frame.X;
            DrawTextureRectRegion(theme.Backdrop, inner, new Rect2(0, art.Y - height, art.X, height), night ? Skies.Tint(Weather.Night) : null);
            // 夜景與室內太暗，墨線畫上去看不清楚，改用紙色
            Color line = night || IsDark(theme.Backdrop) ? Palette.PaperShade : Palette.Ink;
            int hidden = Math.Max(0, _map.Height - Tall), pad = Math.Max(0, Tall - _map.Height), left = (60 - _map.Width) / 2;
            for (int y = hidden; y < _map.Height; y++)
                for (int x = 0; x < _map.Width; x++)
                {
                    var cell = new Rect2(2 + (x + left) * Cell, 2 + (y - hidden + pad) * Cell, Cell, Cell);
                    if (_map.WindAt(x, y)) DrawRect(cell, new Color(1, 1, 1, _map.Sunken ? .3f : .55f));
                    if (_map.GeyserAt(x, y) && (x + y) % 2 == 0) DrawRect(cell, new Color(WaterView.Foam, .85f));
                    if (_map.GustAt(x, y) != 0 && (x + y) % 4 != 0) DrawRect(cell with { Size = new(Cell, 1) }, new Color(1, 1, 1, .7f));
                    if (_map.WaterAt(x, y)) DrawRect(cell, new Color(WaterView.Water, _map.Sunken ? .3f : .75f));
                    if (_map.Screens.Any(s => ArenaMap.ToTile(s.X) == x && Math.Abs(s.Y - (y + .5f) * ArenaMap.TileSize) < ArenaMap.ScreenRows * ArenaMap.TileSize / 2f))
                        DrawRect(new Rect2(cell.Position + new Vector2(Cell / 2, 0), 1, Cell), Palette.Cinnabar);
                    switch (_map.At(x, y))
                    {
                        case Tile.Solid: DrawRect(cell, _map.IceAt(x, y) ? ArenaView.Ice : _map.BeltAt(x, y) != 0 || _map.PassageAt(x, y) ? Palette.Gold : line); break;
                        case Tile.OneWay: DrawRect(cell with { Size = new(Cell, Cell - 1) }, _map.CloudAt(x, y) ? new Color(1, 1, 1, .9f) : line); break;
                        case Tile.Drum: DrawRect(cell, Palette.Cinnabar); break;
                    }
                }
            if (Skipped)
            {
                DrawRect(inner, new Color(Palette.Paper, .6f));
                Stamp("不抽", new(Frame.X - 28, Frame.Y - 16), Palette.InkSoft);
            }
            if (Seal != "") Stamp(Seal, new(Frame.X - 16, 2), Palette.Cinnabar);
            if (Skilled) Stamp("絕", new(2, 2), Expert ? Palette.Gold : Palette.Jade);
            if (Reason != "") Stamp(Reason, new(2, Frame.Y - 16), Palette.Cinnabar);
        }

        private void Stamp(string text, Vector2 at, Color color)
        {
            var seal = new Rect2(at, 6 + 12 * text.Length, 18);
            DrawRect(seal, Palette.Paper);
            DrawRect(seal.Grow(-1), color);
            DrawString(GetThemeDefaultFont(), seal.Position + new Vector2(3, 13), text, HorizontalAlignment.Left, -1, 12, Palette.Paper);
        }

        private static readonly Dictionary<string, bool> Darkness = [];

        /// <summary>平均亮度要自己取樣：縮成一個像素只會看到其中一小塊，雲海那輪月亮就會讓整張夜景算成亮的。</summary>
        private static bool IsDark(Texture2D backdrop)
        {
            if (Darkness.TryGetValue(backdrop.ResourcePath, out bool dark)) return dark;
            Image image = backdrop.GetImage();
            if (image.IsCompressed()) image.Decompress();
            const int Step = 8;
            float sum = 0;
            int count = 0;
            for (int y = Step / 2; y < image.GetHeight(); y += Step)
                for (int x = Step / 2; x < image.GetWidth(); x += Step, count++) sum += image.GetPixel(x, y).Luminance;
            return Darkness[backdrop.ResourcePath] = sum / count < .5f;
        }
    }
}
