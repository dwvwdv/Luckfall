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

    /// <summary>約要一兩秒，畫面上請放到背景跑。同一個種子做出來的一定相同。</summary>
    public static ArenaDraft Make(string name, ulong seed)
    {
        var rng = new Random((int)(seed ^ seed >> 32));
        ArenaDraft? best = null;
        double off = double.MaxValue;
        int trials = 0;
        for (int i = 0; i < Tries && trials < Trials; i++)
        {
            ArenaDraft draft = Sketch(name, rng);
            if (ArenaCheck.Run(draft).Count > 0) continue;
            trials++;
            ArenaTrial trial = ArenaTrial.Run(draft.Build());
            // 內建場地大多在 3.3 到 4.2；沒人去的平台愈少愈好
            double miss = Math.Abs(trial.Hits - 3.75) + trial.Empty.Count * .1;
            if (miss < off) (best, off) = (draft, miss);
            if (off < .45) break;
        }
        return best ?? ArenaDraft.Blank(name);
    }

    private static ArenaDraft Sketch(string name, Random rng)
    {
        (int width, int height) = rng.Next(3) switch { 0 => (44, 26), 1 => (52, 26), _ => (56, 26) };
        ArenaDraft d = ArenaDraft.Blank(name, rng.Next(Maps.All.Count)).Resize(width, height);
        int half = width / 2, ground = height - 2;
        d.Paint(1, 1, half - 1, ground - 1, '.');

        // 每一層由左往右排兩三座平台，留出上下走的空隙；上下層的空隙錯開才爬得上去
        var floors = new List<(int Left, int Right, int Y)>();
        for (int y = ground - Step; y > Step + 1; y -= Step)
        {
            int x = rng.Next(2) == 0 ? 1 : rng.Next(3, 7);
            while (x < half - 3)
            {
                int right = Math.Min(half - 1, x + rng.Next(5, 11));
                // 剩一小截就接到中央，不留太窄的縫
                if (half - 1 - right < 4 && rng.Next(2) == 0) right = half - 1;
                char tile = rng.Next(5) switch { 0 => '#', 1 when rng.Next(2) == 0 => rng.Next(2) == 0 ? '>' : '<', _ => '=' };
                d.Paint(x, y, right, y, tile);
                floors.Add((x, right, y));
                x = right + rng.Next(4, 8);
            }
        }
        if (floors.Count == 0) return d;

        // 機關最多挑兩種，太多會看不懂
        foreach (int gimmick in Enumerable.Range(0, 6).OrderBy(_ => rng.Next()).Take(rng.Next(1, 3)))
        {
            int x = rng.Next(3, half - 4);
            switch (gimmick)
            {
                case 0: Draft(d, x, ground - 1, rng.Next(9, 17)); break;
                case 1: d.Paint(x, ground, x, ground, 'O'); break;
                case 2: d.Paint(1, ground, half - 1, ground, '~'); break;
                case 3: d.Paint(3, ground, half - 1, ground, rng.Next(2) == 0 ? '>' : '<'); break;
                case 4: d.Paint(0, ground - 3, 0, ground - 1, '@'); break;
                case 5:
                    foreach ((int left, int right, int y) in floors.OrderBy(_ => rng.Next()).Take(2)) d.Paint((left + right) / 2, y - 1, (left + right) / 2, y - 1, '|');
                    break;
            }
        }

        // 出生點分散在不同樓層，氣運每層都有
        List<(int X, int Y)> Spots(int inset) => [.. floors.Append((1, half - 1, ground)).Where(f => f.Item2 - f.Item1 >= inset * 2)
            .Select(f => (rng.Next(f.Item1 + inset, f.Item2 - inset + 1), f.Item3)).Where(c => d[c.Item1, c.Item2] is not ('O' or '.') && d[c.Item1, c.Item2 - 1] is '.' or '^')];
        foreach ((int x, int y) in Spots(1).OrderBy(_ => rng.Next()).DistinctBy(c => (c.Y, c.X / 8)).Take(3)) d.Paint(x, y - 1, x, y - 1, 'P');
        for (int x = 3; Count(d, 'P') < MatchSim.MaxPlayers && x < half - 1; x++)
            if (d[x, ground - 1] == '.' && d[x, ground] != 'O') { d.Paint(x, ground - 1, x, ground - 1, 'P'); x += 5; }
        foreach ((int x, int y) in Spots(2).DistinctBy(c => (c.Y, c.X / 8)))
            if (d[x, y - 2] is '.' or '^') d.Paint(x, y - 2, x, y - 2, 'L');
        return d;
    }

    private static int Count(ArenaDraft d, char tile) => d.Rows.Sum(r => r.Count(c => c == tile));

    /// <summary>兩格寬的上升氣流，從地面往上，遇到平台就穿過去，遇到磚牆為止。</summary>
    private static void Draft(ArenaDraft d, int x, int bottom, int tall)
    {
        for (int y = bottom; y > Math.Max(2, bottom - tall); y--)
        {
            if (d[x, y] is not ('.' or '=') || d[x + 1, y] is not ('.' or '=')) return;
            for (int i = x; i <= x + 1; i++) if (d[i, y] == '.') d.Paint(i, y, i, y, '^');
        }
    }
}
