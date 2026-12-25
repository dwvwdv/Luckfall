using System.Diagnostics;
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
}
