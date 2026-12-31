namespace Luckfall.Shared;

public enum Tile : byte
{
    Empty, Solid, OneWay,
    /// <summary>大鼓：和平台一樣可從下方穿過，玩家踩上去會自動彈起，不能站立。</summary>
    Drum,
}

/// <summary>以字元圖描述的格子地圖。# 實心、= 可穿越平台、O 大鼓、^ 上升氣流、&gt; 與 &lt; 滾貨道（實心）、@ 密道（實心）、~ 冰面（實心）、w 水、! 間歇泉、* 雲台（會定時散開的平台）、} 與 { 往右與往左的橫風、| 屏風、P 出生點、L 氣運生成點、. 空。</summary>
public sealed class ArenaMap
{
    public const int TileSize = 16;
    /// <summary>一次移動超過這個距離就一定是穿過密道，畫面不可內插。</summary>
    public const float Teleport = 320;
    /// <summary>一面屏風高幾格。</summary>
    public const int ScreenRows = 3;
    /// <summary>快照用一個 byte 記哪幾面倒著。</summary>
    public const int MaxScreens = 8;
    private Tile[] _tiles;
    private readonly bool[] _wind;
    private readonly sbyte[] _belt;
    private readonly bool[] _passage;
    private readonly bool[] _ice;
    private readonly bool[] _water;
    private readonly sbyte[] _gust;
    private readonly bool[] _geyser;
    private bool[] _cloud;

    public string Name { get; }
    public int Width { get; }
    public int Height { get; }
    public float PixelWidth => Width * TileSize;
    public float PixelHeight => Height * TileSize;
    /// <summary>腳底中心座標。</summary>
    public IReadOnlyList<Vec2> PlayerSpawns { get; }
    /// <summary>氣運自然生成的中心座標。</summary>
    public IReadOnlyList<Vec2> LuckSpawns { get; }

    /// <summary>每面屏風的中心座標，順序即編號。</summary>
    public IReadOnlyList<Vec2> Screens { get; }

    /// <summary>原本的字元圖，完整寬度。</summary>
    public IReadOnlyList<string> Rows { get; }

    /// <summary>整張都在水裡，沒有露出來的水面；裡面的氣流是氣泡柱。</summary>
    public bool Sunken { get; }

    /// <summary>沿用哪張場地的圖塊、遠景與擺飾；內建的場地就是自己。</summary>
    public ArenaMap Look { get; }

    /// <summary>作者指定的天候；空的是每局不同。</summary>
    public Weather? Sky { get; init; }

    /// <param name="look">玩家自己做的場地沒有專屬的圖，借用這一張的外觀。</param>
    public ArenaMap(string name, IReadOnlyList<string> rows, ArenaMap? look = null)
    {
        Name = name;
        Rows = rows;
        Look = look ?? this;
        Height = rows.Count;
        Width = rows[0].Length;
        _tiles = new Tile[Width * Height];
        _wind = new bool[_tiles.Length];
        _belt = new sbyte[_tiles.Length];
        _passage = new bool[_tiles.Length];
        _ice = new bool[_tiles.Length];
        _water = new bool[_tiles.Length];
        _gust = new sbyte[_tiles.Length];
        _geyser = new bool[_tiles.Length];
        _cloud = new bool[_tiles.Length];
        var screens = new List<Vec2>();
        var players = new List<Vec2>();
        var luck = new List<Vec2>();
        for (int y = 0; y < Height; y++)
        {
            if (rows[y].Length != Width)
                throw new ArgumentException($"{name} 第 {y} 列寬度 {rows[y].Length}，應為 {Width}");
            for (int x = 0; x < Width; x++)
            {
                switch (rows[y][x])
                {
                    case '#': _tiles[y * Width + x] = Tile.Solid; break;
                    case '=': _tiles[y * Width + x] = Tile.OneWay; break;
                    case '*': _tiles[y * Width + x] = Tile.OneWay; _cloud[y * Width + x] = true; break;
                    case 'O': _tiles[y * Width + x] = Tile.Drum; break;
                    case '>': _tiles[y * Width + x] = Tile.Solid; _belt[y * Width + x] = 1; break;
                    case '<': _tiles[y * Width + x] = Tile.Solid; _belt[y * Width + x] = -1; break;
                    case '@': _tiles[y * Width + x] = Tile.Solid; _passage[y * Width + x] = true; break;
                    case '~': _tiles[y * Width + x] = Tile.Solid; _ice[y * Width + x] = true; break;
                    case '^': _wind[y * Width + x] = true; break;
                    case '!': _geyser[y * Width + x] = true; break;
                    case '}': _gust[y * Width + x] = 1; break;
                    case '{': _gust[y * Width + x] = -1; break;
                    case 'w': _water[y * Width + x] = true; break;
                    case '|':
                        // 上下相連的算同一面
                        if (y == 0 || rows[y - 1][x] != '|') screens.Add(new((x + .5f) * TileSize, (y + ScreenRows / 2f) * TileSize));
                        break;
                    case 'P': players.Add(new((x + .5f) * TileSize, (y + 1) * TileSize)); break;
                    case 'L': luck.Add(new((x + .5f) * TileSize, (y + .5f) * TileSize)); break;
                    case '.': break;
                    default: throw new ArgumentException($"{name} 有未知圖塊 '{rows[y][x]}'");
                }
            }
        }
        // 夾在水或橫風裡的出生點與氣運點也算在內
        for (int i = 1; i < _tiles.Length - 1; i++)
            if (rows[i / Width][i % Width] is 'P' or 'L')
            {
                _water[i] = _water[i - 1] && _water[i + 1];
                if (_gust[i - 1] == _gust[i + 1]) _gust[i] = _gust[i - 1];
            }
        // 噴口在池底時，泡在水裡的人也要沖得起來
        for (int i = Width; i < _tiles.Length; i++) _geyser[i] |= _water[i] && _geyser[i - Width];
        if (screens.Count > MaxScreens) throw new ArgumentException($"{name} 有 {screens.Count} 面屏風，最多 {MaxScreens} 面");
        Sunken = _water.Contains(true) && !rows.Any(r => r.AsSpan().ContainsAny('.', '}', '{'));
        // 整張泡在水裡時，泉口上方平常也是水；不然沒在噴的時候，走進去會像掉進看不見的空洞
        if (Sunken) for (int i = 0; i < _tiles.Length; i++) _water[i] |= _geyser[i];
        Screens = screens;
        PlayerSpawns = players;
        LuckSpawns = luck;
    }

