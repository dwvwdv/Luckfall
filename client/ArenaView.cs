using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>靜態場地，只畫一次；會晃的掛飾交給 <see cref="SwayView"/>。</summary>
public partial class ArenaView(ArenaMap map) : Node2D
{
    private readonly Texture2D _tiles = Art.ThemeOf(map).Tiles;
    private const int S = ArenaMap.TileSize;

    public static readonly Color Ice = new("7fc4dc");
    private static readonly Color IceDeep = new("4c8fb4"), IceShine = new("e6f8ff");

    private readonly SwayView _hung = new() { ShowBehindParent = true };
    private readonly DrumView _drums = new(map);

    public ArenaView() : this(Maps.Courtyard) { }

    public override void _Ready()
    {
        // 右邊留給排行榜；手機、寬螢幕與平板比場地更寬或更高時，其他三邊也看得到
        foreach (Vector2I side in (Vector2I[])[Vector2I.Left, Vector2I.Right, Vector2I.Up, Vector2I.Down]) AddChild(new Outside(map, _tiles, side));
        AddChild(_hung);
        AddChild(_drums);
        AddChild(_animals);
        AddChild(_lively);
        HangDecor();
    }

    /// <summary>所有擺飾與圖的中心，加進場景之後才有。</summary>
    public IEnumerable<(Art.Prop, Vector2)> Decor => _hung.Hung.Concat(_standing.Select(p => (p.Prop, p.Foot - new Vector2(0, 16))));

    /// <summary>爆炸把附近掛著的東西震得搖晃。</summary>
    public void Shake(Vector2 at, float force)
    {
        _hung.Shake(at, force);
        _animals.Shake(at, force);
        _lively.Shake(at, force);
    }

    /// <summary>有人踩上附近的鼓，彈了起來。</summary>
    public void Thump(Vector2 feet) => _drums.Thump(feet);

    /// <summary>風鈴被碰響。</summary>
    public event Action<Vector2>? Rang { add => _hung.Rang += value; remove => _hung.Rang -= value; }

    /// <summary>有人從掛著的東西前面經過。</summary>
    public void Brush(Vector2 body, Vector2 velocity)
    {
        _hung.Brush(body, velocity);
        _animals.Brush(body, velocity);
    }

    /// <summary>木匠拆開了哪些格子：那幾格平台與底下掛的東西先不畫。</summary>
    public void Gap(IReadOnlySet<(int X, int Y)> open)
    {
        _open = open;
        _hung.Gap(open);
        QueueRedraw();
    }

    private IReadOnlySet<(int X, int Y)> _open = new HashSet<(int, int)>();

    public override void _Draw()
    {
        // 水豚會動，自己畫
        foreach (var (prop, foot) in _standing) if (prop != Art.Prop.Capybara && !LivelyView.Moves(prop)) Art.DrawProp(this, prop, foot);
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
            {
                Tile tile = map.At(x, y);
                if (tile == Tile.Solid) DrawSolid(x, y);
                // 雲台會動，自己畫
                else if (tile == Tile.OneWay && !map.CloudAt(x, y) && !_open.Contains((x, y)))
                {
                    bool left = map.At(x - 1, y) == Tile.OneWay, right = map.At(x + 1, y) == Tile.OneWay;
                    Blit(x, y, !left ? 5 : !right ? 7 : 6);
                }
            }
        // 洞口跨好幾格，等牆都畫完才畫，免得被下一格牆蓋掉
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
                if (map.PassageAt(x, y) && !map.PassageAt(x, y - 1)) DrawMouth(x, y);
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
        if (map.At(x, y - 1) is Tile.Solid or Tile.Drum) return;
        if (map.IceAt(x, y)) DrawIce(x, at);
        else Blit(x, y, 4);
    }

    /// <summary>冰面沒有積雪，整條透亮，和不會滑的地面一眼就分得開。</summary>
    private void DrawIce(int x, Vector2 at)
    {
        void Fill(float left, float top, float width, float height, Color color) => DrawRect(new Rect2(at + new Vector2(left, top), new(width, height)), color);
        Fill(0, 0, S, 11, Palette.Ink);
        Fill(0, 1, S, 9, Ice);
        Fill(0, 1, S, 2, IceShine);
        Fill(0, 8, S, 2, IceDeep);
        // 斜向反光，隔一格換位置才不像花磚
        int shift = x * 5 % 7;
        for (int k = 0; k < 4; k++) Fill(shift + 5 - k, 3 + k, 3, 1, IceShine);
        if (x % 3 == 0) for (int k = 0; k < 3; k++) Fill(shift + 9 - k, 4 + k, 1, 1, IceShine);
    }

