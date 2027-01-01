using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using Luckfall.Shared;
using Xunit.Abstractions;

namespace Luckfall.Tests;

/// <summary>場地檢查與玩家自己做的場地。</summary>
public class ArenaCheckTests(ITestOutputHelper output)
{
    [Fact]
    public void Every_built_in_arena_passes()
    {
        foreach (ArenaMap map in Maps.All)
        {
            var clock = Stopwatch.StartNew();
            Assert.Empty(ArenaCheck.Run(map).Select(p => $"{map.Name}：{p.Text} {string.Join(" ", p.Cells)}"));
            output.WriteLine($"{map.Name} {clock.ElapsedMilliseconds} ms");
        }
    }

    [Fact]
    public void Blank_draft_is_playable_and_every_built_in_arena_survives_the_code()
    {
        Assert.Empty(ArenaCheck.Run(ArenaDraft.Blank("空").Build()));
        for (int i = 0; i < Maps.All.Count; i++)
        {
            ArenaDraft draft = ArenaDraft.From(i, "我的場地");
            ArenaDraft back = ArenaDraft.FromCode(draft.ToCode())!;
            output.WriteLine($"{Maps.All[i].Name} 代碼 {draft.ToCode().Length} 字");
            Assert.Equal(Maps.All[i].Rows, back.Rows);
            Assert.Equal(("我的場地", i), (back.Name, back.Look));
            Assert.Same(Maps.All[i], back.Build().Look);
        }
    }

    [Fact]
    public void Codes_keep_the_chosen_weather()
    {
        ArenaDraft draft = ArenaDraft.From(8, "雪夜");
        string plain = draft.ToCode();
        Assert.Null(ArenaDraft.FromCode(plain)!.Sky);
        foreach (Weather sky in Enum.GetValues<Weather>())
        {
            draft.Sky = sky;
            ArenaDraft back = ArenaDraft.FromCode(draft.ToCode())!;
            Assert.Equal((8, sky), (back.Look, back.Sky));
            // 改大小、做成場地、再留下來，都不會弄丟
            Assert.Equal(sky, back.Resize(44, 24).Sky);
            Assert.Equal(sky, ArenaDraft.From(back.Build()).Sky);
        }
        // 拿掉之後和原本的代碼一模一樣，舊版也讀得懂
        draft.Sky = null;
        Assert.Equal(plain, draft.ToCode());
        // 比較新的版本才有的天候當作沒指定，場地照樣讀得進來
        draft.Sky = (Weather)200;
        Assert.Equal((8, null), (ArenaDraft.FromCode(draft.ToCode())!.Look, ArenaDraft.FromCode(draft.ToCode())!.Sky));
    }

    [Theory]
    [InlineData("")]
    [InlineData("LF1-")]
    [InlineData("LF1-AAAA")]
    [InlineData("LF1-!!!!")]
    [InlineData("你好")]
    public void Broken_codes_are_refused(string code) => Assert.Null(ArenaDraft.FromCode(code));

    /// <summary>別人給的代碼可能被改過：怎麼改都不能當掉，讀得進來的一定合規格。</summary>
    [Fact]
    public void Tampered_codes_never_crash()
    {
        var rng = new Random(7);
        int accepted = 0;
        const string letters = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";
        for (int i = 0; i < 20000; i++)
        {
            char[] code = ArenaDraft.From(i % Maps.All.Count, "甲").ToCode().ToCharArray();
            for (int k = rng.Next(1, 4); k > 0; k--) code[rng.Next(4, code.Length)] = letters[rng.Next(letters.Length)];
            if (ArenaDraft.FromCode(new(code)) is not { } draft) continue;
            accepted++;
            ArenaMap map = draft.Build();
            Assert.InRange(map.Width, ArenaDraft.MinWidth, ArenaDraft.MaxWidth);
            Assert.InRange(map.Height, ArenaDraft.MinHeight, ArenaDraft.MaxHeight);
            if (accepted % 40 == 0) ArenaCheck.Run(map);
        }
        output.WriteLine($"{accepted} 個仍讀得進來");
    }

