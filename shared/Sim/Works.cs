namespace Luckfall.Shared;

/// <summary>木匠能動的手腳：立一面擋路也擋爆炸的木牆、搭一座可以從下面跳上去的木台、把腳下的平台拆開一段。</summary>
public enum WorkKind : byte { Wall, Stage, Gap }

/// <summary>木匠改動過的一處地形，時間到就恢復原狀。</summary>
public sealed class WorkState
{
    public required int Id { get; init; }
    public required int OwnerId { get; init; }
    public required WorkSite Site { get; init; }
    public int TicksLeft;
}

/// <summary>改了哪些格子。Server 與 Client 都拿這份套到原本的場地上，得到同樣的地形。</summary>
/// <param name="X">最左邊那一格。</param>
/// <param name="Y">最上面那一格。</param>
/// <param name="Cells">動工時真的改得到的格子，每格一個位元，由上而下或由左而右。之後別的木作拆掉，也不會多長出一格把人埋住。</param>
public readonly record struct WorkSite(WorkKind Kind, int X, int Y, byte Cells)
{
    public const int WallRows = 3, Span = 5;

    /// <summary>牆立在身前多遠。再近就會卡到自己。</summary>
    private const float Reach = 22f;

    public int Count => Kind == WorkKind.Wall ? WallRows : Span;
    public (int X, int Y) At(int i) => Kind == WorkKind.Wall ? (X, Y + i) : (X + i, Y);
    public bool Has(int i) => (Cells >> i & 1) != 0;

    public IEnumerable<(int X, int Y)> Tiles()
    {
        for (int i = 0; i < Count; i++) if (Has(i)) yield return At(i);
    }

    /// <summary>
    /// 看人在哪裡決定要做什麼：站著是在身前立牆，按住下是拆腳下的平台，跳在半空是搭一座台子接住自己。
    /// 不用「上」：鍵盤與手把都沒有單獨的上鍵。
    /// </summary>
    /// <param name="ground">此刻的地形。</param>
    /// <returns>這裡什麼都改不了時是 null。</returns>
    public static WorkSite? Plan(in MotionState by, Buttons input, ArenaMap ground)
    {
        int feet = ArenaMap.ToTile(by.Pos.Y - 1), x = ArenaMap.ToTile(by.Pos.X);
        WorkSite site = !by.OnGround
                ? new(WorkKind.Stage, x - Span / 2, (int)MathF.Ceiling(by.Pos.Y / ArenaMap.TileSize), 0)
            : input.HasFlag(Buttons.Down)
                ? new(WorkKind.Gap, x - Span / 2, feet + 1, 0)
            : new(WorkKind.Wall, ArenaMap.ToTile(by.Pos.X + by.Facing * Reach), feet + 1 - WallRows, 0);
        int cells = 0;
        for (int i = 0; i < site.Count; i++)
        {
            (int cx, int cy) = site.At(i);
            if (site.Kind == WorkKind.Gap ? ground.At(cx, cy) == Tile.OneWay : ground.CanBuild(cx, cy)) cells |= 1 << i;
        }
        // 牆的最下面一格被擋住時，剩下的會浮在半空
        if (cells == 0 || site.Kind == WorkKind.Wall && (cells >> WallRows - 1 & 1) == 0) return null;
        return site with { Cells = (byte)cells };
    }

    /// <summary>依動工的先後套到場地上。</summary>
    public static ArenaMap Apply(ArenaMap map, IEnumerable<WorkSite> sites)
    {
        ArenaMap? ground = null;
        foreach (WorkSite site in sites) (ground ??= map.Copy()).Alter(site);
        return ground ?? map;
    }

    /// <summary>一格的正中央。</summary>
    public static Vec2 Center((int X, int Y) tile) => new((tile.X + .5f) * ArenaMap.TileSize, (tile.Y + .5f) * ArenaMap.TileSize);
}