    /// <summary>密道口：岩壁上的暗洞，金色洞框往場內凸出一點，洞裡的光照到地上。</summary>
    private void DrawMouth(int x, int top)
    {
        const int Lip = 5;
        int rows = 1;
        while (map.PassageAt(x, top + rows)) rows++;
        // 以左壁為準，右壁左右翻過來畫
        int side = x < map.Width / 2 ? 1 : -1;
        float wall = side > 0 ? x * S : (x + 1) * S, y = top * S, height = rows * S;
        void Fill(float from, float down, float width, float tall, Color color) =>
            DrawRect(new Rect2(side > 0 ? wall + from : wall - from - width, y + down, width, tall), color);

        for (int k = 0; k < 4; k++) Fill(S + Lip, 4 + k * 4, 8 + k * 7, height - 4 - k * 4, new Color(Palette.Gold, .13f));
        Fill(0, -3, S + Lip, height + 3, Palette.Ink);
        Fill(1, -2, S + Lip - 2, 4, Palette.Gold);
        Fill(S + Lip - 4, -2, 3, height + 2, Palette.Gold);
        Fill(2, 2, S + Lip - 6, height - 2, new Color("120f16"));
        for (int arrow = 0; arrow < 2; arrow++)
            for (int k = 0; k < 4; k++)
                Fill(3 + arrow * 6 + k, height / 2 - k, 1, 1 + k * 2, Palette.Gold);
    }

    /// <summary>
    /// 擺飾由地形推算：實心地面每隔幾格擺一件，平台兩端與實心樓板下方掛東西。純裝飾，不影響碰撞。
    /// 地圖左右對稱，所以只算左半邊，右半邊照鏡射位置再放一次。
    /// </summary>
    private void HangDecor()
    {
        Art.Theme theme = Art.ThemeOf(map);
        if (map.Look == Maps.Courtyard) LightIncense();
        int standing = 0, hanging = 0;
        for (int y = map.Height - 1; y > 0; y--)
        {
            // 每層錯開起點，上下層才不會排成一直線
            int sinceStanding = y / 2 % 3, sinceHanging = y / 2 % 4;
            for (int x = 1; x < map.Width / 2; x++)
            {
                Tile tile = map.At(x, y);
                if (y % 4 == 0 && Board(x, y) && !Board(x - 1, y))
                {
                    int right = x;
                    while (Board(right + 1, y)) right++;
                    int length = right - x + 1;
                    // 短的平台兩端各掛一件會疊在一起，改在正中央掛一件
                    if (length is > 1 and < ShortBoard) Place(theme.Hanging, hanging++, (x + right + 1) / 2f, y * S + 5, true);
                    else if (length > 1)
                    {
                        Place(theme.Hanging, hanging++, x + 1.5f, y * S + 5, true);
                        if (right < map.Width / 2) Place(theme.Hanging, hanging++, right - .5f, y * S + 5, true);
                    }
                }
                if (tile != Tile.Solid) continue;
                // 兩格高的空間才放得下，左右一格也要是同一片地面或天花板；會滾的地面上不擺，否則東西像浮著
                if (Flat(x, y, -1) && map.BeltAt(x - 1, y) == 0 && map.BeltAt(x + 1, y) == 0 && !BesideScreen(x, y) && ++sinceStanding >= 5)
                {
                    Place(theme.Standing, standing++, x + .5f, y * S, false);
                    sinceStanding = 0;
                }
                if (y > 3 && Flat(x, y, 1) && ++sinceHanging >= 6)
                {
                    Place(theme.Hanging, hanging++, x + .5f, (y + 1) * S, true);
                    sinceHanging = 0;
                }
            }
        }
    }

    /// <summary>廟埕的氣流是香爐冒出來的煙：從地面往上吹的每一道，底下正中央放一座。</summary>
    private void LightIncense()
    {
        for (int y = 1; y < map.Height; y++)
            for (int x = 0, wide = 0; x <= map.Width; x++)
            {
                // 會滾的地面上不擺，否則香爐像浮著
                if (map.At(x, y) == Tile.Solid && map.WindAt(x, y - 1) && map.BeltAt(x, y) == 0) { wide++; continue; }
                if (wide > 0) _standing.Add((Art.Prop.Censer, new((x - wide / 2f) * S, y * S)));
                wide = 0;
            }
        _censers = _standing.Count;
    }

    private int _censers;

    /// <summary>短於這麼多格的平台只掛一件；擺飾寬兩格，兩件之間至少空一格。</summary>
    private const int ShortBoard = 6;

    private bool Board(int x, int y) => map.At(x, y) == Tile.OneWay && !map.CloudAt(x, y);

    /// <summary>屏風旁邊不擺東西，才看得清楚哪個擋得住爆炸。</summary>
    private bool BesideScreen(int x, int floor) =>
        map.Screens.Any(s => Math.Abs(ArenaMap.ToTile(s.X) - x) < 3 && ArenaMap.ToTile(s.Y) is var y && y < floor && y >= floor - ArenaMap.ScreenRows);

    private bool Flat(int x, int y, int side)
    {
        for (int i = -1; i <= 1; i++)
            if (map.At(x + i, y) != Tile.Solid || map.At(x + i, y + side) != Tile.Empty || map.At(x + i, y + side * 2) != Tile.Empty) return false;
        return true;
    }

