using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>炸開的爆竹留下的紅紙屑，落在平台與地上不會消失，打得愈久地上愈紅。純裝飾。</summary>
public sealed partial class ScrapView(ArenaMap map) : Node2D
{
    /// <summary>再多就從最舊的開始收走。</summary>
    private const int Most = 600;
    private const int PerBlast = 14;
    /// <summary>紙屑往兩旁飄開的寬度。</summary>
    private const float Spread = 46;
    private const float FallSpeed = 95;
    private const int S = ArenaMap.TileSize;
    private static readonly Color[] Colors = [new("b8382c"), new("d8503a"), new("8f2a24"), new("b8382c"), new("e0a030")];

    /// <param name="Lands">飄到地上的時刻，在那之前還在空中，不畫。</param>
    private readonly record struct Scrap(Vector2 At, Vector2 Size, Color Color, float Lands);

    private readonly Queue<Scrap> _scraps = [];
    private float _time, _settled;
    private IReadOnlySet<(int X, int Y)> _open = new HashSet<(int, int)>();

    public ScrapView() : this(Maps.Courtyard) { }

    public override void _Ready() => SetProcess(false);

    /// <summary>木匠拆開的平台上不留紙屑，復原後再露出來。</summary>
    public void Gap(IReadOnlySet<(int X, int Y)> open)
    {
        _open = open;
        QueueRedraw();
    }

    public void Scatter(Vector2 from, bool big)
    {
        for (int i = 0; i < (big ? PerBlast * 2 : PerBlast); i++)
        {
            // 兩個亂數相加，中間密、兩旁疏
            float x = from.X + (Random.Shared.NextSingle() + Random.Shared.NextSingle() - 1) * Spread * (big ? 1.6f : 1);
            if (Floor(x, from.Y) is not { } floor) continue;
            var size = Random.Shared.Next(3) == 0 ? new Vector2(1, 1) : new Vector2(2, 1);
            float lands = _time + .25f + Math.Max(0, floor - from.Y) / FallSpeed + Random.Shared.NextSingle() * .5f;
            _scraps.Enqueue(new(new Vector2(Mathf.Round(x), floor - 1 + Random.Shared.Next(2)), size, Colors[Random.Shared.Next(Colors.Length)], lands));
            _settled = Math.Max(_settled, lands);
        }
        while (_scraps.Count > Most) _scraps.Dequeue();
        SetProcess(true);
    }

    /// <summary>從爆炸的高度往下找到第一個站得住的面；掉進水池、滾貨道上或場外就沒有。</summary>
    private float? Floor(float x, float y)
    {
        int column = ArenaMap.ToTile(x);
        if (column < 1 || column >= map.Width - 1) return null;
        for (int row = Math.Max(0, ArenaMap.ToTile(y)); row < map.Height; row++)
        {
            // 整張在水底時沉到底下的平台與海床，不然龍宮打再久地上也不會紅
            if (map.WaterAt(column, row) && !map.Sunken) return null;
            Tile tile = map.At(column, row);
            if (tile == Tile.Empty) continue;
            bool buried = tile == Tile.Solid && map.At(column, row - 1) == Tile.Solid;
            return tile == Tile.Drum || buried || map.BeltAt(column, row) != 0 ? null : row * S;
        }
        return null;
    }

    public override void _Process(double delta)
    {
        _time += (float)delta;
        QueueRedraw();
        // 都落定了就不必再重畫
        if (_time > _settled) SetProcess(false);
    }

    public override void _Draw()
    {
        foreach (Scrap s in _scraps) if (s.Lands <= _time && (_open.Count == 0 || !_open.Contains((ArenaMap.ToTile(s.At.X), ArenaMap.ToTile(s.At.Y + 2))))) DrawRect(new Rect2(s.At, s.Size), s.Color);
    }
}
