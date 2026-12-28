using System.IO.Compression;
using System.Text;
using Luckfall.Shared;

namespace Luckfall.Tests;

/// <summary>場地代碼是別人給的：亂改過的不能讓遊戲或伺服器出錯，通過檢查的就要真的能打。</summary>
public class ArenaFuzzTests
{
    private static string Pack(string plain)
    {
        using var packed = new MemoryStream();
        using (var zip = new DeflateStream(packed, CompressionLevel.Fastest)) zip.Write(Encoding.UTF8.GetBytes(plain));
        return "LF1-" + Convert.ToBase64String(packed.ToArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    /// <summary>一半是全亂的，一半拿內建場地塗改幾筆，才有一些過得了檢查。</summary>
    private static string Scribble(Random r)
    {
        char[][] half;
        if (r.Next(2) == 0)
        {
            (int width, int height, int density) = (r.Next(20, 31), r.Next(ArenaDraft.MinHeight, ArenaDraft.MaxHeight + 1), r.Next(1, 100));
            half = [.. Enumerable.Range(0, height).Select(_ => Enumerable.Range(0, width).Select(_ => r.Next(100) < density ? Any(r) : '.').ToArray())];
        }
        else
        {
            half = [.. Maps.All[r.Next(Maps.All.Count)].Rows.Select(row => row[..(row.Length / 2)].ToCharArray())];
            for (int strokes = r.Next(1, 8); strokes > 0; strokes--)
                Array.Fill(half[r.Next(half.Length)], Any(r), r.Next(half[0].Length - 4), r.Next(1, 5));
        }
        return Pack($"亂\n{r.Next(900)}\n" + string.Join('\n', half.Select(row => new string(row))));
    }

    private static char Any(Random r) => ArenaDraft.Tiles[r.Next(ArenaDraft.Tiles.Length)];

    [Fact]
    public void Scribbled_codes_never_break_and_whatever_passes_the_check_can_be_played()
    {
        int played = 0;
        Parallel.For(0, 800, seed =>
        {
            var r = new Random(seed);
            ArenaDraft draft = ArenaDraft.FromCode(Scribble(r)) ?? throw new($"第 {seed} 張讀不回來");
            Assert.Equal(draft.ToCode(), ArenaDraft.FromCode(draft.ToCode())?.ToCode());
            if (ArenaCheck.Run(draft, out ArenaMap map, out NavGraph nav).Count > 0) return;
            ArenaCheck.Unreached(map, nav);

            var sim = new MatchSim(map, [.. Enumerable.Range(0, MatchSim.MaxPlayers).Select(i => $"{i}")], (ulong)seed, new() { MatchTicks = 10 * MatchConfig.TickRate });
            BotBrain[] bots = [.. Enumerable.Range(0, MatchSim.MaxPlayers).Select(i => new BotBrain(i, nav, (ulong)i, BotLevel.Hard))];
            var inputs = new Buttons[MatchSim.MaxPlayers];
            while (sim.Phase != MatchPhase.Finished)
            {
                for (int i = 0; i < inputs.Length; i++) inputs[i] = bots[i].Think(sim);
                sim.Step(inputs);
                foreach (PlayerState p in sim.Players)
                    Assert.True(p.Motion.Pos.X > 0 && p.Motion.Pos.X < map.Width * ArenaMap.TileSize && p.Motion.Pos.Y > 0 && p.Motion.Pos.Y < map.Height * ArenaMap.TileSize, $"第 {seed} 張有人跑到場外");
            }
            Interlocked.Increment(ref played);
        });
        Assert.InRange(played, 20, 800);
    }

    [Fact]
    public void Damaged_codes_are_read_or_refused_without_an_error()
    {
        for (int seed = 0; seed < 2000; seed++)
        {
            var r = new Random(seed);
            char[] code = ArenaDraft.From(seed % Maps.All.Count, "壞").ToCode().ToCharArray();
            for (int i = r.Next(1, 5); i > 0; i--) code[r.Next(4, code.Length)] = "abcXYZ019-_"[r.Next(11)];
            string cut = new(code, 0, r.Next(3) == 0 ? r.Next(code.Length) : code.Length);
            if (ArenaDraft.FromCode(cut) is { } draft) ArenaCheck.Run(draft);
        }
    }
}