    private readonly List<(Art.Prop Prop, Vector2 Foot)> _standing = [];
    private readonly CapybaraView _animals = new();
    private readonly LivelyView _lively = new();

    /// <param name="x">正中央在第幾格，可以落在兩格之間。</param>
    private void Place(Art.Prop[] set, int index, float x, float y, bool hanging)
    {
        Art.Prop prop = set[index % set.Length];
        // 靠近場地正中央時，和鏡射的那件會疊在一起，只擺一件
        foreach (float at in map.Width - x * 2 < 3 ? [map.Width / 2f] : (float[])[x, map.Width - x])
        {
            var foot = new Vector2(at * S, y);
            // 示範用的小場景左右不對稱，鏡射過去那邊不一定有東西可以掛、可以站
            int row = ArenaMap.ToTile(hanging ? y - 1 : y);
            if (map.At(ArenaMap.ToTile(foot.X - S / 2), row) == Tile.Empty || map.At(ArenaMap.ToTile(foot.X + S / 2 - 1), row) == Tile.Empty) continue;
            if (hanging) { _hung.Hang(prop, foot); continue; }
            if (_standing.Take(_censers).Any(c => c.Foot.DistanceTo(foot) < S * 3)) continue;
            _standing.Add((prop, foot));
            if (prop == Art.Prop.Capybara) _animals.Add(foot);
            if (LivelyView.Moves(prop)) _lively.Add(prop, foot);
        }
    }
}

/// <summary>上升氣流：淡色風紋與幾片葉子不停往上飄。</summary>
public partial class WindView(ArenaMap map) : Node2D
{
    private const int S = ArenaMap.TileSize;
    private const float Speed = 120;
    private readonly List<Rect2> _columns = [.. Columns(map, map.WindAt)];
    /// <summary>整張在水裡的話，氣流是一串串氣泡。</summary>
    private readonly bool _bubbles = map.Sunken;
    /// <summary>天色亮的場地上白色風紋看不清楚，旁邊加一道深色。</summary>
    private readonly bool _bright = !Skies.Dark(map);
    private static readonly Color Shade = new("1f5a55");
    private float _time;

    public WindView() : this(Maps.Courtyard) { }

    /// <summary>把相鄰的氣流格併成直條；中間隔著一層平台的上下兩段也算同一條。</summary>
    public static IEnumerable<Rect2> Columns(ArenaMap map, Func<int, int, bool> inside)
    {
        bool Wind(int x, int y) => inside(x, y) || (map.At(x, y) == Tile.OneWay && inside(x, y - 1) && inside(x, y + 1));
        for (int x = 0; x < map.Width; x++)
            for (int y = 0; y < map.Height; y++)
            {
                if (!Wind(x, y) || Wind(x - 1, y) || Wind(x, y - 1)) continue;
                int right = x, bottom = y;
                while (Wind(right, y)) right++;
                while (Wind(x, bottom)) bottom++;
                yield return new Rect2(x * S, y * S, (right - x) * S, (bottom - y) * S);
            }
    }

    public override void _Process(double delta)
    {
        if (_columns.Count == 0) return;
        _time += (float)delta;
        QueueRedraw();
    }

    /// <summary>緩緩上升的箭頭，不必踩進去就知道風往上吹。</summary>
    private void Arrows(Rect2 c)
    {
        const float Gap = 72;
        const int Half = 7;
        float middle = Mathf.Round(c.GetCenter().X);
        for (float up = Mathf.PosMod(_time * 40, Gap); up < c.Size.Y - Half; up += Gap)
        {
            float fade = Mathf.Min(1, Mathf.Min(up, c.Size.Y - up) / 40), y = Mathf.Round(c.End.Y - up);
            for (int k = 0; k < Half; k++)
                foreach (float x in (float[])[middle - k - 1, middle + k])
                {
                    DrawRect(new Rect2(x, y + k, 1, 5), new Color(Shade, .7f * fade));
                    DrawRect(new Rect2(x, y + k, 1, 3), new Color(1, 1, 1, .8f * fade));
                }
        }
    }