    /// <summary>伺服器會直接拿陌生人送來的字串去讀，再檢查讀得進來的場地：不能丟例外、不能超過規格，也不能算太久。</summary>
    [Fact]
    public void Hostile_codes_never_throw_and_stay_cheap()
    {
        var rng = new Random(11);
        for (int i = 0; i < 20000; i++)
        {
            string noise = new([.. Enumerable.Range(0, rng.Next(300)).Select(_ => (char)rng.Next(i % 2 == 0 ? 128 : 65536))]);
            Assert.Null(ArenaDraft.FromCode(noise));
            ArenaDraft.FromCode("LF1-" + noise);
        }
        // 壓縮炸彈：很短的代碼解開後很大
        Assert.Null(ArenaDraft.FromCode(Pack("甲\n0\n" + new string('.', 5_000_000))));
        Assert.Null(ArenaDraft.FromCode(Pack("甲\n0\n" + string.Concat(Enumerable.Repeat(new string('.', 1000) + "\n", 40)))));
        Assert.Null(ArenaDraft.FromCode(Pack("甲\n-1\n" + string.Join('\n', Enumerable.Repeat(new string('.', 30), 38)))));

        // 格式正確、內容全是亂數的最大場地
        double worst = 0;
        int read = 0;
        for (int i = 0; i < 600; i++)
        {
            string tiles = i % 3 == 0 ? ArenaDraft.Tiles : i % 3 == 1 ? "......=P" : "....OO^}wL|";
            string rows = string.Join('\n', Enumerable.Range(0, 38).Select(_ => new string([.. Enumerable.Range(0, 30).Select(_ => tiles[rng.Next(tiles.Length)])])));
            if (ArenaDraft.FromCode(Pack($"名字\n{rng.Next(40)}\n{rows}")) is not { } draft) continue;
            read++;
            ArenaMap map = draft.Build();
            Assert.True(map.PixelWidth < 1024 && map.PixelHeight < 1024 && map.Screens.Count <= ArenaMap.MaxScreens);
            var clock = Stopwatch.StartNew();
            ArenaCheck.Run(draft);
            if (i > 20) worst = Math.Max(worst, clock.Elapsed.TotalMilliseconds);
        }
        output.WriteLine($"{read} 張亂數場地，檢查最久 {worst:F0} 毫秒");
        Assert.True(read > 500 && worst < 2000);
    }

    [Fact]
    public void Trial_rates_built_in_arenas_as_lively_and_finds_empty_platforms()
    {
        foreach (ArenaMap map in Maps.All)
        {
            var clock = Stopwatch.StartNew();
            ArenaTrial trial = ArenaTrial.Run(map);
            output.WriteLine($"{map.Name} 每人每分鐘 {trial.Hits:F2}，沒人去的平台 {string.Join(" ", trial.Empty)}，{clock.ElapsedMilliseconds} ms");
            Assert.InRange(trial.Hits, 2.5, 5.5);
            Assert.Empty(trial.Empty);
        }
        // 戲台還沒開活板、氣運也不在台下平台時，那一座確實少有人去
        string[] sealedStage = [.. Maps.Stage.Rows];
        sealedStage[14] = sealedStage[14].Replace("####====####", new string('#', 12));
        sealedStage[16] = sealedStage[16][..17] + "......" + sealedStage[16][23..];
        sealedStage[20] = sealedStage[20][..17] + "L....L" + sealedStage[20][23..];
        Assert.Equal([.. Enumerable.Range(16, 8).Select(x => (x, 18))], ArenaTrial.Run(new ArenaMap("舊戲台", sealedStage)).Empty);
        ArenaTrial blank = ArenaTrial.Run(ArenaDraft.Blank("空").Build());
        output.WriteLine($"空場地 {blank.Hits:F2}");
    }

