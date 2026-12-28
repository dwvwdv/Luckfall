namespace Luckfall.Shared;

/// <summary>檢查一張場地能不能玩：每個人都走得到每個地方，機關擺得有用。內建與玩家自己做的場地用同一套規則。</summary>
public static class ArenaCheck
{
    /// <summary>上升氣流至少要這麼高，否則搭上去和跳一下差不多。</summary>
    public const int MinDraft = 7;
    public const int MinLuck = 4;

    /// <param name="Cells">問題在哪幾格；整張場地的問題是空的。</param>
    public sealed record Problem(string Text, IReadOnlyList<(int X, int Y)> Cells);

    public static List<Problem> Run(ArenaDraft draft) => Run(draft, out _, out _);

    /// <summary>同時回傳建好的地圖與尋路圖，讓後續試打或檢查不可達平台不必重算。</summary>
    public static List<Problem> Run(ArenaDraft draft, out ArenaMap map, out NavGraph nav)
    {
        map = draft.Build();
        List<Problem> problems = Run(map, out nav);
        if (draft.ScreenCount() > ArenaMap.MaxScreens)
        {
            (int X, int Y)[] screens = [.. from y in Enumerable.Range(0, draft.Height) from x in Enumerable.Range(0, draft.Width) where draft[x, y] == '|' select (x, y)];
            problems.Insert(0, new($"屏風左右合計最多 {ArenaMap.MaxScreens} 面", screens));
        }
        return problems;
    }

    /// <summary>找出所有問題，沒有就是可以玩。要建尋路圖，大場地需要一點時間，畫面上請放到背景跑。</summary>
    public static List<Problem> Run(ArenaMap map) => Run(map, out _);

    /// <summary>找出所有問題並回傳這張地圖的尋路圖。</summary>
    public static List<Problem> Run(ArenaMap map, out NavGraph nav)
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

        nav = new NavGraph(map);
        NavGraph graph = nav;
        // 出生點的腳底正下方要踩得到東西，而且不能是一出場就被彈走的鼓
        (int, int) Cell(Vec2 p) => (ArenaMap.ToTile(p.X), ArenaMap.ToTile(p.Y - 1));
        bool Stands(Vec2 s) => graph.NodeUnder(s) is >= 0 and var n && graph.CanStand(n) && map.At(ArenaMap.ToTile(s.X), ArenaMap.ToTile(s.Y)) != Shared.Tile.Empty
            && !map.CloudAt(ArenaMap.ToTile(s.X), ArenaMap.ToTile(s.Y));
        Report("出生點要在地面或平台正上方，不能在鼓或雲台上", map.PlayerSpawns.Where(s => !Stands(s)).Select(Cell));
        Report("出生點離屏風太近", map.PlayerSpawns.Where(s => map.Screens.Any(at => MathF.Abs(s.X - at.X) < ArenaMap.TileSize && s.DistanceTo(at) < 3 * ArenaMap.TileSize)).Select(Cell));
        int[] spawns = [.. map.PlayerSpawns.Where(Stands).Select(graph.NodeUnder)];
        if (spawns.Length == 0) return problems;
        int home = spawns[0];
        // 從 home 出發走得到哪些點只需正向散開一次，不必對每個終點重算最短路
        bool[] reached = ReachableFrom(graph, home);
        Report("這個出生點和其他人不相通", map.PlayerSpawns.Where(s => Stands(s) && (!reached[graph.NodeUnder(s)] || graph.CostTo(graph.NodeUnder(s), home) == int.MaxValue)).Select(Cell));
        Report("這個氣運點走不到", map.LuckSpawns.Where(l => map.SolidAt(l.X, l.Y) || graph.NodeBelow(l) is var n && (n < 0 || !reached[n])).Select(Cell));
        // 走得進去卻出不來才算；本來就到不了的密閉空間不影響遊戲
        Report("走進這裡就出不來了", Enumerable.Range(0, graph.Count)
            .Where(n => graph.CanStand(n) && reached[n] && graph.CostTo(n, home) == int.MaxValue).Select(n => Cell(graph.Feet(n))));
        return problems;
    }

    /// <summary>站得住卻上不去的平台，回傳腳下那一格。不影響能不能玩，只提醒畫場地的人。</summary>
    /// <param name="map">已經通過 <see cref="Run(ArenaMap)"/> 的場地。</param>
    public static List<(int X, int Y)> Unreached(ArenaMap map) => Unreached(map, new NavGraph(map));

    /// <summary>沿用已建好的尋路圖找出站得住卻上不去的平台。</summary>
    public static List<(int X, int Y)> Unreached(ArenaMap map, NavGraph nav)
    {
        int home = map.PlayerSpawns.Select(nav.NodeUnder).FirstOrDefault(n => n >= 0 && nav.CanStand(n), -1);
        if (home < 0) return [];
        bool[] reached = ReachableFrom(nav, home);
        (int X, int Y) Floor(int n) => (ArenaMap.ToTile(nav.Feet(n).X), ArenaMap.ToTile(nav.Feet(n).Y));
        Dictionary<(int X, int Y), bool> floors = Enumerable.Range(0, nav.Count).ToDictionary(Floor, n => reached[n]);
        // 同一塊平台只要有一格上得去就算；滾貨道會把人從牆角帶走，那幾格不必提醒
        bool Alone((int X, int Y) at)
        {
            for (int side = -1; side <= 1; side += 2)
                for (int x = at.X; floors.TryGetValue((x, at.Y), out bool up); x += side) if (up) return false;
            return true;
        }
        // 鼓或平台直接疊在另一塊上面時，底下那塊本來就沒有地方站
        return [.. floors.Keys.Where(c => map.At(c.X, c.Y - 1) == Shared.Tile.Empty && Alone(c))];
    }

    private static bool[] ReachableFrom(NavGraph nav, int start)
    {
        var reached = new bool[nav.Count];
        reached[start] = true;
        var open = new Queue<int>();
        open.Enqueue(start);
        while (open.TryDequeue(out int from))
            foreach (NavGraph.Edge e in nav.EdgesFrom(from))
                if (!reached[e.To]) { reached[e.To] = true; open.Enqueue(e.To); }
        return reached;
    }
}