    public override void _Draw()
    {
        foreach (Rect2 c in _columns)
        {
            DrawRect(c, _bubbles ? new Color(WaterView.Foam, .16f) : _bright ? new Color(Shade, .2f) : new Color(Palette.Jade, .2f));
            if (!_bubbles) Arrows(c);
            // 快慢分五組，同一組在整條柱子上平均排開，才不會擠成一團、另一截空著
            const int Groups = 5;
            int each = Math.Max(1, (int)(c.Size.Y / 11 / Groups));
            for (int i = 0; i < each * Groups; i++)
            {
                int group = i % Groups;
                float speed = Speed * (.8f + group * .1f), length = 12 + i * 5 % 4 * 5;
                float travelled = Mathf.PosMod(_time * speed + (i / Groups + group * .38f) / each * c.Size.Y, c.Size.Y);
                float x = c.Position.X + 3 + i * 7 % ((int)c.Size.X - 5), y = c.End.Y - travelled;
                float fade = Mathf.Min(1, Mathf.Min(travelled, c.Size.Y - travelled) / 40);
                if (_bubbles)
                {
                    float sway = Mathf.Sin(_time * 3 + i) * 2;
                    WaterView.DrawBubble(this, new Vector2(x + sway, y).Round(), i % 4 == 0 ? 5 : i % 2 == 0 ? 3 : 2, fade);
                }
                else if (i % 7 == 0)
                {
                    float sway = Mathf.Sin(_time * 5 + i) * 4;
                    DrawRect(new Rect2(new Vector2(x + sway, y).Round(), new(3, 2)), new Color(Palette.Jade, .8f * fade));
                }
                else
                {
                    var streak = new Rect2(new Vector2(x, y).Round(), new(i % 3 == 0 ? 2 : 1, Mathf.Min(length, c.End.Y - y)));
                    if (_bright) DrawRect(new Rect2(streak.Position + new Vector2(streak.Size.X, 1), new(1, streak.Size.Y)), new Color(Shade, .6f * fade));
                    DrawRect(streak, new Color(1, 1, 1, .85f * fade));
                }
            }
        }
    }
}

/// <summary>間歇泉：平時只冒幾縷蒸氣，快噴時咕嘟冒泡、水花越跳越高，接著整柱水沖到頂，噴完再落下來。</summary>
public partial class GeyserView(ArenaMap map) : Node2D
{
    private const int S = ArenaMap.TileSize;
    /// <summary>水柱幾個 tick 衝到頂、停噴後幾個 tick 落完。</summary>
    private const float RiseTicks = 8, FallTicks = 12;
    private static readonly Color Deep = new("5fa9bd"), Pale = new("a9d8df");
    private readonly List<Rect2> _columns = [.. WindView.Columns(map, map.GeyserAt)];
    private float _time;
    private double _tick;
    private bool _driven;

    public GeyserView() : this(Maps.Courtyard) { }

    /// <summary>對局的時間；沒有人給的時候（編輯器裡）自己走。</summary>
    public double Tick { set => (_tick, _driven) = (value, true); }

    /// <summary>離這裡最近的水柱中心，沒有間歇泉就是 null。</summary>
    public Vector2? Nearest(Vector2 at) => _columns.Count == 0 ? null
        : _columns.Select(c => at.Clamp(c.Position, c.End)).MinBy(p => p.DistanceSquaredTo(at));

    public override void _Process(double delta)
    {
        if (_columns.Count == 0) return;
        _time += (float)delta;
        if (!_driven) _tick += delta * MatchConfig.TickRate;
        QueueRedraw();
    }

    public override void _Draw()
    {
        const float quiet = Geyser.Period - Geyser.EruptTicks;
        float phase = (float)Mathf.PosMod(_tick, Geyser.Period);
        foreach (Rect2 c in _columns)
        {
            Vent(c);
            if (phase >= quiet) Column(c, Mathf.Min(1, (phase - quiet) / RiseTicks), 1);
            else if (phase < FallTicks && _tick >= Geyser.Period) Column(c, 1 - phase / FallTicks, 1 - phase / FallTicks);
            else if (phase > quiet - Geyser.WarnTicks) Simmer(c, 1 - (quiet - phase) / Geyser.WarnTicks);
            else Steam(c);
        }
    }

    /// <summary>噴口的石圈，不噴的時候也看得出水會從哪裡來。</summary>
    private void Vent(Rect2 c)
    {
        DrawRect(new Rect2(c.Position.X - 2, c.End.Y - 3, c.Size.X + 4, 3), Palette.Ink);
        for (float x = c.Position.X - 1; x < c.End.X; x += 6) DrawRect(new Rect2(x, c.End.Y - 2, 5, 2), new Color("b98a6c"));
        DrawRect(new Rect2(c.Position.X + 3, c.End.Y - 3, c.Size.X - 6, 3), Deep);
    }

    private void Steam(Rect2 c)
    {
        for (int i = 0; i < 5; i++)
        {
            float age = Mathf.PosMod(_time * .35f + i * .2f, 1), size = 3 + (int)(age * 6);
            float x = c.GetCenter().X + (i * 7 % 5 - 2) * c.Size.X / 8 + Mathf.Sin(_time * 1.3f + i * 2 + age * 3) * 4;
            DrawRect(new Rect2(new Vector2(x - size / 2, c.End.Y - 6 - age * 52).Round(), new(size, size - 1)), new Color(1, 1, 1, .4f * Mathf.Min(1, age * 5) * (1 - age)));
        }
    }

