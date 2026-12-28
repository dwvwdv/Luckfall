namespace Luckfall.Shared;

/// <summary>隨機做出一張場地當底稿：一層一層排平台，撒上機關，再用 <see cref="ArenaCheck"/> 與 <see cref="ArenaTrial"/> 挑出能玩又熱鬧的。</summary>
public static class ArenaMaker
{
    private const int Tries = 60, Trials = 6;
    /// <summary>層距；一次跳躍剛好到得了。</summary>
    private const int Step = 4;

    private const string First = "雲霧竹月鶴松石霜荷楓雁桐", Second = "坪渡坊寨亭崗塢橋";

    /// <summary>替新場地取個兩個字的名字。</summary>
    public static string NameFor(ulong seed) => $"{First[(int)(seed % (ulong)First.Length)]}{Second[(int)(seed / 97 % (ulong)Second.Length)]}";

    /// <summary>平台怎麼排：整排的樓層、往中央升或降的階梯、錯落的小島、又窄又高的塔。</summary>
    private enum Layout { Rows, Stairs, Islands, Tower }

    /// <summary>約要一兩秒，畫面上請放到背景跑。同一個種子做出來的一定相同。</summary>
    /// <param name="threads">見 <see cref="ArenaTrial.Run"/>；不影響排出來的結果。</param>
    public static ArenaDraft Make(string name, ulong seed, int threads = -1)
    {
        var rng = new Random((int)(seed ^ seed >> 32));
        ArenaDraft? best = null;
        double off = double.MaxValue;
        int trials = 0;
        for (int i = 0; i < Tries && trials < Trials; i++)
        {
            ArenaDraft draft = Sketch(name, rng);
            if (ArenaCheck.Run(draft, out ArenaMap map, out NavGraph nav).Count > 0) continue;
            trials++;
            ArenaTrial trial = ArenaTrial.Run(map, threads, nav);
            // 內建場地大多在 3.3 到 4.2；沒人去的平台愈少愈好
            double miss = Math.Abs(trial.Hits - 3.75) + trial.Empty.Count * .1;
            if (miss < off) (best, off) = (draft, miss);
            if (off < .45) break;
        }
        return best ?? ArenaDraft.Blank(name);
    }

