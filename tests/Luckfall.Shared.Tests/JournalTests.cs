using Luckfall.Client;

namespace Luckfall.Shared.Tests;

public class JournalTests
{
    private static string[] Row(string mode, string outcome, string luck, string hits, string taken) =>
        ["2026-12-29 12:00", mode, "廟埕", "凡人", outcome, luck, hits, taken, "", ""];

    [Fact]
    public void Filter_splits_solo_and_online_without_mutating_source()
    {
        string[][] all =
        [
            Row("單機", "奪運", "180", "5", "2"),
            Row("連線", "隊伍贏", "140", "4", "3"),
            Row("連線", "平手", "100", "2", "2"),
            Row("單機", "第 3 名", "90", "1", "4"),
        ];

        Assert.Equal(4, JournalStats.Filter(all, JournalFilter.All).Length);
        Assert.Equal(2, JournalStats.Filter(all, JournalFilter.Solo).Length);
        Assert.Equal(2, JournalStats.Filter(all, JournalFilter.Online).Length);
        Assert.All(JournalStats.Filter(all, JournalFilter.Solo), r => Assert.Equal("單機", r[1]));
        Assert.All(JournalStats.Filter(all, JournalFilter.Online), r => Assert.Equal("連線", r[1]));
    }

    [Fact]
    public void Summarize_counts_wins_correctly_and_skips_corrupted_rows()
    {
        string[][] rows =
        [
            Row("單機", "奪運", "200", "6", "2"),
            Row("連線", "隊伍贏", "150", "4", "4"),
            Row("連線", "平手", "100", "2", "2"),
            Row("單機", "隊伍輸", "70", "0", "4"),
            // 數字欄位損壞與欄位不足的紀錄應安全略過
            Row("連線", "奪運", "bad", "3", "1"),
            Row("單機", "奪運", "120", "", "1"),
            ["2026-12-29 12:00", "單機"],
        ];

        JournalSummary summary = JournalStats.Summarize(rows);
        Assert.Equal(4, summary.Matches);
        Assert.Equal(2, summary.Wins);
        Assert.Equal(50, summary.WinRate);
        Assert.Equal(130, summary.AvgLuck);
        Assert.Equal(3.0, summary.AvgHits, 4);
        Assert.Equal(3.0, summary.AvgTaken, 4);

        Assert.True(JournalStats.IsWin("奪運"));
        Assert.True(JournalStats.IsWin("隊伍贏"));
        Assert.False(JournalStats.IsWin("平手"));
        Assert.False(JournalStats.IsWin("隊伍輸"));
        Assert.False(JournalStats.IsWin("第 2 名"));
    }

    [Fact]
    public void Format_handles_empty_and_populated_filters()
    {
        Assert.Equal("最近還沒有單機對局", JournalStats.Format(default, JournalFilter.Solo, 0));
        Assert.Equal("最近還沒有連線對局", JournalStats.Format(default, JournalFilter.Online, 0));
        Assert.Equal("還沒有紀錄，打完一局就會寫在這裡", JournalStats.Format(default, JournalFilter.All, 0));
        Assert.Equal("", JournalStats.Format(default, JournalFilter.All, 2));

        var s = new JournalSummary(8, 5, 168, 6.25, 4.125);
        Assert.Equal("近 8 局：5 勝（63%）　平均氣運 168　場均炸中 6.3／被炸 4.1", JournalStats.Format(s, JournalFilter.All, 8));
    }
}