    /// <param name="heat">0 剛開始冒泡，1 馬上要噴。</param>
    private void Simmer(Rect2 c, float heat)
    {
        int count = 6 + (int)(heat * 14);
        for (int i = 0; i < count; i++)
        {
            float age = Mathf.PosMod(_time * (1.6f + i % 3 * .3f) + i * .618f, 1), jump = (10 + i * 7 % 5 * 6) * (.4f + heat);
            // 拋物線：跳起來再落回噴口
            float x = c.Position.X + 3 + i * 11 % ((int)c.Size.X - 6) + (i % 2 * 2 - 1) * age * 5, y = c.End.Y - 4 - jump * 4 * age * (1 - age);
            WaterView.DrawBubble(this, new Vector2(x, y).Round(), i % 3 == 0 ? 4 : 2, 1);
        }
        float swell = 3 + Mathf.Round(heat * 6 + Mathf.Sin(_time * 18) * 1.5f);
        DrawRect(new Rect2(c.Position.X + 3, c.End.Y - swell, c.Size.X - 6, swell), new Color(Pale, .85f));
    }

    /// <param name="height">水柱到頂的幾成。</param>
    private void Column(Rect2 c, float height, float strength)
    {
        float tall = Mathf.Round(c.Size.Y * height), top = c.End.Y - tall;
        if (tall < 4) return;
        for (float x = c.Position.X; x < c.End.X; x += 4)
        {
            // 兩側細碎、中間厚實，頂端高低起伏
            float edge = Mathf.Min(x - c.Position.X, c.End.X - 4 - x) / 4, wave = Mathf.Round(Mathf.Sin(x * .9f + _time * 21) * 3 + Mathf.Sin(x * .37f - _time * 13) * 3);
            float from = Mathf.Min(c.End.Y, top + wave + (edge < 1 ? 7 : 0));
            DrawRect(new Rect2(x, from, 4, c.End.Y - from), new Color(edge < 1 ? Pale : Deep, (edge < 1 ? .45f : .62f) * strength));
        }
        int streaks = (int)(tall * c.Size.X / 260);
        for (int i = 0; i < streaks; i++)
        {
            float length = 10 + i * 5 % 4 * 7, travelled = Mathf.PosMod(_time * (420 + i * 7 % 5 * 40) + i * .618f % 1 * tall, tall);
            float x = c.Position.X + 2 + i * 7 % ((int)c.Size.X - 4), y = c.End.Y - travelled;
            DrawRect(new Rect2(new Vector2(x, y).Round(), new(i % 3 == 0 ? 3 : 1, Mathf.Min(length, c.End.Y - y))), new Color(i % 2 == 0 ? Colors.White : Pale, .8f * strength));
        }
        // 頂端炸開的水花，往兩旁落下
        int drops = 10 + (int)(c.Size.X / 4);
        for (int i = 0; i < drops; i++)
        {
            float age = Mathf.PosMod(_time * (1.5f + i % 4 * .2f) + i * .618f, 1), side = i % 2 * 2 - 1;
            float x = c.GetCenter().X + side * (c.Size.X * .3f + age * (10 + i * 5 % 4 * 6)), y = top + 4 - 40 * age + 78 * age * age;
            int size = i % 3 == 0 ? 3 : 2;
            DrawRect(new Rect2(new Vector2(x, y).Round(), new(size, size)), new Color(WaterView.Foam, strength * (1 - age * age)));
        }
    }
}

/// <summary>滾貨道：一排滾木不停往前滾，方向與速度就是實際帶動的方向與速度。</summary>
public partial class BeltView(ArenaMap map) : Node2D
{
    private const int S = ArenaMap.TileSize, Pitch = 8, Log = 7, Depth = 9;
    private static readonly Color Wood = new("8a5a34"), Light = new("b98450"), Dark = new("5a3820");
    private readonly List<(int X, int Y, int Length, int Dir)> _runs = [.. Runs(map)];
    private float _time;

    public BeltView() : this(Maps.Courtyard) { }

    private static IEnumerable<(int, int, int, int)> Runs(ArenaMap map)
    {
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
            {
                int dir = map.BeltAt(x, y), start = x;
                if (dir == 0) continue;
                while (map.BeltAt(x + 1, y) == dir) x++;
                yield return (start * S, y * S, (x - start + 1) * S, dir);
            }
    }

    public override void _Process(double delta)
    {
        if (_runs.Count == 0) return;
        _time += (float)delta;
        QueueRedraw();
    }

    public override void _Draw()
    {
        foreach ((int x, int y, int length, int dir) in _runs)
        {
            DrawRect(new Rect2(x, y, length, Depth + 1), Palette.Ink);
            float offset = Mathf.Round(Mathf.PosMod(_time * PlayerMotion.BeltSpeed * dir, Pitch * 4));
            // 每四根有一根顏色較亮，看得出正在滾
            for (int i = -4; i * Pitch < length; i++)
            {
                float left = i * Pitch + offset, right = Mathf.Min(left + Log, length);
                left = Mathf.Max(left, 0);
                if (right <= left) continue;
                bool marked = Mathf.PosMod(i, 4) == 0;
                DrawRect(new Rect2(x + left, y + 1, right - left, Depth - 1), marked ? Light : Wood);
                DrawRect(new Rect2(x + left, y + 1, right - left, 2), marked ? Palette.PaperShade : Light);
                DrawRect(new Rect2(x + left, y + Depth - 2, right - left, 2), Dark);
                // 亮的那根漆上箭頭，靜止的瞬間也看得出方向
                if (marked && right - left == Log)
                    for (int k = 0; k < 3; k++)
                        DrawRect(new Rect2(x + left + (dir > 0 ? 2 + k : 4 - k), y + 2 + k, 1, 5 - k * 2), Palette.Cinnabar);
            }
        }
    }
}

