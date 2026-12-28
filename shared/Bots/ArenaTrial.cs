namespace Luckfall.Shared;

/// <summary>讓電腦在一張場地上打幾場，看看熱不熱鬧、哪些平台沒人去。給自己做場地的玩家參考，不是能不能玩的條件。</summary>
/// <param name="Hits">每人每分鐘被炸到幾次；內建場地的四人局在 3.2 到 4.3 之間。</param>
/// <param name="Empty">幾乎沒人站的平台佔哪些格子。</param>
public sealed record ArenaTrial(double Hits, IReadOnlyList<(int X, int Y)> Empty)
{
    public const int Players = 4, Matches = 16;
    /// <summary>平均每格停留的時間低於全場平均的這個比例，就算沒人去。</summary>
    public const double EmptyHeat = .15;
    private const int Seconds = 180;

    /// <summary>約要 0.3 秒，畫面上請放到背景跑。場地必須先通過 <see cref="ArenaCheck"/>。</summary>
    /// <param name="threads">最多用幾個執行緒；-1 不限。對局進行中在背景跑時要少用，畫面才不會頓。</param>
    public static ArenaTrial Run(ArenaMap map, int threads = -1, NavGraph? nav = null)
    {
        nav ??= new NavGraph(map);
        var parallel = new ParallelOptions { MaxDegreeOfParallelism = threads };
        // 路徑是用到才算，先算完才能多執行緒共用；各終點寫入獨立槽位，可平行預先算好
        Parallel.For(0, nav.Count, parallel, n => nav.CostTo(0, n));
        int hits = 0;
        var visits = new int[nav.Count];
        Parallel.For(0, Matches, parallel, m =>
        {
            var sim = new MatchSim(map, [.. Enumerable.Range(0, Players).Select(i => $"{i}")], (ulong)m + 1, new() { MatchTicks = Seconds * MatchConfig.TickRate });
            BotBrain[] bots = [.. Enumerable.Range(0, Players).Select(i => new BotBrain(i, nav, (ulong)(m * 9 + i), BotLevel.Normal))];
            var inputs = new Buttons[Players];
            while (sim.Phase != MatchPhase.Finished)
            {
                for (int i = 0; i < Players; i++) inputs[i] = bots[i].Think(sim);
                sim.Step(inputs);
                foreach (GameEvent e in sim.Events) if (e.Kind == EventKind.PlayerHit) Interlocked.Increment(ref hits);
                foreach (PlayerState p in sim.Players)
                    if (p.Motion.OnGround && nav.NodeUnder(p.Motion.Pos) is >= 0 and var at) Interlocked.Increment(ref visits[at]);
            }
        });

        // 同一列相連的格子是一座平台；左右對稱的兩座合併計算
        // 鼓底下之類本來就進不去的空隙不算
        int home = nav.NodeUnder(map.PlayerSpawns[0]);
        int[] stands = [.. Enumerable.Range(0, nav.Count).Where(n => nav.CanStand(n) && nav.CostTo(home, n) != int.MaxValue)];
        (int X, int Y) Cell(int n) => (ArenaMap.ToTile(nav.Feet(n).X), ArenaMap.ToTile(nav.Feet(n).Y));
        var platforms = new List<List<int>>();
        foreach (int n in stands)
        {
            (int x, int y) = Cell(n);
            if (platforms.Count > 0 && Cell(platforms[^1][^1]) == (x - 1, y)) platforms[^1].Add(n);
            else platforms.Add([n]);
        }
        double average = stands.Sum(n => (long)visits[n]) / (double)stands.Length;
        // 鼓邊和牆角的零碎一兩格本來就沒人站
        IEnumerable<int> empty = platforms.Where(p => p.Count >= 3).GroupBy(p => (Cell(p[0]).Y, Math.Min(Cell(p[0]).X, map.Width - 1 - Cell(p[^1]).X)))
            .Where(g => g.SelectMany(p => p).Average(n => visits[n]) < average * EmptyHeat).SelectMany(g => g).SelectMany(p => p);
        return new(hits / (double)(Matches * Players) / (Seconds / 60.0), [.. empty.Select(Cell)]);
    }
}
