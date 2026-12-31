using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>大鼓與它在各場地的樣子（布棚、染缸、竹床）：被踩時往下凹，再彈回來晃兩下。</summary>
public partial class DrumView(ArenaMap map) : Node2D
{
    private const int S = ArenaMap.TileSize;
    private const float Seconds = .4f, Dent = 6;
    // 市集的鼓換成攤位的布棚；底下懸空時不畫腳
    private readonly bool _awning = map.Look == Maps.Market;
    private readonly Texture2D _art = map.Look == Maps.Market ? Art.Awning : map.Look == Maps.Dyeworks ? Art.Vat : map.Look == Maps.BambooGrove ? Art.BambooSpring : Art.Drum;
    private readonly (int X, int Y)[] _drums = [.. Pairs(map)];
    /// <summary>每面鼓被踩之後過了多久。</summary>
    private readonly Dictionary<int, float> _ages = [];

    public DrumView() : this(Maps.Courtyard) { }

    /// <summary>一面鼓兩格寬，相連的鼓由左往右兩格一組，這裡是左邊那格。</summary>
    private static IEnumerable<(int, int)> Pairs(ArenaMap map)
    {
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
                if (map.At(x, y) == Tile.Drum) yield return (x++, y);
    }

    /// <param name="feet">踩上去的那隻腳。</param>
    public void Thump(Vector2 feet)
    {
        // 並排的鼓兩邊都放寬了一點，會重疊；踩在誰上面看誰的中心比較近
        int hit = -1;
        float best = float.MaxValue;
        for (int i = 0; i < _drums.Length; i++)
        {
            var d = _drums[i];
            float off = Mathf.Abs(feet.X - (d.X + 1) * S);
            if (feet.X >= d.X * S - 6 && feet.X <= (d.X + 2) * S + 6 && Mathf.Abs(feet.Y - d.Y * S) < S * 2 && off < best) (hit, best) = (i, off);
        }
        if (hit < 0) return;
        _ages[hit] = 0;
        QueueRedraw();
    }

    public override void _Process(double delta)
    {
        if (_ages.Count == 0) return;
        foreach (int i in _ages.Keys.ToArray())
            if ((_ages[i] += (float)delta) >= Seconds) _ages.Remove(i);
        QueueRedraw();
    }

    public override void _Draw()
    {
        for (int i = 0; i < _drums.Length; i++)
        {
            (int x, int y) = _drums[i];
            float left = _ages.TryGetValue(i, out float age) ? 1 - age / Seconds : 0;
            float dip = Mathf.Round(Dent * left * left * Mathf.Cos((1 - left) * Mathf.Pi * 3));
            for (int half = 0; half < 2 && map.At(x + half, y) == Tile.Drum; half++)
            {
                int tall = _awning && map.At(x + half, y + 1) != Tile.Solid ? 11 : S;
                DrawTextureRectRegion(_art, new Rect2((x + half) * S, y * S + dip, S, tall - dip), new Rect2(half * S, 0, S, tall));
            }
        }
    }
}