/// <summary>橫風：沙塵與長長的風紋順著風向飛過，方向就是實際吹動的方向。</summary>
public partial class GustView(ArenaMap map) : Node2D
{
    private const int S = ArenaMap.TileSize;
    private const float Speed = 230;
    private static readonly Color Sand = new("c08a48"), Streak = new("6e4a34");
    private readonly List<(Rect2 Area, int Dir)> _streams = [.. Streams(map)];
    private float _time;

    public GustView() : this(Maps.Courtyard) { }

    private static IEnumerable<(Rect2, int)> Streams(ArenaMap map)
    {
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
            {
                int dir = map.GustAt(x, y), start = x, bottom = y;
                if (dir == 0 || map.GustAt(x, y - 1) == dir) continue;
                while (map.GustAt(x + 1, y) == dir) x++;
                while (map.GustAt(start, bottom) == dir) bottom++;
                yield return (new Rect2(start * S, y * S, (x - start + 1) * S, (bottom - y) * S), dir);
            }
    }

    public override void _Process(double delta)
    {
        if (_streams.Count == 0) return;
        _time += (float)delta;
        QueueRedraw();
    }

    /// <summary>順著風慢慢飄的雙箭頭，停在畫面上看也知道往哪邊吹。</summary>
    private void Arrows(Rect2 area, int dir)
    {
        const float Gap = 176;
        const int Half = 6;
        float middle = Mathf.Round(area.GetCenter().Y);
        for (float along = Mathf.PosMod(_time * 60, Gap); along < area.Size.X; along += Gap)
        {
            float fade = Mathf.Min(1, Mathf.Min(along, area.Size.X - along) / 50);
            float tip = Mathf.Round(dir > 0 ? area.Position.X + along : area.End.X - along);
            foreach (int second in (int[])[0, 7])
                for (int k = 0; k < Half; k++)
                    foreach (float y in (float[])[middle - k - 1, middle + k])
                    {
                        float x = tip - dir * (k + second);
                        DrawRect(new Rect2(dir > 0 ? x - 4 : x, y, 4, 1), new Color(Streak, .7f * fade));
                        DrawRect(new Rect2(dir > 0 ? x - 2 : x, y, 2, 1), new Color(1, 1, 1, .85f * fade));
                    }
        }
    }

    public override void _Draw()
    {
        foreach ((Rect2 area, int dir) in _streams)
        {
            DrawRect(area, new Color(Sand, .14f));
            Arrows(area, dir);
            // 和上升氣流一樣分組平均排開
            const int Groups = 5;
            int each = Math.Max(1, Mathf.RoundToInt(area.Size.X * area.Size.Y / 800 / Groups));
            for (int i = 0; i < each * Groups; i++)
            {
                int group = i % Groups;
                float speed = Speed * (.75f + group * .12f), length = i % 3 == 0 ? 3 : 16 + i * 5 % 4 * 9;
                float travelled = Mathf.PosMod(_time * speed + (i / Groups + group * .38f) / each * area.Size.X, area.Size.X);
                float lead = dir > 0 ? area.Position.X + travelled : area.End.X - travelled;
                float y = area.Position.Y + 2 + i * 17 % ((int)area.Size.Y - 4) + Mathf.Sin(travelled * .03f + i) * 2;
                // 兩端淡入淡出，尾巴不超出風區
                float fade = Mathf.Min(1, Mathf.Min(travelled, area.Size.X - travelled) / 50);
                float tail = Mathf.Min(length, travelled);
                DrawRect(new Rect2(new Vector2(dir > 0 ? lead - tail : lead, y).Round(), new(tail, i % 3 == 0 ? 2 : 1)),
                    i % 3 == 0 ? new Color(Sand, .9f * fade) : i % 3 == 1 ? new Color(1, 1, 1, .85f * fade) : new Color(Streak, .55f * fade));
            }
        }
    }
}

/// <summary>水：半透明的一整片，水面有起伏的波紋。前後各放一層，人就像泡在水裡。</summary>
public partial class WaterView(ArenaMap map, float alpha, Ripples? ripples = null) : Node2D
{
    private const int S = ArenaMap.TileSize, Step = 4;
    public static readonly Color Water = new("3f8fa0"), Foam = new("e6f4ee");
    private readonly List<Rect2> _pools = map.Sunken ? [new(0, 0, map.PixelWidth, map.PixelHeight)] : [.. Pools(map)];
    private float _time;

    public WaterView() : this(Maps.Courtyard, 0) { }