    [Fact]
    public void Water_flows_around_platforms_and_back_into_erased_cells()
    {
        ArenaDraft d = ArenaDraft.From(Maps.Courtyard);
        string dry = string.Concat(d.Rows);
        Assert.True(d.Paint(1, 1, d.Width - 2, d.Height - 2, 'w'));
        // 平台、氣運點都還在，只有空格與氣流換成水
        Assert.Equal(dry.Replace('.', 'w').Replace('^', 'w'), string.Concat(d.Rows));
        Assert.True(d.Build().Sunken);

        (int x, int y) = Enumerable.Range(1, d.Height - 2).SelectMany(y => Enumerable.Range(2, d.Width / 2 - 4).Select(x => (x, y))).First(c => d[c.x, c.y] == '=');
        Assert.True(d.Paint(x, y, x, y, '.'));
        Assert.Equal('w', d[x, y]);
        Assert.True(d.Resize(ArenaDraft.MaxWidth, ArenaDraft.MaxHeight).Build().Sunken);
        // 只圈到水就是要抽乾
        Assert.True(d.Paint(x, y, x, y, '.'));
        Assert.Equal('.', d[x, y]);
        // 只點一格時照樣蓋掉
        Assert.True(d.Paint(x + 1, y, x + 1, y, 'w'));
        Assert.Equal('w', d[x + 1, y]);
        Assert.True(d.Paint(x, y, x, y, 'w'));
        // 裡面的磚牆擦掉也補回水，不會留下乾的洞讓整張不算水底
        Assert.True(d.Paint(x, y, x, y, '#'));
        Assert.True(d.Paint(x, y, x, y, '.'));
        Assert.Equal('w', d[x, y]);
        Assert.True(d.Build().Sunken);
    }

    /// <summary>龍宮的外觀是海底，只給整張在水裡的場地用。</summary>
    [Fact]
    public void Only_sunken_arenas_look_like_the_sea_bed()
    {
        Assert.Equal([Maps.DragonPalace], Maps.All.Where(m => m.Sunken));
        ArenaMap[] made = [.. Enumerable.Range(1, 40).AsParallel().Select(seed => ArenaMaker.Make("隨機", (ulong)seed * 0x9E3779B97F4A7C15).Build())];
        Assert.Contains(made, m => m.Sunken);
        Assert.All(made, m => Assert.Equal(m.Sunken, m.Look == Maps.DragonPalace));
    }

    [Fact]
    public void Made_arenas_are_playable_lively_and_repeatable()
    {
        var rates = new List<double>();
        for (ulong seed = 1; seed <= 8; seed++)
        {
            var clock = Stopwatch.StartNew();
            ArenaDraft draft = ArenaMaker.Make("隨機", seed);
            long took = clock.ElapsedMilliseconds;
            Assert.Empty(ArenaCheck.Run(draft));
            ArenaTrial trial = ArenaTrial.Run(draft.Build());
            rates.Add(trial.Hits);
            output.WriteLine($"{seed}：{draft.Width}×{draft.Height} 每人每分鐘 {trial.Hits:F2}，空平台 {trial.Empty.Count} 格，{took} ms");
        }
        Assert.Equal(ArenaMaker.Make("隨機", 3).ToCode(), ArenaMaker.Make("隨機", 3).ToCode());
        Assert.All(rates, r => Assert.InRange(r, 2.4, 5.5));
        Assert.All(new ulong[] { 0, 96, 97, ulong.MaxValue }, s => Assert.Equal(2, ArenaMaker.NameFor(s).Length));
    }