    /// <summary>只寫左半邊，右半邊鏡射，保證兩側公平。</summary>
    public static ArenaMap Mirrored(string name, params string[] leftHalf) =>
        new(name, [.. leftHalf.Select(r => r + new string([.. r.Reverse().Select(Flip)]))]);

    /// <summary>圖塊左右鏡射後的樣子，有方向的會反過來。</summary>
    public static char Flip(char c) => c switch { '>' => '<', '<' => '>', '}' => '{', '{' => '}', _ => c };

    /// <summary>地圖外一律視為實心，任何實體都離不開場地。</summary>
    public Tile At(int x, int y) =>
        x < 0 || y < 0 || x >= Width || y >= Height ? Tile.Solid : _tiles[y * Width + x];

    /// <summary>另一份可以改動的地形，其餘（氣流、水、出生點等）共用同一份。</summary>
    internal ArenaMap Copy()
    {
        var copy = (ArenaMap)MemberwiseClone();
        copy._tiles = [.. _tiles];
        copy._cloud = [.. _cloud];
        return copy;
    }

    /// <summary>照木匠的木作改動地形。只能用在 <see cref="Copy"/> 出來的那一份。</summary>
    internal void Alter(WorkSite site)
    {
        foreach ((int x, int y) in site.Tiles())
        {
            Tile now = At(x, y);
            if (site.Kind == WorkKind.Gap ? now == Tile.OneWay : now == Tile.Empty)
            {
                _tiles[y * Width + x] = site.Kind switch { WorkKind.Wall => Tile.Solid, WorkKind.Stage => Tile.OneWay, _ => Tile.Empty };
                // 拆開的雲台上再搭台，搭的是木板，不會跟著雲散掉
                if (site.Kind != WorkKind.Gap) _cloud[y * Width + x] = false;
            }
        }
    }

    /// <summary>木匠能不能在這一格蓋東西：要是空的，而且不能堵住密道口或氣運落下的地方。</summary>
    public bool CanBuild(int x, int y) => At(x, y) == Tile.Empty && !PassageAt(x - 1, y) && !PassageAt(x + 1, y)
        && !LuckSpawns.Any(l => ToTile(l.X) == x && ToTile(l.Y) == y);