    /// <summary>空心的圓泡，左上角一點反光；最小的就是一個亮點。</summary>
    public static void DrawBubble(CanvasItem c, Vector2 at, int size, float fade)
    {
        var edge = new Color(Foam, .85f * fade);
        if (size < 3) { c.DrawRect(new Rect2(at, new(size, size)), edge); return; }
        c.DrawRect(new Rect2(at + new Vector2(1, 0), new(size - 2, 1)), edge);
        c.DrawRect(new Rect2(at + new Vector2(1, size - 1), new(size - 2, 1)), edge);
        c.DrawRect(new Rect2(at + new Vector2(0, 1), new(1, size - 2)), edge);
        c.DrawRect(new Rect2(at + new Vector2(size - 1, 1), new(1, size - 2)), edge);
        if (size > 3) c.DrawRect(new Rect2(at + new Vector2(1, 1), new(1, 1)), edge);
    }

    /// <summary>每一列併成一段；上面不是水的那一列就是水面。</summary>
    private static IEnumerable<Rect2> Pools(ArenaMap map)
    {
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
            {
                if (!map.WaterAt(x, y) || map.WaterAt(x, y - 1)) continue;
                int start = x, bottom = y;
                while (map.WaterAt(x + 1, y) && !map.WaterAt(x + 1, y - 1)) x++;
                while (map.WaterAt(start, bottom)) bottom++;
                yield return new Rect2(start * S, y * S, (x - start + 1) * S, (bottom - y) * S);
            }
    }

    public override void _Process(double delta)
    {
        if (_pools.Count == 0) return;
        _time += (float)delta;
        QueueRedraw();
    }

    public override void _Draw()
    {
        foreach (Rect2 pool in _pools)
        {
            // 水面在場地之外，只要整片的水色；場地外的牆也要染到，邊界才沒有接縫
            // 人前面那層淡到看不出來，卻要重畫整個畫面，只留橫紋
            if (map.Sunken) { if (alpha > .1f) DrawRect(pool.Grow(1000), new Color(Water, alpha)); }
            else for (float x = pool.Position.X; x < pool.End.X; x += Step)
            {
                int column = ArenaMap.ToTile(x), row = ArenaMap.ToTile(pool.Position.Y);
                if (map.At(column, row - 1) != Tile.Empty)
                {
                    // 平台底下不是水面；平台上面也是水的話連那一格一起染
                    float from = pool.Position.Y - (map.WaterAt(column, row - 2) ? S : 0);
                    DrawRect(new Rect2(x, from, Step, pool.End.Y - from), new Color(Water, alpha));
                    continue;
                }
                float top = Top(x);
                // 水柱與大浪的陡坡整段都是白沫
                float foam = Mathf.Clamp(Mathf.Max(Top(x - Step), Top(x + Step)) - top, 1, 5);
                float Top(float at) => pool.Position.Y + Mathf.Round(Mathf.Sin(at * .045f + _time * 1.8f) * 1.5f + Mathf.Sin(at * .11f - _time * 1.1f) + (ripples?.Lift(row, at) ?? 0)) + 2;
                DrawRect(new Rect2(x, top, Step, pool.End.Y - top), new Color(Water, alpha));
                DrawRect(new Rect2(x, top, Step, foam), new Color(Foam, Mathf.Min(1, alpha * 2.4f)));
            }
            // 水裡幾道慢慢漂的橫紋
            int lines = (int)(pool.Size.X / (map.Sunken ? 20 : 40));
            for (int i = 0; i < lines; i++)
            {
                float width = 10 + i * 7 % 4 * 5, span = pool.Size.X - width;
                float x = pool.Position.X + Mathf.PosMod(i * 97 + _time * (6 + i % 3 * 3), span);
                float y = pool.Position.Y + 10 + i * 13 % Mathf.Max(1, (int)pool.Size.Y - 14);
                DrawRect(new Rect2(new Vector2(x, y).Round(), new(width, 1)), new Color(Foam, alpha * .8f));
            }
        }
    }
}

/// <summary>遠景，隨鏡頭緩慢移動。</summary>
public partial class Backdrop(ArenaMap map) : Node2D
{
    private readonly Art.Theme _theme = Art.ThemeOf(map);
    private readonly Weather _weather = Skies.On(map);
    private const float Parallax = .3f, DuskSeconds = 120;
    private static readonly Color Dusk = new(.92f, .78f, .78f);
    private Vector2 _size;
    private bool _zooming;
    /// <summary>背景左右交替鏡射鋪了三張，每張各有一片天空。</summary>
    private readonly Node2D _sky = new();
    private readonly List<FireworkView> _fireworks = [];
    /// <summary>時辰到了，遠處的煙火連放。</summary>
    public event Action? Boomed;

    public Backdrop() : this(Maps.Courtyard) { }

