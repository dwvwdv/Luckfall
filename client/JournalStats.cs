using System.Globalization;

namespace Luckfall.Client;

/// <summary>最近對局的篩選條件；只影響顯示，不影響存檔與錄影保留。</summary>
public enum JournalFilter { All, Solo, Online }

/// <summary>篩選後各場的近況摘要。</summary>
public readonly record struct JournalSummary(int Matches, int Wins, int AvgLuck, double AvgHits, double AvgTaken)
{
    public int WinRate => Matches == 0 ? 0 : (int)Math.Round(Wins * 100.0 / Matches, MidpointRounding.AwayFromZero);
}

/// <summary>最近對局的篩選與統計邏輯；不依賴 Godot，供單元測試直接驗證。</summary>
public static class JournalStats
{
    /// <summary>沿用表格標紅的勝負判斷，平手不算勝。</summary>
    public static bool IsWin(string outcome) => outcome is "奪運" or "隊伍贏";

    public static string[][] Filter(IEnumerable<string[]> rows, JournalFilter filter) => filter switch
    {
        JournalFilter.Solo => [.. rows.Where(r => r.Length > 1 && r[1] == "單機")],
        JournalFilter.Online => [.. rows.Where(r => r.Length > 1 && r[1] == "連線")],
        _ => [.. rows],
    };

    /// <summary>統計有效場次的勝率與平均氣運／炸中／被炸；數字欄位壞掉的那筆直接跳過，不讓整頁打不開。</summary>
    public static JournalSummary Summarize(IEnumerable<string[]> rows)
    {
        int count = 0, wins = 0;
        long luck = 0, hits = 0, taken = 0;
        foreach (string[] r in rows)
        {
            if (r.Length < 8) continue;
            if (!int.TryParse(r[5], out int l) || !int.TryParse(r[6], out int h) || !int.TryParse(r[7], out int t)) continue;
            count++;
            if (IsWin(r[4])) wins++;
            luck += l;
            hits += h;
            taken += t;
        }
        return count == 0 ? default : new(count, wins, (int)Math.Round((double)luck / count, MidpointRounding.AwayFromZero), (double)hits / count, (double)taken / count);
    }

    public static string Format(JournalSummary s, JournalFilter filter, int filteredRows)
    {
        if (filteredRows == 0)
            return filter switch
            {
                JournalFilter.Solo => "最近還沒有單機對局",
                JournalFilter.Online => "最近還沒有連線對局",
                _ => "還沒有紀錄，打完一局就會寫在這裡",
            };
        if (s.Matches == 0) return "";
        double hits = Math.Round(s.AvgHits, 1, MidpointRounding.AwayFromZero), taken = Math.Round(s.AvgTaken, 1, MidpointRounding.AwayFromZero);
        return string.Create(CultureInfo.InvariantCulture, $"近 {s.Matches} 局：{s.Wins} 勝（{s.WinRate}%）　平均氣運 {s.AvgLuck}　場均炸中 {hits:F1}／被炸 {taken:F1}");
    }
}