    private static string Pack(string text)
    {
        using var packed = new MemoryStream();
        using (var zip = new DeflateStream(packed, CompressionLevel.SmallestSize)) zip.Write(Encoding.UTF8.GetBytes(text));
        return "LF1-" + Convert.ToBase64String(packed.ToArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    [Fact]
    public void A_played_arena_can_be_kept_as_the_same_draft()
    {
        ArenaDraft made = ArenaMaker.Make("鶴渡", 3);
        Assert.Equal(made.ToCode(), ArenaDraft.From(made.Build()).ToCode());
    }

    [Fact]
    public void Painting_mirrors_keeps_the_outer_wall_and_whole_pieces()
    {
        ArenaDraft d = ArenaDraft.Blank("空");
        int w = d.Width, h = d.Height;
        Assert.True(d.Paint(5, 10, 9, 10, '>'));
        Assert.Equal(('>', '<'), (d[5, 10], d[w - 6, 10]));
        // 畫在右邊，方向以右邊為準
        d.Paint(w - 6, 12, w - 6, 12, '>');
        Assert.Equal(('<', '>'), (d[5, 12], d[w - 6, 12]));
        d.Paint(0, 0, w - 1, h - 1, '.');
        Assert.All(Enumerable.Range(0, w), x => Assert.Equal(('#', '#'), (d[x, 0], d[x, h - 1])));
        Assert.All(Enumerable.Range(0, h), y => Assert.Equal(('#', '#'), (d[0, y], d[w - 1, y])));
        d.Paint(0, 5, 3, 7, '@');
        Assert.Equal(("@..", '@'), (d.Rows[6][..3], d[w - 1, 6]));
        d.Paint(8, 8, 8, 8, 'O');
        Assert.Equal("OO", d.Rows[8][8..10]);
        d.Paint(12, 12, 12, 12, '|');
        Assert.Equal(('|', '|', '|', '.'), (d[12, 10], d[12, 11], d[12, 12], d[12, 9]));
        d.Paint(12, 11, 12, 11, '=');
        Assert.Equal(('.', '=', '.'), (d[12, 10], d[12, 11], d[12, 12]));
        Assert.False(d.Paint(12, 11, 12, 11, '='));
        Assert.False(d.Paint(-1, 0, 3, 3, '#'));
    }

    [Theory]
    [InlineData('O', 10, 10, 10, 10, null)]
    [InlineData('^', 10, 18, 10, 23, "上升氣流")]
    [InlineData('^', 12, 17, 13, 23, null)]
    [InlineData('!', 12, 17, 13, 23, null)]
    [InlineData('!', 12, 18, 13, 23, "間歇泉")]
    [InlineData('!', 12, 10, 13, 20, "間歇泉")]
    [InlineData('|', 14, 23, 14, 23, null)]
    [InlineData('|', 14, 20, 14, 20, "屏風")]
    [InlineData('P', 14, 10, 14, 10, "出生點要在")]
    [InlineData('L', 14, 2, 14, 2, null)]
    [InlineData('@', 0, 22, 0, 23, null)]
    [InlineData('@', 0, 23, 0, 23, "密道")]
    [InlineData('@', 0, 10, 0, 11, "密道")]
    [InlineData('#', 14, 22, 16, 22, "一格高")]
    public void Bad_gimmicks_are_pointed_out(char tile, int x0, int y0, int x1, int y1, string? expected)
    {
        ArenaDraft d = ArenaDraft.Blank("空");
        d.Paint(x0, y0, x1, y1, tile);
        List<ArenaCheck.Problem> found = ArenaCheck.Run(d.Build());
        if (expected == null) Assert.Empty(found);
        else Assert.Contains(found, p => p.Text.Contains(expected) && p.Cells.Contains((x1, y1 == 22 && tile == '#' ? 23 : y1)));
    }

    /// <summary>亂畫的場地只要通過檢查，電腦就打得起來，也不會有人卡在牆裡。</summary>
    [Fact]
    public void Scribbled_arenas_that_pass_are_playable()
    {
        int played = 0, hits = 0, scribbled = 0;
        Parallel.For(0, 400, seed =>
        {
            var rng = new Random(seed);
            ArenaDraft d = seed % 3 == 0 ? ArenaDraft.Blank("亂") : ArenaDraft.From(rng.Next(Maps.All.Count), "亂");
            for (int i = rng.Next(3, 12); i > 0; i--)
            {
                int x = rng.Next(d.Width), y = rng.Next(d.Height);
                char tile = ArenaDraft.Tiles[rng.Next(ArenaDraft.Tiles.Length)];
                d.Paint(x, y, Math.Min(d.Width - 1, x + rng.Next(8)), Math.Min(d.Height - 1, y + (tile is '^' or 'w' or '}' or '.' ? rng.Next(9) : 0)), tile);
            }
            Interlocked.Increment(ref scribbled);
            if (ArenaCheck.Run(d).Count > 0) return;
            Interlocked.Increment(ref played);
            ArenaMap map = d.Build();
            var nav = new NavGraph(map);
            var sim = new MatchSim(map, [.. Enumerable.Range(0, 8).Select(i => $"{i}")], (ulong)seed + 1, new() { MatchTicks = 60 * MatchConfig.TickRate });
            BotBrain[] bots = [.. Enumerable.Range(0, 8).Select(i => new BotBrain(i, nav, (ulong)(seed * 9 + i)))];
            var inputs = new Buttons[8];
            while (sim.Phase != MatchPhase.Finished)
            {
                for (int i = 0; i < 8; i++) inputs[i] = bots[i].Think(sim);
                sim.Step(inputs);
                Interlocked.Add(ref hits, sim.Events.Count(e => e.Kind == EventKind.PlayerHit));
                foreach (PlayerState p in sim.Players) Assert.False(map.SolidAt(p.Motion.Pos.X, p.Motion.Pos.Y - 1), $"第 {seed} 張：玩家在牆裡 {p.Motion.Pos}");
            }
        });
        output.WriteLine($"{scribbled} 張裡 {played} 張通過，每場命中 {hits / (double)played:F1}");
        Assert.True(played > 20 && hits > played * 8);
    }

    [Fact]
    public void Resizing_keeps_the_floor_and_walls_in_place()
    {
        ArenaDraft d = ArenaDraft.Blank("空");
        d.Paint(1, 20, 5, 20, '=');
        ArenaDraft big = d.Resize(60, 34), small = d.Resize(40, 24);
        Assert.Equal((60, 34, 40, 24), (big.Width, big.Height, small.Width, small.Height));
        Assert.Equal(("#=====.", "#=====."), (big.Rows[28][..7], small.Rows[18][..7]));
        Assert.All(new[] { big, small }, r => Assert.DoesNotContain('.', r.Rows[^2]));
        Assert.Empty(ArenaCheck.Run(big));
        Assert.Equal(d.Rows, big.Resize(d.Width, d.Height).Rows);

        // 內建場地怎麼縮放都讀得進代碼；屏風不會剩半面
        foreach (int i in Enumerable.Range(0, Maps.All.Count))
            foreach ((int w, int h) in new[] { (40, 24), (52, 26), (60, 34), (0, 0), (999, 999) })
            {
                ArenaDraft r = ArenaDraft.From(i, "甲").Resize(w, h);
                Assert.Equal(r.Rows, ArenaDraft.FromCode(r.ToCode())!.Rows);
                Assert.DoesNotContain(ArenaCheck.Run(r), p => p.Text.Contains("三格高"));
            }
    }

    [Fact]
    public void Traps_and_unreachable_luck_are_pointed_out()
    {
        // 高台上的氣運沒有路上去
        ArenaDraft high = ArenaDraft.Blank("空");
        high.Paint(10, 8, 14, 8, '=');
        high.Paint(12, 6, 12, 6, 'L');
        Assert.Contains(ArenaCheck.Run(high.Build()), p => p.Text.Contains("氣運點走不到") && p.Cells.Contains((12, 6)));

        // 跳得進去、爬不出來的深井
        ArenaDraft pit = ArenaDraft.Blank("空");
        pit.Paint(0, 14, 25, 24, '#');
        pit.Paint(12, 14, 13, 23, '.');
        foreach (int x in (int[])[4, 8, 18, 22]) pit.Paint(x, 13, x, 13, 'P');
        foreach (int x in (int[])[6, 20]) pit.Paint(x, 11, x, 11, 'L');
        Assert.Contains(ArenaCheck.Run(pit.Build()), p => p.Text.Contains("出不來") && p.Cells.Contains((12, 23)));

        ArenaDraft few = ArenaDraft.Blank("空");
        few.Paint(4, 23, 4, 23, '.');
        Assert.Contains(ArenaCheck.Run(few.Build()), p => p.Text == "出生點要 8 個，現在 6 個");
        for (int x = 3; x < 13; x += 2) few.Paint(x, 23, x, 23, '|');
        Assert.Contains(ArenaCheck.Run(few), p => p.Text.Contains("最多 8 面"));
    }

    [Fact]
    public void Platforms_nobody_can_climb_are_pointed_out()
    {
        foreach (ArenaMap map in Maps.All)
        {
            var clock = Stopwatch.StartNew();
            Assert.Empty(ArenaCheck.Unreached(map).Select(c => $"{map.Name} {c}"));
            output.WriteLine($"{map.Name} {clock.ElapsedMilliseconds} ms");
        }

        // 編輯器畫的虛線就是跳得到的最高一列，再高一格就上不去
        ArenaDraft draft = ArenaDraft.Blank("空");
        int floor = Enumerable.Range(0, draft.Height).First(y => draft[4, y] == '#' && y > 0), top = floor - PlayerMotion.JumpRows;
        for (int y = 1; y < floor; y++) draft.Paint(1, y, draft.Width - 2, y, '.');
        draft.Paint(4, floor - 1, 4, floor - 1, 'P');
        draft.Paint(8, top, 12, top, '=');
        Assert.Empty(ArenaCheck.Unreached(draft.Build()));
        draft.Paint(8, top, 12, top, '.');
        draft.Paint(8, top - 1, 12, top - 1, '=');
        Assert.Contains((10, top - 1), ArenaCheck.Unreached(draft.Build()));
    }

    [Fact]
    public void Pieces_can_be_moved_as_one_block()
    {
        ArenaDraft draft = ArenaDraft.Blank("空");
        string empty = string.Join("\n", draft.Rows);
        draft.Paint(5, 10, 8, 10, '=');
        draft.Paint(6, 11, 6, 11, '>');
        Assert.True(draft.Move(4, 9, 9, 12, 3, 2));
        Assert.Equal('.', draft[5, 10]);
        Assert.Equal(('=', '=', '>'), (draft[8, 12], draft[11, 12], draft[9, 13]));
        // 另一邊跟著搬，方向相反
        Assert.Equal(('=', '<'), (draft[draft.Width - 1 - 8, 12], draft[draft.Width - 1 - 9, 13]));
        // 拖出場外就停在牆邊，搬回來和原本一樣
        Assert.Equal((-6, -10), draft.Reach(7, 11, 12, 14, -99, -99));
        Assert.True(draft.Move(7, 11, 12, 14, -3, -2));
        draft.Paint(5, 10, 8, 11, '.');
        Assert.Equal(empty, string.Join("\n", draft.Rows));

        // 跨過正中央的只能上下搬
        int middle = draft.Width / 2;
        draft.Paint(middle - 3, 10, middle - 1, 10, '=');
        Assert.Equal((0, 2), draft.Reach(middle - 4, 10, middle + 3, 10, 5, 2));
        // 只在一邊的拖到中線就停，不會蓋到另一邊的鏡像
        draft.Paint(middle - 8, 14, middle - 6, 14, '=');
        Assert.Equal((5, 0), draft.Reach(middle - 8, 14, middle - 6, 14, 9, 0));
        Assert.Equal((-5, 0), draft.Reach(middle + 5, 14, middle + 7, 14, -9, 0));
        // 框裡什麼都沒有就不算修改
        Assert.False(draft.Move(3, 4, 5, 6, 2, 0));

        // 搬走之後補回水
        ArenaDraft deep = ArenaDraft.From(Maps.All.IndexOf(Maps.DragonPalace), "水底");
        int row = Enumerable.Range(1, deep.Height).First(y => Enumerable.Range(1, 15).Any(x => deep[x, y] == '='));
        Assert.True(deep.Move(1, row, 15, row, 0, 1));
        Assert.DoesNotContain(deep.Rows, line => line.Contains('.'));
    }

    [Fact]
    public void Pieces_can_be_copied_without_erasing_the_original()
    {
        ArenaDraft draft = ArenaDraft.Blank("複製");
        draft.Paint(5, 10, 8, 10, '=');
        draft.Paint(6, 11, 6, 11, '>');
        Assert.True(draft.Copy(4, 9, 9, 12, 4, 2));
        // 原位保留，新位也多出一份，且另一邊自動鏡射
        Assert.Equal(('=', '>'), (draft[5, 10], draft[6, 11]));
        Assert.Equal(('=', '=', '>'), (draft[9, 12], draft[12, 12], draft[10, 13]));
        Assert.Equal(('=', '<'), (draft[draft.Width - 1 - 9, 12], draft[draft.Width - 1 - 10, 13]));
        // 空選區不構成修改
        Assert.False(draft.Copy(3, 4, 4, 5, 2, 0));
    }

    [Fact]
    public void Partial_screen_selection_moves_and_clamps_as_a_whole_screen()
    {
        ArenaDraft draft = ArenaDraft.Blank("屏風");
        // 放在頂部附近（y = 1, 2, 3）
        draft.Paint(8, 3, 8, 3, '|');
        Assert.Equal(('|', '|', '|'), (draft[8, 1], draft[8, 2], draft[8, 3]));
        // 只框住最底下一格 (8, 3)，往上拉時不能把頂端 (8, 1) 推進上牆
        Assert.Equal((0, 0), draft.Reach(8, 3, 8, 3, 0, -3));
        // 只框住最底下一格往右搬兩格、往下搬兩格，整面三格屏風完整移過去
        Assert.True(draft.Move(8, 3, 8, 3, 2, 2));
        Assert.Equal(('.', '.', '.'), (draft[8, 1], draft[8, 2], draft[8, 3]));
        Assert.Equal(('|', '|', '|'), (draft[10, 3], draft[10, 4], draft[10, 5]));
    }

    [Fact]
    public void Widening_a_draft_extends_ice_and_belt_floors_without_gaps()
    {
        foreach (char floor in (char[])['~', '>', '<'])
        {
            ArenaDraft draft = ArenaDraft.Blank("地面").Resize(40, 26);
            draft.Paint(1, draft.Height - 2, draft.Width / 2 - 1, draft.Height - 2, floor);
            ArenaDraft wider = draft.Resize(56, 26);
            // 中間延伸出的地面不能留破洞
            for (int x = 1; x < wider.Width / 2; x++)
                Assert.Equal(floor, wider[x, wider.Height - 2]);
            Assert.Equal(ArenaMap.Flip(floor), wider[wider.Width / 2, wider.Height - 2]);
        }
    }

    [Fact]
    public void More_than_eight_short_screens_are_still_caught()
    {
        ArenaDraft draft = ArenaDraft.Blank("短屏風");
        // 在 y = 1 畫五處 1 格高屏風，左右對稱共 10 面（總格數 10 <= 24），舊版會漏判
        foreach (int x in (int[])[4, 8, 12, 16, 20]) draft.Paint(x, 1, x, 1, '|');
        Assert.Equal(10, draft.ScreenCount());
        List<ArenaCheck.Problem> problems = ArenaCheck.Run(draft);
        Assert.Contains(problems, p => p.Text.Contains("屏風左右合計最多"));
    }

    [Fact]
    public void Shared_nav_overload_matches_standalone_check_and_unreached()
    {
        ArenaDraft draft = ArenaDraft.Blank("共用");
        int floor = draft.Height - 2;
        draft.Paint(8, floor - PlayerMotion.JumpRows - 2, 12, floor - PlayerMotion.JumpRows - 2, '=');
        List<ArenaCheck.Problem> expectedProblems = ArenaCheck.Run(draft);
        List<ArenaCheck.Problem> sharedProblems = ArenaCheck.Run(draft, out ArenaMap map, out NavGraph nav);
        Assert.Equal(expectedProblems.Select(p => p.Text), sharedProblems.Select(p => p.Text));
        Assert.Equal(ArenaCheck.Unreached(map), ArenaCheck.Unreached(map, nav));
    }

    [Fact]
    public void Built_in_maps_pass_draft_check_and_arena_maker_is_unchanged()
    {
        for (int i = 0; i < Maps.All.Count; i++)
            Assert.Empty(ArenaCheck.Run(ArenaDraft.From(i, Maps.All[i].Name)));

        // 與改動前的 master 同種子輸出完全一致，確保「今日場地」不會在當天換樣
        (ulong Seed, string Expected)[] baseline =
        [
            (1, "LF1-e7ZjDZehCZcyTsClXI4L0F_KB0nEB6-uALiULQyUw9nE2OWDYQ-IhVcXBCCsAdlDVBj6oIr5EBEa6FbArCYqeDGDESYVgEsX3AKS04YPNqkALJGFFIZY0yFOAAA"),
            (7, "LF1-e7ZjDZcFlzIewKWshxsMtKQPFskAPDptgQDEsoUyQB6kjoMUFfFJItuLoIjRqYjsTR88dgag-1MR4j1lNO8SayeKfT54XBuA6U-YvTCLSbETUzIAt2QdboA3UQMA"),
            (42, "LF1-e7ZjDZehKZcyTsClrIcLUCzlQ6IukHpbMNBTVITrR9cFloLpggCYZUApGB-oS1kZly6gFNhsiGW2inDXQnUFYNUFVQ1VC5LCHoYBqHbpofjMFk0qQA-fXbYwKR9cYYhhF1QlqgEEdKHapUe0XYhYRpMKwB9fWNMhTgAA"),
        ];
        foreach (var (seed, expected) in baseline)
        {
            ArenaDraft single = ArenaMaker.Make("測", seed, 1);
            ArenaDraft parallel = ArenaMaker.Make("測", seed);
            Assert.Equal(expected, single.ToCode());
            Assert.Equal(expected, parallel.ToCode());
            Assert.Empty(ArenaCheck.Run(parallel));
        }
    }
}
