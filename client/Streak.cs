namespace Luckfall.Client;

/// <summary>今日場地連續打了幾天。</summary>
public static class Streak
{
    /// <summary>到今天為止連續幾天；今天還沒打時算到昨天，讓人看得到再打一局就能接下去。</summary>
    public static int Of(IEnumerable<DateTime> played, DateTime today)
    {
        HashSet<DateTime> days = [.. played.Select(d => d.Date)];
        DateTime last = days.Contains(today.Date) ? today.Date : today.Date.AddDays(-1);
        int run = 0;
        while (days.Contains(last.AddDays(-run))) run++;
        return run;
    }
}
