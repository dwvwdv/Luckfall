// 用電腦對戰量測場地，改地圖前後用同一版程式各跑一次來比較：
//   dotnet run --project tools/MapReport -c Release -- 石窟 戲台 /tmp/草稿.txt --matches=160
// 加 --table 只印 docs/02_maps.md「場地大小與人數」那張表：兩、三、四、八個普通電腦每人每分鐘命中幾次。
// 不給名稱就跑全部地圖；--twist=bags、bombs、both 或 fireworks 用特別玩法量。文字檔是地圖的左半邊，每列一行，寫法和 Maps.cs 相同，不必先放進遊戲。
using Luckfall.Shared;

int matches = 160, seconds = 300;
var twist = Twist.None;
bool table = false;
var maps = new List<ArenaMap>();
foreach (string arg in args)
{
    if (arg.StartsWith("--matches=")) matches = int.Parse(arg[10..]);
    else if (arg.StartsWith("--seconds=")) seconds = int.Parse(arg[10..]);
    else if (arg == "--table") table = true;
    else if (arg.StartsWith("--twist=")) twist = Enum.Parse<Twist>(arg[8..], true);
    else if (Maps.All.Find(m => m.Name == arg) is { } known) maps.Add(known);
    else if (File.Exists(arg)) maps.Add(ArenaMap.Mirrored(Path.GetFileNameWithoutExtension(arg), [.. File.ReadLines(arg).Where(l => l != "")]));
    else { Console.Error.WriteLine($"沒有這張地圖，也沒有這個檔案：{arg}"); return 1; }
}
if (maps.Count == 0) maps = Maps.All;

int[] crowds = [2, 3, 4, 8];
if (table) Console.WriteLine($"| 場地 | {string.Join(" | ", crowds)} |\n|---|---|---|---|---|");
foreach (ArenaMap map in maps)
{
    var nav = new NavGraph(map);
    // 路徑是用到才算，先算完才能多執行緒共用
    for (int n = 0; n < nav.Count; n++) nav.CostTo(0, n);
    if (table)
    {
        Console.WriteLine($"| {map.Name} | {string.Join(" | ", crowds.Select(n => Run(map, nav, n, _ => BotLevel.Normal)).Select(t => $"{HitRate(t):F2}"))} |");
        continue;
    }
    Console.WriteLine($"\n## {map.Name}（{map.Width}×{map.Height}，每組 {matches} 場、每場 {seconds} 秒{(twist == Twist.None ? "" : $"、{Twists.All[(int)twist].Name}")}）");
    foreach ((int players, BotLevel level) in new[] { (4, BotLevel.Normal), (8, BotLevel.Normal), (8, BotLevel.Hard) })
        Report($"{players} 人{BotTuning.All[(int)level].Name}", Run(map, nav, players, _ => level));
    Tally mixed = Run(map, nav, 6, seat => (BotLevel)(seat % 3));
    double[] luck = [.. mixed.LuckByLevel.Select(l => l / (matches * 2.0))];
    // 比例越高，表示亂玩也拿得到氣運；測試要求低於 0.6
    Console.WriteLine($"- 難度混戰的平均氣運：輕鬆 {luck[0]:F0}、普通 {luck[1]:F0}、困難 {luck[2]:F0}，輕鬆是普通的 {luck[0] / luck[1]:P0}");
    Tally few = Run(map, nav, 4, _ => BotLevel.Normal, detail: true);
    Console.WriteLine($"- 氣運點（4 人）：{string.Join("；", few.Points.OrderBy(p => p.Key.Y).ThenBy(p => p.Key.X).Select(p =>
        $"{Cell(p.Key)} {p.Value.Ticks / 30.0 / Math.Max(1, p.Value.Taken):F1} 秒撿走一半，{1 - p.Value.Taken / (double)p.Value.Born:P0} 沒人撿"))}");
    Console.WriteLine($"- 出生點（4 人平均最終氣運）：{string.Join("、", few.Spawns.OrderBy(p => p.Key.Y).ThenBy(p => p.Key.X).Select(p =>
        $"{Cell(p.Key)} {p.Value.Mean:F0}±{p.Value.Error:F0}"))}");
    Console.WriteLine($"- 各層停留（4 人，1 為平均）：{string.Join("、", Floors(nav, few.Visits).Select(f => $"第 {f.Row} 列 {f.Heat:F2}"))}");
}
return 0;

void Report(string title, Tally t) => Console.WriteLine(
    $"- {title}：每人每分鐘命中 {HitRate(t):F2}（自炸 {t.SelfHits / (double)Math.Max(1, t.Hits):P0}），每場換榜首 {t.LeadChanges / matches} 次，勝率 "
    + string.Join("、", Professions.All.Select((p, i) => $"{p.Name} {t.Wins[i] / (double)matches:P0}")));

static double HitRate(Tally t) => t.Hits / (t.PlayerTicks / 1800.0);

// 左右對稱，折到左半邊一起算
static (int X, int Y) Fold(ArenaMap map, Vec2 p) =>
    (Math.Min(ArenaMap.ToTile(p.X), map.Width - 1 - ArenaMap.ToTile(p.X)), ArenaMap.ToTile(p.Y - 1));

static string Cell((int X, int Y) c) => $"({c.X},{c.Y})";

static IEnumerable<(int Row, double Heat)> Floors(NavGraph nav, long[] visits)
{
    double average = visits.Sum() / (double)nav.Count;
    return Enumerable.Range(0, nav.Count).GroupBy(n => ArenaMap.ToTile(nav.Feet(n).Y)).OrderBy(g => g.Key)
        .Select(g => (g.Key, g.Average(n => visits[n]) / average));
}

