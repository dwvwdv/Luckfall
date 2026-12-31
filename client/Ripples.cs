using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>水面的浪：有人落水或爆竹炸開時，從那裡往兩邊傳，碰到池邊就停。只影響畫面。</summary>
public sealed class Ripples(ArenaMap map)
{
    /// <summary>一道浪傳多快、多寬、多久平息，以及水面最多起伏多少。</summary>
    private const float Speed = 85, Width = 20, Seconds = 1.8f, Tallest = 9;
    /// <summary>爆炸掀起的水柱多高、半寬多少、幾秒落回水面。</summary>
    private const float JetTall = 58, JetWidth = 11, JetSeconds = .6f;
    private const int Most = 24;
    /// <summary>爆炸離水面超過這個距離就掀不起浪。</summary>
    public const float Reach = 60;

    /// <param name="Left">這道浪所在的水面，左右到哪裡為止。</param>
    /// <param name="Jet">水柱噴多高，0 就只有浪。</param>
    private record struct Wave(int Row, float Left, float Right, float X, float Tall, float Age, float Jet);
    private readonly List<Wave> _waves = [];

    /// <summary>水只看原本的場地，木作不會蓋掉水面。</summary>
    private readonly ArenaMap _water = map;

    /// <summary>加上木作的地形，木牆擋得住爆炸與水柱。</summary>
    public ArenaMap Ground { private get; set; } = map;

    public void Update(float delta)
    {
        for (int i = 0; i < _waves.Count; i++) _waves[i] = _waves[i] with { Age = _waves[i].Age + delta };
        _waves.RemoveAll(w => w.Age >= Seconds);
    }

    /// <summary>從水面上的一點掀起一道浪；那裡沒有水面就不管。</summary>
    /// <param name="jet">同時噴起水柱，0 到 1；0 就只有浪。</param>
    public void Stir(Vec2 surface, float tall, float jet = 0)
    {
        int column = ArenaMap.ToTile(surface.X), row = ArenaMap.ToTile(surface.Y);
        if (!Surface(column, row)) return;
        int left = column, right = column;
        while (Surface(left - 1, row)) left--;
        while (Surface(right + 1, row)) right++;
        // 上面有實心樓板就只噴到樓板底下
        float room = 0;
        while (room < JetTall && !Ground.SolidAt(surface.X, row * ArenaMap.TileSize - room - 1)) room += 4;
        if (_waves.Count >= Most) _waves.RemoveAt(0);
        _waves.Add(new(row, left * ArenaMap.TileSize, (right + 1) * ArenaMap.TileSize, surface.X, tall, 0, MathF.Min(JetTall * jet, room)));
    }

    /// <summary>爆炸正上方或正下方的水面，以及掀得多厲害（0 到 1）；太遠或隔著牆是 null。</summary>
    public (Vec2 Surface, float Force)? Blast(Vec2 at)
    {
        int column = ArenaMap.ToTile(at.X), middle = ArenaMap.ToTile(at.Y), far = (int)(Reach / ArenaMap.TileSize) + 1;
        (Vec2, float)? best = null;
        for (int row = middle - far; row <= middle + far; row++)
        {
            if (!Surface(column, row)) continue;
            var surface = new Vec2(at.X, row * ArenaMap.TileSize + 2);
            float force = 1 - MathF.Abs(surface.Y - at.Y) / Reach;
            if (force > (best?.Item2 ?? 0) && Ground.HasLineOfSight(at, surface)) best = (surface, force);
        }
        return best;
    }

    /// <summary>這一列水面在 x 被浪推高多少，往上是負的。</summary>
    public float Lift(int row, float x)
    {
        float lift = 0, jet = 0;
        foreach (Wave w in _waves)
        {
            if (w.Row != row || x < w.Left || x >= w.Right) continue;
            float off = MathF.Abs(x - w.X) - Speed * w.Age, fade = 1 - w.Age / Seconds;
            lift -= w.Tall * fade * fade * MathF.Exp(-off * off / (Width * Width)) * MathF.Cos(off * .16f);
            float t = w.Age / JetSeconds, side = (x - w.X) / JetWidth;
            // 水柱上窄下寬，衝得快、落得慢
            if (w.Jet > 0 && t < 1) jet = MathF.Max(jet, w.Jet * MathF.Sin(MathF.PI * MathF.Sqrt(t)) * MathF.Exp(-side * side));
        }
        return Math.Clamp(lift, -Tallest, Tallest / 2) - jet;
    }

    /// <summary>露天的水面：和畫水的地方一樣，平台底下的水看不到水面，不會起浪或噴水柱。</summary>
    private bool Surface(int x, int y) => _water.WaterAt(x, y) && !_water.WaterAt(x, y - 1) && _water.At(x, y - 1) == Tile.Empty;
}