    public override void _Ready()
    {
        if (_weather == Weather.Night)
        {
            AddChild(_sky);
            _sky.AddChild(new MoonView(map));
        }
        if (_weather == Weather.Meteor)
        {
            AddChild(_sky);
            _sky.AddChild(new MeteorView(map));
        }
        if (PasserView.For(_weather) is { } passer)
        {
            AddChild(_sky);
            _sky.AddChild(passer);
        }
        if (_weather == Weather.ShadowPlay)
        {
            AddChild(_sky);
            _sky.AddChild(new ShadowPlayView());
        }
        if (_weather == Weather.Storm)
        {
            AddChild(_sky);
            _sky.AddChild(new StormView());
        }
        if (!_theme.Fireworks.HasArea()) return;
        if (_sky.GetParent() == null) AddChild(_sky);
        float wide = _theme.Backdrop.GetSize().X;
        for (int i = 0; i < 3; i++)
        {
            var view = new FireworkView(_theme.Fireworks) { Position = new(i % 2 == 1 ? (i + 1) * wide : i * wide, 0), Scale = new(i % 2 == 1 ? -1 : 1, 1) };
            _fireworks.Add(view);
            // 三片天空只讓一片出聲，才不會太吵
            if (i == 0) view.Boomed += () => Boomed?.Invoke();
            _sky.AddChild(view);
        }
    }

    /// <param name="zooming">鏡頭正在拉近拉遠；背景跟著連續縮放，不湊整數倍。</param>
    public void Follow(Vector2 center, Vector2 view, bool zooming = false)
    {
        Vector2 corner = center - view / 2;
        // 鏡頭越高，山越往下沉
        float sink = Mathf.Max(0, map.PixelHeight - view.Y - corner.Y) * Parallax * .5f;
        Position = new Vector2(corner.X - corner.X * Parallax, corner.Y + sink).Round();
        if (_size == view) return;
        (_size, _zooming) = (view, zooming);
        QueueRedraw();
    }

    /// <summary>白天的場地最後兩分鐘漸漸轉成黃昏，不看時鐘也感覺得到快結束了。只看剩餘時間，中途加入與重播都一致。</summary>
    /// <returns>天色多暗，0 為白天，1 為黃昏。</returns>
    public float Fade(int ticksLeft)
    {
        foreach (FireworkView f in _fireworks) f.Left = (float)ticksLeft / MatchConfig.TickRate;
        Color sky = Skies.Tint(_weather);
        // 只壓暗遠景圖，月亮與星星照樣亮
        if (_weather == Weather.Night) { SelfModulate = sky; return 0; }
        if (_theme.Dim) { Modulate = sky; return 0; }
        float dusk = Mathf.Clamp(1 - ticksLeft / (DuskSeconds * MatchConfig.TickRate), 0, 1);
        Modulate = sky * Colors.White.Lerp(Dusk, dusk);
        return dusk;
    }

    public override void _Draw()
    {
        Vector2 art = _theme.Backdrop.GetSize();
        float scale = Mathf.Max(1, _zooming ? _size.Y / art.Y : Mathf.Ceil(_size.Y / art.Y));
        art *= scale;
        _sky.Scale = new(scale, scale);
        DrawRect(new Rect2(-20, -400, art.X * 3, 400 + art.Y + 20), _theme.Sky);
        // 左右交替鏡射，接縫處自然連續
        for (int i = 0; i < 3; i++)
            DrawTextureRect(_theme.Backdrop, new Rect2(i * art.X, 0, i % 2 == 1 ? -art.X : art.X, art.Y), false);
    }
}

/// <summary>場地的一邊外面：沿用牆面圖塊再壓暗，看起來是同一座牆往外延伸，越往外越暗。四邊分開畫，看不到的那幾邊引擎會略過。</summary>
public partial class Outside(ArenaMap map, Texture2D tiles, Vector2I side) : Node2D
{
    /// <summary>畫幾格牆，再過去只剩暗色。</summary>
    private const int S = ArenaMap.TileSize, Depth = 10, Far = 60;

    public Outside() : this(Maps.Courtyard, Art.Awning, Vector2I.Right) { }

    public override void _Draw()
    {
        // 左右兩邊連角落一起畫
        int along = side.X != 0 ? map.Height : map.Width, corner = side.X != 0 ? Depth : 0;
        for (int far = 0; far < Depth; far++)
            for (int i = -corner; i < along + corner; i++)
            {
                (int x, int y) = side.X != 0 ? (side.X > 0 ? map.Width + far : -1 - far, i) : (i, side.Y > 0 ? map.Height + far : -1 - far);
                DrawTextureRectRegion(tiles, new Rect2(x * S, y * S, S, S), new Rect2(Mathf.PosMod(x * 7 + y * 13 + x * y, 4) * S, 0, S, S));
            }
        // 半格一階，維持像素感
        const int Step = S / 2;
        for (int i = 0; i < Depth * 2; i++) Shade(i * Step, Step, Math.Min(.97f, .45f + i * .045f));
        Shade(Depth * S, Far * S, 1);
    }

    private void Shade(float from, float deep, float dark)
    {
        float wide = map.PixelWidth, tall = map.PixelHeight, corner = (Depth + Far) * S;
        DrawRect(side.X != 0 ? new(side.X > 0 ? wide + from : -from - deep, -corner, deep, tall + corner * 2)
            : new(0, side.Y > 0 ? tall + from : -from - deep, wide, deep), new Color(Palette.Ink, dark));
    }
}