Tally Run(ArenaMap map, NavGraph nav, int players, Func<int, BotLevel> level, bool detail = false)
{
    var total = new Tally(nav.Count);
    Parallel.For(0, matches, m =>
    {
        // 職業與難度跟著場次輪換座位
        Profession[] cast = [.. Enumerable.Range(0, players).Select(i => (Profession)((i + m) % Professions.All.Count))];
        var sim = new MatchSim(map, [.. cast.Select((_, i) => $"{i}")], (ulong)m + 7000, twist.Apply(new() { MatchTicks = seconds * MatchConfig.TickRate }), cast);
        BotBrain[] bots = [.. Enumerable.Range(0, players).Select(i => new BotBrain(i, nav, (ulong)(m * 50 + i), level(i + m)))];
        var puppeteer = new Puppeteer(nav, (ulong)m);
        (int, int)[] spawns = [.. sim.Players.Select(p => Fold(map, p.Motion.Pos))];
        var inputs = new Buttons[players];
        var mine = new Tally(nav.Count);
        var falling = new List<((int, int) Point, int Tick, HashSet<int> Orbs, int Size)>();
        int leader = -1;
        while (sim.Phase != MatchPhase.Finished)
        {
            for (int i = 0; i < players; i++) inputs[i] = bots[i].Think(sim);
            puppeteer.Drive(sim);
            sim.Step(inputs);
            mine.PlayerTicks += players;
            foreach (GameEvent e in sim.Events)
            {
                if (e.Kind == EventKind.PlayerHit) { mine.Hits++; if (e.PlayerId == e.OtherId) mine.SelfHits++; }
                if (!detail || e.Kind != EventKind.NaturalSpawned) continue;
                HashSet<int> orbs = [.. sim.Orbs.Where(o => o.Natural && o.Life >= sim.Config.NaturalLifeTicks - 1).Select(o => o.Id)];
                falling.Add((Fold(map, e.Pos), sim.Tick, orbs, orbs.Count));
                mine.Point(Fold(map, e.Pos), 1, 0, 0);
            }
            int first = sim.Ranking()[0].PlayerId;
            if (first != leader) (leader, mine.LeadChanges) = (first, mine.LeadChanges + 1);
            if (!detail) continue;

            foreach (PlayerState p in sim.Players)
                if (p.Motion.OnGround && nav.NodeUnder(p.Motion.Pos) is >= 0 and var node) mine.Visits[node]++;
            if (falling.Count == 0) continue;
            HashSet<int> left = [.. sim.Orbs.Select(o => o.Id)];
            falling.RemoveAll(f =>
            {
                f.Orbs.IntersectWith(left);
                if (sim.Tick - f.Tick >= sim.Config.NaturalLifeTicks) return true;
                if (f.Orbs.Count * 2 > f.Size) return false;
                mine.Point(f.Point, 0, 1, sim.Tick - f.Tick);
                return true;
            });
        }
        // 結束時還來不及撿的不算沒人撿
        foreach (var f in falling) mine.Point(f.Point, -1, 0, 0);
        foreach (PlayerState p in sim.Players)
        {
            mine.LuckByLevel[(int)level(p.Id + m)] += p.Luck;
            mine.Spawn(spawns[p.Id], p.Luck);
        }
        foreach (RankEntry r in sim.Ranking().Where(r => r.Rank == 1)) mine.Wins[(int)cast[r.PlayerId]]++;
        lock (total) total.Add(mine);
    });
    return total;
}

sealed class Tally(int nodes)
{
    public long Hits, SelfHits, PlayerTicks;
    public int LeadChanges;
    public readonly long[] LuckByLevel = new long[3], Visits = new long[nodes];
    public readonly int[] Wins = new int[Professions.All.Count];
    public readonly Dictionary<(int X, int Y), (int Born, int Taken, long Ticks)> Points = [];
    public readonly Dictionary<(int X, int Y), Sample> Spawns = [];

    public readonly record struct Sample(int Count, double Sum, double Squares)
    {
        public double Mean => Sum / Count;
        public double Error => Math.Sqrt(Math.Max(0, Squares / Count - Mean * Mean) / Count);
    }

    public void Point((int, int) at, int born, int taken, long ticks)
    {
        var p = Points.GetValueOrDefault(at);
        Points[at] = (p.Born + born, p.Taken + taken, p.Ticks + ticks);
    }

    public void Spawn((int, int) at, double luck)
    {
        Sample s = Spawns.GetValueOrDefault(at);
        Spawns[at] = new(s.Count + 1, s.Sum + luck, s.Squares + luck * luck);
    }

    public void Add(Tally o)
    {
        (Hits, SelfHits, PlayerTicks, LeadChanges) = (Hits + o.Hits, SelfHits + o.SelfHits, PlayerTicks + o.PlayerTicks, LeadChanges + o.LeadChanges);
        for (int i = 0; i < LuckByLevel.Length; i++) LuckByLevel[i] += o.LuckByLevel[i];
        for (int i = 0; i < Visits.Length; i++) Visits[i] += o.Visits[i];
        for (int i = 0; i < Wins.Length; i++) Wins[i] += o.Wins[i];
        foreach (var (at, p) in o.Points) Point(at, p.Born, p.Taken, p.Ticks);
        foreach (var (at, s) in o.Spawns)
        {
            Sample mine = Spawns.GetValueOrDefault(at);
            Spawns[at] = new(mine.Count + s.Count, mine.Sum + s.Sum, mine.Squares + s.Squares);
        }
    }
}