    /// <summary>上升氣流：在裡面按住跳躍會一路往上。不影響其他東西。</summary>
    public bool WindAt(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height && _wind[y * Width + x];

    /// <summary>滾貨道的方向：1 往右、-1 往左、0 不會動。上面的人、爆竹與氣運都會被帶著走。</summary>
    public int BeltAt(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height ? _belt[y * Width + x] : 0;

    /// <summary>密道口：從側面走進去，會從左右對稱的另一個洞口走出來，方向與速度不變。</summary>
    public bool PassageAt(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height && _passage[y * Width + x];

    /// <summary>
    /// 這一下位移是不是走密道：橫著瞬移到同一層的對稱位置，而且出來的旁邊就是洞口。
    /// 更夫倒更也會瞬移，可能剛好退回洞口旁，所以要看是不是左右對稱；連線時兩張快照之間可能隔了好幾格，留一點餘裕。
    /// </summary>
    public bool Passed(Vec2 from, Vec2 to) => MathF.Abs(to.X - from.X) > Teleport && MathF.Abs(to.Y - from.Y) < 2 * TileSize
        && MathF.Abs(from.X + to.X - PixelWidth) < MirrorSlack
        && Enumerable.Range(-4, 9).Any(dx => PassageAt(ToTile(to.X) + dx, ToTile(to.Y - PlayerMotion.Height / 2)));

    /// <summary>走出密道的位置和走進去的位置左右對稱，差多少還算是。</summary>
    private const float MirrorSlack = 4 * TileSize;

    /// <summary>冰面：站在上面起步慢、煞不住，爆竹與氣運也會滑得更遠。</summary>
    public bool IceAt(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height && _ice[y * Width + x];

    /// <summary>水中：人跑得慢、落得慢，但跳得更高。爆竹與氣運不受影響。</summary>
    public bool WaterAt(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height && _water[y * Width + x];

    /// <summary>橫風的方向：1 往右、-1 往左、0 沒有風。人與爆竹在風裡會被吹著走，不論在不在地上。</summary>
    public int GustAt(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height ? _gust[y * Width + x] : 0;

    /// <summary>間歇泉的水柱會噴到的格子。只有 <see cref="Geyser.Erupting"/> 時才有作用。</summary>
    public bool GeyserAt(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height && _geyser[y * Width + x];

    /// <summary>雲台：和平台一樣，但 <see cref="Cloud.Gone"/> 時踩不到。</summary>
    public bool CloudAt(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height && _cloud[y * Width + x];

    /// <summary>這一格是可穿越平台，而且此刻踩得到。</summary>
    public bool PlatformAt(int x, int y, int tick) => At(x, y) == Tile.OneWay && !(CloudAt(x, y) && Cloud.Gone(tick, y));

    public static int ToTile(float p) => (int)MathF.Floor(p / TileSize);

    public bool SolidAt(float px, float py) => At(ToTile(px), ToTile(py)) == Tile.Solid;

    /// <summary>兩點間沒有實心牆。可穿越平台不擋爆炸。</summary>
    public bool HasLineOfSight(Vec2 a, Vec2 b)
    {
        int steps = Math.Max(1, (int)(a.DistanceTo(b) / 3f));
        for (int i = 1; i < steps; i++)
        {
            Vec2 p = a + (b - a) * (i / (float)steps);
            if (SolidAt(p.X, p.Y)) return false;
        }
        return true;
    }

    /// <summary>爆炸從 a 傳不傳得到 b：實心牆與還立著的屏風都會擋。屏風算一條直線，貼著它放的爆竹只炸得到自己那一側。</summary>
    /// <param name="fallen">倒下的屏風，每面一個位元。</param>
    public bool BlastPasses(Vec2 a, Vec2 b, byte fallen)
    {
        for (int i = 0; i < Screens.Count; i++)
        {
            Vec2 at = Screens[i];
            if ((fallen >> i & 1) != 0 || (a.X - at.X) * (b.X - at.X) >= 0) continue;
            float y = a.Y + (b.Y - a.Y) * ((at.X - a.X) / (b.X - a.X));
            if (MathF.Abs(y - at.Y) <= ScreenRows * TileSize / 2f) return false;
        }
        return HasLineOfSight(a, b);
    }
}

/// <summary>間歇泉的節奏：全場同時，每隔幾秒噴一次，噴之前先冒泡。由對局的 tick 直接算出，不必另外同步。</summary>
public static class Geyser
{
    public const int Period = 8 * MatchConfig.TickRate, WarnTicks = 45, EruptTicks = 60;
    /// <summary>水柱把人與爆竹往上沖的速度。站著、僵直中都一樣，不必按跳躍。</summary>
    public const float Speed = 330f, BombSpeed = 300f;

    /// <summary>離下一次噴發還有幾個 tick；正在噴是 0。</summary>
    public static int Until(int tick) => Math.Max(0, Period - EruptTicks - tick % Period);

    /// <param name="tick">負數表示不知道時間，一律當成沒在噴（尋路就是這樣用）。</param>
    public static bool Erupting(int tick) => tick >= 0 && Until(tick) == 0;
}

/// <summary>雲台的節奏：每隔幾秒散開一陣子，散開前先變淡。上下相鄰的兩層輪流散，不會同時全沒了。和間歇泉一樣由對局的 tick 直接算出。</summary>
public static class Cloud
{
    public const int Period = 8 * MatchConfig.TickRate, WarnTicks = 45, GoneTicks = 75;
    /// <summary>幾列算一層，和層距相同。</summary>
    private const int Storey = 4;

    /// <summary>這一列的雲台在自己的週期裡走到哪裡：先聚著，最後 <see cref="GoneTicks"/> 個 tick 散開。</summary>
    public static double Phase(double tick, int row) => (tick + (row / Storey % 2 == 0 ? 0 : Period / 2)) % Period;

    /// <param name="tick">負數表示不知道時間，一律當成聚著（尋路就是這樣用）。</param>
    public static bool Gone(int tick, int row) => tick >= 0 && Phase(tick, row) >= Period - GoneTicks;

    /// <summary>快散了，雲正在發抖。</summary>
    public static bool Fraying(int tick, int row) => tick >= 0 && !Gone(tick, row) && Phase(tick, row) >= Period - GoneTicks - WarnTicks;
}
