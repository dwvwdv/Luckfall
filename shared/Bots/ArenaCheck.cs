namespace Luckfall.Shared;

/// <summary>檢查一張場地能不能玩：每個人都走得到每個地方，機關擺得有用。內建與玩家自己做的場地用同一套規則。</summary>
public static class ArenaCheck
{
    /// <summary>上升氣流至少要這麼高，否則搭上去和跳一下差不多。</summary>
    public const int MinDraft = 7;
    public const int MinLuck = 4;

    /// <param name="Cells">問題在哪幾格；整張場地的問題是空的。</param>
    public sealed record Problem(string Text, IReadOnlyList<(int X, int Y)> Cells);

    public static List<Problem> Run(ArenaDraft draft)
    {
        List<Problem> problems = Run(draft.Build());
        (int X, int Y)[] screens = [.. from y in Enumerable.Range(0, draft.Height) from x in Enumerable.Range(0, draft.Width) where draft[x, y] == '|' select (x, y)];
        if (screens.Length > ArenaMap.MaxScreens * ArenaMap.ScreenRows) problems.Insert(0, new($"屏風左右合計最多 {ArenaMap.MaxScreens} 面", screens));
        return problems;
    }

    /// <summary>找出所有問題，沒有就是可以玩。要建尋路圖，大場地需要一點時間，畫面上請放到背景跑。</summary>
    public static List<Problem> Run(ArenaMap map)
    {
        var problems = new List<Problem>();
        void Report(string text, IEnumerable<(int, int)> cells) { if (cells.ToArray() is { Length: > 0 } where) problems.Add(new(text, where)); }
        (int X, int Y)[] all = [.. from y in Enumerable.Range(0, map.Height) from x in Enumerable.Range(0, map.Width) select (x, y)];
        char Tile(int x, int y) => x < 0 || y < 0 || x >= map.Width || y >= map.Height ? '#' : map.Rows[y][x];
        IEnumerable<(int X, int Y)> Of(char tile) => all.Where(c => Tile(c.X, c.Y) == tile);
        // 同一格往上下（或左右）連續幾格相同
        int Run(int x, int y, int dx, int dy, Func<int, int, bool> same)
        {
            int n = 1;
            for (int side = -1; side <= 1; side += 2)
                for (int i = 1; same(x + dx * i * side, y + dy * i * side); i++) n++;
            return n;
        }

        Report("最外圈要是牆", all.Where(c => (c.X == 0 || c.Y == 0 || c.X == map.Width - 1 || c.Y == map.Height - 1) && map.At(c.X, c.Y) != Shared.Tile.Solid));
        if (map.PlayerSpawns.Count < MatchSim.MaxPlayers)
            problems.Add(new($"出生點要 {MatchSim.MaxPlayers} 個，現在 {map.PlayerSpawns.Count} 個", []));
        if (map.LuckSpawns.Count < MinLuck)
            problems.Add(new($"氣運點至少 {MinLuck} 個，現在 {map.LuckSpawns.Count} 個", []));

        Report("這裡只有一格高，人鑽不過去", all.Where(c => c.X > 0 && c.X < map.Width - 1 && map.At(c.X, c.Y) == Shared.Tile.Empty
            && map.At(c.X, c.Y - 1) == Shared.Tile.Solid && map.At(c.X, c.Y + 1) != Shared.Tile.Empty));
        Report("大鼓要兩格一組", Of('O').Where(c => Run(c.X, c.Y, 1, 0, (x, y) => Tile(x, y) == 'O') % 2 != 0));
        // 氣流穿過一層平台會斷開一格，仍算同一道
        Report($"上升氣流至少 {MinDraft} 格高才搭得上樓", Of('^').Where(c => Run(c.X, c.Y, 0, 1, (x, y) =>
            map.WindAt(x, y) || map.At(x, y) != Shared.Tile.Solid && map.WindAt(x, y - 1) && map.WindAt(x, y + 1)) < MinDraft));
        bool Spout(int x, int y) => map.GeyserAt(x, y) || map.At(x, y) != Shared.Tile.Solid && map.GeyserAt(x, y - 1) && map.GeyserAt(x, y + 1);
        Report($"間歇泉要從地面或池底噴起，至少 {MinDraft} 格高", Of('!').Where(c =>
        {
            int foot = c.Y;
            while (Spout(c.X, foot + 1)) foot++;
            return Run(c.X, c.Y, 0, 1, Spout) < MinDraft || map.At(c.X, foot + 1) == Shared.Tile.Empty;
        }));
        Report("密道口要開在兩側的牆上，至少兩格高，下面要有地面", Of('@').Where(c =>
        {
            int inner = c.X == 0 ? 1 : map.Width - 2, foot = c.Y;
            while (Tile(c.X, foot + 1) == '@') foot++;
            return c.X != 0 && c.X != map.Width - 1 || Run(c.X, c.Y, 0, 1, (x, y) => Tile(x, y) == '@') < 2
                || map.At(inner, c.Y) == Shared.Tile.Solid || map.At(inner, foot + 1) == Shared.Tile.Empty;
        }));
        Report("屏風要三格高，而且站在地面或平台上", Of('|').Where(c =>
        {
            int foot = c.Y;
            while (Tile(c.X, foot + 1) == '|') foot++;
            return Run(c.X, c.Y, 0, 1, (x, y) => Tile(x, y) == '|') != ArenaMap.ScreenRows || map.At(c.X, foot + 1) is not (Shared.Tile.Solid or Shared.Tile.OneWay) || map.CloudAt(c.X, foot + 1);
        }));

        var nav = new NavGraph(map);
        // 出生點的腳底正下方要踩得到東西，而且不能是一出場就被彈走的鼓
        (int, int) Cell(Vec2 p) => (ArenaMap.ToTile(p.X), ArenaMap.ToTile(p.Y - 1));
        bool Stands(Vec2 s) => nav.NodeUnder(s) is >= 0 and var n && nav.CanStand(n) && map.At(ArenaMap.ToTile(s.X), ArenaMap.ToTile(s.Y)) != Shared.Tile.Empty
            && !map.CloudAt(ArenaMap.ToTile(s.X), ArenaMap.ToTile(s.Y));
        Report("出生點要在地面或平台正上方，不能在鼓或雲台上", map.PlayerSpawns.Where(s => !Stands(s)).Select(Cell));
        Report("出生點離屏風太近", map.PlayerSpawns.Where(s => map.Screens.Any(at => MathF.Abs(s.X - at.X) < ArenaMap.TileSize && s.DistanceTo(at) < 3 * ArenaMap.TileSize)).Select(Cell));
        int[] spawns = [.. map.PlayerSpawns.Where(Stands).Select(nav.NodeUnder)];
        if (spawns.Length == 0) return problems;
        int home = spawns[0];
        Report("這個出生點和其他人不相通", map.PlayerSpawns.Where(s => Stands(s) && (nav.CostTo(home, nav.NodeUnder(s)) == int.MaxValue || nav.CostTo(nav.NodeUnder(s), home) == int.MaxValue)).Select(Cell));
        Report("這個氣運點走不到", map.LuckSpawns.Where(l => map.SolidAt(l.X, l.Y) || nav.NodeBelow(l) is var n && (n < 0 || nav.CostTo(home, n) == int.MaxValue)).Select(Cell));
        // 走得進去卻出不來才算；本來就到不了的密閉空間不影響遊戲
        Report("走進這裡就出不來了", Enumerable.Range(0, nav.Count)
            .Where(n => nav.CanStand(n) && nav.CostTo(n, home) == int.MaxValue && nav.CostTo(home, n) != int.MaxValue).Select(n => Cell(nav.Feet(n))));
        return problems;
    }
}
