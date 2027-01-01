using System.IO.Compression;
using System.Text;

namespace Luckfall.Shared;

/// <summary>玩家自己做的場地。畫哪一邊都會同步到另一邊，永遠左右對稱；最外圈固定是牆。</summary>
public sealed class ArenaDraft
{
    public const int MinWidth = 40, MaxWidth = 60, MinHeight = 23, MaxHeight = 38, MaxName = 8;
    /// <summary>能用的圖塊，寫法見 <see cref="ArenaMap"/>。</summary>
    public const string Tiles = ".#=O^><@~w}{|PL!*";
    private const string Header = "LF1-";
    private readonly char[,] _cells;
    private string _name = "";

    public int Width { get; }
    public int Height { get; }
    /// <summary>外觀沿用哪一張內建場地。</summary>
    public int Look { get; set; }
    /// <summary>指定的天候；空的是每局不同。</summary>
    public Weather? Sky { get; set; }
    public string Name { get => _name; set => _name = CleanName(value); }

    private ArenaDraft(string name, int look, IReadOnlyList<string> rows)
    {
        (Name, Look, Width, Height) = (name, look, rows[0].Length, rows.Count);
        _cells = new char[Width, Height];
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++) _cells[x, y] = rows[y][x];
    }

    /// <summary>從一張內建場地改起。</summary>
    public static ArenaDraft From(int map, string name) => new(name, map, Maps.All[map].Rows);

    /// <summary>把正在玩的場地原樣留下來。</summary>
    public static ArenaDraft From(ArenaMap map) => new(map.Name, Math.Max(0, Maps.All.IndexOf(map.Look)), map.Rows) { Sky = map.Sky };

    /// <summary>只有地面、出生點與氣運點的空場地，可以直接開打。</summary>
    public static ArenaDraft Blank(string name, int look = 0)
    {
        const int width = 52, height = 26;
        var draft = new ArenaDraft(name, look, [.. Enumerable.Range(0, height).Select(y => new string(y is 0 or height - 1 ? '#' : '.', width))]);
        for (int y = 0; y < height; y++) draft.Set(0, y, '#');
        for (int x = 0; x < width / 2; x++) draft.Set(x, height - 2, '#');
        foreach (int x in (int[])[4, 10, 16, 22]) draft.Set(x, height - 3, 'P');
        foreach (int x in (int[])[7, 19]) draft.Set(x, height - 5, 'L');
        return draft;
    }

    /// <summary>換成另一種大小：貼著地面與兩側的牆保留，變大時多出來的空在中間與上方，變小時裁掉那裡。</summary>
    public ArenaDraft Resize(int width, int height)
    {
        width = Math.Clamp(width / 2 * 2, MinWidth, MaxWidth);
        height = Math.Clamp(height, MinHeight, MaxHeight);
        // 地面可能不只一格厚，地面這幾列往中間延伸，不留破洞
        var draft = new ArenaDraft(Name, Look, [.. Enumerable.Range(0, height).Select(_ => new string('.', width))]) { Sky = Sky };
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width / 2; x++)
            {
                int from = y - height + Height;
                char edge = from < 1 ? '.' : _cells[Width / 2 - 1, from];
                draft.Put(x, y, from < 1 ? '.' : x < Width / 2 ? _cells[x, from] : from >= Height - 2 && edge is '#' or '~' or '>' or '<' ? edge : '.');
            }
        // 頂端被切掉一截的屏風整面拿掉
        for (int x = 1; x < width / 2; x++)
            if (draft[x, 1] == '|' && draft[x, ArenaMap.ScreenRows] != '|') draft.Put(x, 1, '.');
        if (Sunken) draft.Flood();
        return draft;
    }

    public char this[int x, int y] => _cells[x, y];

    public IReadOnlyList<string> Rows => [.. Enumerable.Range(0, Height).Select(y => new string([.. Enumerable.Range(0, Width).Select(x => _cells[x, y])]))];

    /// <summary>目前有幾面屏風（上下相連的 '|' 算同一面，與 <see cref="ArenaMap"/> 一致）。</summary>
    public int ScreenCount()
    {
        int count = 0;
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
                if (_cells[x, y] == '|' && (y == 0 || _cells[x, y - 1] != '|')) count++;
        return count;
    }

    /// <summary>
    /// 在兩格圍成的方框裡塗上圖塊，另一邊跟著變。大鼓一律兩格寬、屏風一律三格高，出生點與氣運點一次一個。
    /// 有方向的圖塊以點下去的那一邊為準。水與風拉出一片時繞過平台與機關，只點一格才會蓋掉。
    /// 出生點與氣運點夾在水或橫風裡自動算在內，上升氣流不會，所以蓋掉。
    /// 整張在水底的場地擦掉東西會補回水，只圈水才會抽乾。
    /// </summary>
    /// <returns>有沒有改到東西。</returns>
    public bool Paint(int x0, int y0, int x1, int y1, char tile)
    {
        if (!Tiles.Contains(tile) || !Inside(x0, y0) || !Inside(x1, y1)) return false;
        IReadOnlyList<string> before = Rows;
        (int X, int Y)[] area = [.. Area(x0, y0, x1, y1, tile)];
        // 圈到外牆不影響抽乾；只擦磚牆沒有水可抽，照樣補回水
        bool flooded = Sunken && !(tile == '.' && area.Any(c => _cells[c.X, c.Y] == 'w') && area.All(c => _cells[c.X, c.Y] is 'w' or '#' or '@'));
        if (Fills.Contains(tile) && area.Length > 1) area = [.. area.Where(c => _cells[c.X, c.Y] is '.' || Fills.Contains(_cells[c.X, c.Y])
            || tile is '^' or '!' && _cells[c.X, c.Y] is ('P' or 'L'))];
        foreach ((int x, int y) in area) Put(x, y, tile);
        if (flooded && tile is not ('}' or '{')) Flood();
        return !before.SequenceEqual(Rows);
    }

    /// <summary>填滿空間而不是擺在某一格的圖塊。</summary>
    private const string Fills = "w^!}{";

    /// <summary>整張在水底，沒有露空的格子。</summary>
    private bool Sunken => _cells.Cast<char>().Contains('w') && !_cells.Cast<char>().Any(c => c is '.' or '}' or '{');

    private void Flood()
    {
        for (int y = 1; y < Height - 1; y++)
            for (int x = 1; x < Width - 1; x++) if (_cells[x, y] == '.') _cells[x, y] = 'w';
    }

    /// <summary>這一筆會塗到哪些格子，不含另一邊的鏡射。</summary>
    public IEnumerable<(int X, int Y)> Area(int x0, int y0, int x1, int y1, char tile)
    {
        if (tile is 'P' or 'L') return [(x1, y1)];
        if (tile == '|') return Enumerable.Range(0, ArenaMap.ScreenRows).Select(i => (x1, y1 - i)).Where(c => c.Item2 > 0);
        (int left, int right, int top, int bottom) = (Math.Min(x0, x1), Math.Max(x0, x1), Math.Min(y0, y1), Math.Max(y0, y1));
        if (tile == 'O')
        {
            (top, bottom) = (y0, y0);
            // 湊成偶數格；往右湊不下就往左
            if ((right - left) % 2 == 0) _ = right < Width - 2 ? right++ : left--;
        }
        return from y in Enumerable.Range(top, bottom - top + 1) from x in Enumerable.Range(left, right - left + 1) select (x, y);
    }

    /// <summary>框住的一塊搬得動多遠：留在外牆以內。跨過正中央的只能上下搬，左右搬會和自己的鏡射撞在一起。</summary>
    public (int X, int Y) Reach(int x0, int y0, int x1, int y1, int dx, int dy)
    {
        (int left, int right, int top, int bottom) = Block(x0, y0, x1, y1);
        if (left > right || top > bottom) return (0, 0);
        // 框到屏風的一部分時，整面屏風會跟著移動，上下限也要跟著留空間
        foreach (var (_, y) in Pieces(x0, y0, x1, y1))
        {
            if (y < top) top = y;
            if (y > bottom) bottom = y;
        }
        bool centred = left < Width / 2 && right >= Width / 2;
        // 只在一邊的也不能越過中線，否則會蓋到自己的鏡像
        int least = right < Width / 2 ? 1 - left : Width / 2 - left, most = right < Width / 2 ? Width / 2 - 1 - right : Width - 2 - right;
        return (centred ? 0 : Math.Clamp(dx, least, most), Math.Clamp(dy, 1 - top, Height - 2 - bottom));
    }

    /// <summary>框裡搬得走的東西；空格不算，整張在水底時水也不算。只框到屏風一部分時自動補齊整面。</summary>
    public IEnumerable<(int X, int Y)> Pieces(int x0, int y0, int x1, int y1)
    {
        (int left, int right, int top, int bottom) = Block(x0, y0, x1, y1);
        bool sunken = Sunken;
        var seen = new HashSet<(int X, int Y)>();
        for (int y = top; y <= bottom; y++)
            for (int x = left; x <= right; x++)
            {
                char tile = _cells[x, y];
                if (tile == '.' || sunken && tile == 'w') continue;
                if (tile == '|')
                {
                    int head = y;
                    while (head > 1 && _cells[x, head - 1] == '|') head--;
                    for (int sy = head; sy < Height - 1 && _cells[x, sy] == '|'; sy++)
                        if (seen.Add((x, sy))) yield return (x, sy);
                }
                else if (seen.Add((x, y))) yield return (x, y);
            }
    }

    /// <summary>把框裡的東西搬到別處，另一邊跟著搬。蓋到的地方換成搬來的，框裡的空格不會擦掉底下的東西。</summary>
    /// <returns>有沒有改到東西。</returns>
    public bool Move(int x0, int y0, int x1, int y1, int dx, int dy) => Transfer(x0, y0, x1, y1, dx, dy, remove: true);

    /// <summary>把框裡的東西複製一份貼到別處，原處保留不動，另一邊跟著複製。</summary>
    /// <returns>有沒有改到東西。</returns>
    public bool Copy(int x0, int y0, int x1, int y1, int dx, int dy) => Transfer(x0, y0, x1, y1, dx, dy, remove: false);

    private bool Transfer(int x0, int y0, int x1, int y1, int dx, int dy, bool remove)
    {
        (dx, dy) = Reach(x0, y0, x1, y1, dx, dy);
        if (dx == 0 && dy == 0) return false;
        // 先全部拿起來再放，才不會搬到一半蓋掉自己；放的時候先放一般圖塊再放屏風，避免跨中線時蓋毀剛放下的屏風
        (int X, int Y, char Tile)[] lifted = [.. Pieces(x0, y0, x1, y1).Select(c => (c.X, c.Y, _cells[c.X, c.Y]))];
        if (lifted.Length == 0) return false;
        IReadOnlyList<string> before = Rows;
        bool sunken = Sunken;
        if (remove) foreach (var (x, y, _) in lifted) Put(x, y, '.');
        foreach (var (x, y, tile) in lifted) if (tile != '|') Put(x + dx, y + dy, tile);
        foreach (var (x, y, tile) in lifted) if (tile == '|') Put(x + dx, y + dy, tile);
        if (sunken) Flood();
        return !before.SequenceEqual(Rows);
    }

    /// <summary>方框在外牆以內的部分。</summary>
    private (int Left, int Right, int Top, int Bottom) Block(int x0, int y0, int x1, int y1) =>
        (Math.Max(1, Math.Min(x0, x1)), Math.Min(Width - 2, Math.Max(x0, x1)), Math.Max(1, Math.Min(y0, y1)), Math.Min(Height - 2, Math.Max(y0, y1)));

    private bool Inside(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

    private void Put(int x, int y, char tile)
    {
        bool side = x == 0 || x == Width - 1;
        // 最外圈擦掉就是還原成牆；密道只開在左右兩側，不含四個角
        if (side || y == 0 || y == Height - 1) tile = side && tile == '@' && y > 0 && y < Height - 1 ? '@' : '#';
        else if (tile == '@') return;
        // 屏風要三格才完整，碰到就整面拿掉
        if (_cells[x, y] == '|' && tile != '|')
        {
            int top = y;
            while (_cells[x, top - 1] == '|') top--;
            for (int i = top; _cells[x, i] == '|'; i++) Set(x, i, '.');
        }
        Set(x, y, tile);
    }

    private void Set(int x, int y, char tile)
    {
        _cells[x, y] = tile;
        _cells[Width - 1 - x, y] = ArenaMap.Flip(tile);
    }

    /// <summary>給人看的名字，沒取名時叫「自訂場地」。</summary>
    public string Shown => Name == "" ? "自訂場地" : Name;

    /// <summary>做成可以開打的場地。屏風太多時多的先不放，<see cref="ArenaCheck"/> 會指出來。</summary>
    public ArenaMap Build()
    {
        List<string> rows = [.. Rows];
        while (true)
        {
            try { return new(Shown, rows, Maps.All[Look]) { Sky = Sky }; }
            catch (ArgumentException) { rows = [.. rows.Select(r => r.Replace('|', '.'))]; }
        }
    }

    /// <summary>外觀那一行的百位以上是天候加一，沒指定時和舊版的代碼一模一樣。</summary>
    private const int SkyStep = 100;

    /// <summary>存檔與分享用的一行代碼，只有英數字、減號與底線，貼進聊天軟體不會變形。</summary>
    public string ToCode()
    {
        using var packed = new MemoryStream();
        using (var zip = new DeflateStream(packed, CompressionLevel.SmallestSize))
            zip.Write(Encoding.UTF8.GetBytes(string.Join('\n', [Name, $"{Look + (Sky is { } sky ? ((int)sky + 1) * SkyStep : 0)}", .. Rows.Select(r => r[..(Width / 2)])])));
        return Header + Convert.ToBase64String(packed.ToArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    /// <summary>讀回代碼；別人給的內容不可信，任何不合規格的都回傳 null。</summary>
    public static ArenaDraft? FromCode(string code)
    {
        const int limit = 8192;
        code = code.Trim();
        if (!code.StartsWith(Header) || code.Length > limit) return null;
        try
        {
            string body = code[Header.Length..].Replace('-', '+').Replace('_', '/');
            using var zip = new DeflateStream(new MemoryStream(Convert.FromBase64String(body.PadRight((body.Length + 3) / 4 * 4, '='))), CompressionMode.Decompress);
            var plain = new byte[limit];
            int length = zip.ReadAtLeast(plain, limit, throwOnEndOfStream: false);
            string[] lines = Encoding.UTF8.GetString(plain, 0, length).Split('\n');
            string[] half = lines[2..];
            if (length == limit || !int.TryParse(lines[1], out int dress) || dress < 0) return null;
            (int sky, int look) = Math.DivRem(dress, SkyStep);
            if (half.Length is < MinHeight or > MaxHeight || half[0].Length * 2 is < MinWidth or > MaxWidth) return null;
            if (half.Any(r => r.Length != half[0].Length || r.Any(c => !Tiles.Contains(c)))) return null;
            // 沒有的外觀來自比較新的版本，換成第一張就好
            var draft = new ArenaDraft(lines[0], look < Maps.All.Count ? look : 0, ArenaMap.Mirrored("", half.Select(r => r.Replace('|', '.')).ToArray()).Rows)
            {
                // 沒有的天候同樣來自比較新的版本，當作沒指定
                Sky = sky > 0 && sky <= Enum.GetValues<Weather>().Length ? (Weather)(sky - 1) : null,
            };
            for (int y = 0; y < draft.Height; y++)
                for (int x = 0; x < draft.Width / 2; x++) draft.Put(x, y, half[y][x]);
            return draft;
        }
        catch (Exception e) when (e is FormatException or InvalidDataException or IndexOutOfRangeException or ArgumentException) { return null; }
    }

    /// <summary>場地名字會跟著房間送到別人的畫面，看不見的字與倒寫控制和玩家名字一樣不收；表情符號照舊不收。</summary>
    private static string CleanName(string name) => Wire.CleanText(new([.. name.Where(c => !char.IsSurrogate(c))]), MaxName);
}