    private static ArenaDraft Sketch(string name, Random rng)
    {
        Layout layout = rng.Next(2) == 0 ? Layout.Rows : (Layout)rng.Next(1, 4);
        (int width, int height) = layout == Layout.Tower ? (ArenaDraft.MinWidth, 34) : (rng.Next(3) switch { 0 => 44, 1 => 52, _ => 56 }, rng.Next(4) == 0 ? 30 : 26);
        ArenaDraft d = ArenaDraft.Blank(name, rng.Next(Maps.All.Count)).Resize(width, height);
        int half = width / 2, ground = height - 2;
        d.Paint(1, 1, half - 1, ground - 1, '.');

        // 機關最多挑兩種，太多會看不懂
        int[] picked = [.. Enumerable.Range(0, 11).OrderBy(_ => rng.Next()).Take(rng.Next(1, 3))];

        // 每一層由左往右排幾座平台，留出上下走的空隙；上下層的空隙錯開才爬得上去
        var floors = new List<(int Left, int Right, int Y)>();
        // 一半的樓層格局中央比兩側高半層，看起來不會每張都是整齊的四排
        int raised = layout != Layout.Rows || rng.Next(2) == 0 ? half : rng.Next(half / 3, half * 2 / 3);
        int slope = layout == Layout.Stairs ? rng.Next(2) == 0 ? 1 : -1 : 0;
        bool shifted = rng.Next(2) == 0;
        for (int y = ground - Step; y > Step + 1; y -= Step, shifted = !shifted)
        {
            int x = layout == Layout.Islands ? shifted ? 1 : 5 : rng.Next(2) == 0 ? 1 : rng.Next(3, 7);
            for (int nth = 0; x < half - 3; nth++)
            {
                int right = Math.Min(half - 1, x + (layout switch { Layout.Islands => rng.Next(3, 5), Layout.Stairs => rng.Next(4, 8), _ => rng.Next(5, 11) }));
                // 剩一小截就接到中央，不留太窄的縫
                if (half - 1 - right < 4 && rng.Next(2) == 0) right = half - 1;
                char tile = rng.Next(5) switch { 0 => '#', 1 when picked.Contains(3) => rng.Next(2) == 0 ? '>' : '<', _ => '=' };
                int level = y - (x >= raised ? Step / 2 : 0) - slope * nth * Step / 2;
                int from = x;
                x = right + (layout switch { Layout.Islands => rng.Next(4, 6), Layout.Stairs => rng.Next(2, 5), _ => rng.Next(4, 8) });
                if (level <= Step || level > ground - Step) continue;
                d.Paint(from, level, right, level, tile);
                floors.Add((from, right, level));
            }
        }
        if (floors.Count == 0) return d;

        foreach (int gimmick in picked)
        {
            int x = rng.Next(3, half - 4);
            switch (gimmick)
            {
                case 0: Draft(d, x, ground - 1, rng.Next(9, 17), '^'); break;
                case 9: Draft(d, x, ground - 1, rng.Next(9, 19), '!'); break;
                case 10:
                    // 約一半的平台換成雲台
                    foreach ((int left, int right, int y) in floors.Where(f => d[f.Left, f.Y] == '=').Where(_ => rng.Next(2) == 0)) d.Paint(left, y, right, y, '*');
                    break;
                case 1: d.Paint(x, ground, x, ground, 'O'); break;
                case 2: d.Paint(1, ground, half - 1, ground, '~'); break;
                case 3: d.Paint(3, ground, half - 1, ground, rng.Next(2) == 0 ? '>' : '<'); break;
                case 4: d.Paint(0, ground - 3, 0, ground - 1, '@'); break;
                case 5:
                    foreach ((int left, int right, int y) in floors.OrderBy(_ => rng.Next()).Take(2)) d.Paint((left + right) / 2, y - 1, (left + right) / 2, y - 1, '|');
                    break;
                case 6:
                    // 兩層之間隔一道牆，這一層要繞上下走
                    (int start, int end, int top) = floors[rng.Next(floors.Count)];
                    int wall = rng.Next(start, end), under = top + 1;
                    while (under < ground && d[wall, under] == '.') under++;
                    // 上下都是磚又一路連到中央，會圍出一間進不去的空房，改成正中央一根柱子
                    if (Enumerable.Range(wall, half - wall).All(x => d[x, top] == '#' && d[x, under] == '#')) wall = half - 2;
                    for (int y = top + 1; y < ground && d[wall, y] == '.' && d[wall + 1, y] == '.'; y++) d.Paint(wall, y, wall + 1, y, '#');
                    break;
            }
        }

        // 出生點分散在不同樓層，氣運每層都有
        List<(int X, int Y)> Spots(int inset) => [.. floors.Append((1, half - 1, ground)).Where(f => f.Item2 - f.Item1 >= inset * 2)
            .Select(f => (rng.Next(f.Item1 + inset, f.Item2 - inset + 1), f.Item3)).Where(c => d[c.Item1, c.Item2] is not ('O' or '.' or '*') && d[c.Item1, c.Item2 - 1] is '.' or '^')];
        foreach ((int x, int y) in Spots(1).OrderBy(_ => rng.Next()).DistinctBy(c => (c.Y, c.X / 8)).Take(3)) d.Paint(x, y - 1, x, y - 1, 'P');
        for (int x = 3; Count(d, 'P') < MatchSim.MaxPlayers && x < half - 1; x++)
            if (d[x, ground - 1] == '.' && d[x, ground] != 'O') { d.Paint(x, ground - 1, x, ground - 1, 'P'); x += 5; }
        foreach ((int x, int y) in Spots(2).DistinctBy(c => (c.Y, c.X / 8)))
            if (d[x, y - 2] is '.' or '^') d.Paint(x, y - 2, x, y - 2, 'L');

        // 水和橫風填滿剩下的空隙，所以最後才放
        bool sunken = picked.Contains(7) && rng.Next(2) == 0;
        if (sunken) Fill(d, 1, 'w', ground);
        else if (picked.Contains(7)) Fill(d, ground - 3, 'w');
        if (picked.Contains(8)) Fill(d, floors[rng.Next(floors.Count)].Y - 3, rng.Next(2) == 0 ? '}' : '{');
        // 冰和水配看起來合理的外觀，其他機關哪裡都說得通
        if (sunken) d.Look = Maps.All.IndexOf(Maps.DragonPalace);
        else if (picked.Contains(7)) d.Look = Maps.All.IndexOf(rng.Next(2) == 0 ? Maps.Grotto : Maps.Ferry);
        else if (picked.Contains(2)) d.Look = Maps.All.IndexOf(Icy[d.Look % Icy.Length]);
        else if (picked.Contains(9) && rng.Next(2) == 0) d.Look = Maps.All.IndexOf(Maps.HotSpring);
        else if (picked.Contains(10) && rng.Next(2) == 0) d.Look = Maps.All.IndexOf(Maps.CloudSea);
        // 沒有水的場地不能長得像海底
        else if (Maps.All[d.Look] == Maps.DragonPalace) d.Look = Maps.All.IndexOf(Maps.Courtyard);
        return d;
    }

    /// <summary>地面結冰也說得通的外觀；只用寒江的話，現排的場地五張就有一張長一樣。用原本抽到的外觀來挑，不多抽亂數，同一個種子的地形才不會變。</summary>
    private static readonly ArenaMap[] Icy = [Maps.FrozenRiver, Maps.NewYearEve, Maps.Cliff];

    /// <summary>把連續幾列的空格換成水或風。</summary>
    private static void Fill(ArenaDraft d, int top, char tile, int rows = 3)
    {
        for (int y = Math.Max(1, top); y < Math.Min(top + rows, d.Height - 1); y++)
            for (int x = 1; x < d.Width / 2; x++) if (d[x, y] == '.') d.Paint(x, y, x, y, tile);
    }

    private static int Count(ArenaDraft d, char tile) => d.Rows.Sum(r => r.Count(c => c == tile));

    /// <summary>兩格寬的上升氣流或間歇泉，從地面往上，遇到平台就穿過去，遇到磚牆為止。</summary>
    private static void Draft(ArenaDraft d, int x, int bottom, int tall, char tile)
    {
        for (int y = bottom; y > Math.Max(2, bottom - tall); y--)
        {
            if (d[x, y] is not ('.' or '=') || d[x + 1, y] is not ('.' or '=')) return;
            for (int i = x; i <= x + 1; i++) if (d[i, y] == '.') d.Paint(i, y, i, y, tile);
        }
    }
}
