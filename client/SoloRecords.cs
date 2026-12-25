using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>單機的成績，只存在這台電腦：打過幾局、贏過幾局，以及各場地的最高氣運。</summary>
public static class SoloRecords
{
    private const string Path = "user://solo.cfg", Total = "total", Best = "best";

    /// <summary>記下打完的一局，回傳要寫在結算上的話。</summary>
    /// <param name="seconds">對局長度。時間愈長、電腦愈弱，氣運愈高，所以分開比。</param>
    public static string Add(ArenaMap map, int seconds, BotLevel level, int luck, bool won)
    {
        var file = new ConfigFile();
        // 讀不到就當作第一次打
        file.Load(Path);
        int matches = file.GetValue(Total, "matches", 0).AsInt32() + 1, wins = file.GetValue(Total, "wins", 0).AsInt32() + (won ? 1 : 0);
        string key = $"{map.Name}_{seconds}_{(int)level}";
        int best = file.GetValue(Best, key, 0).AsInt32();
        file.SetValue(Total, "matches", matches);
        file.SetValue(Total, "wins", wins);
        file.SetValue(Best, key, Math.Max(best, luck));
        file.Save(Path);
        string record = best == 0 ? "" : luck > best ? $"　{map.Name}氣運新高！原本是 {best}" : $"　你在{map.Name}最高拿過 {best}";
        return $"單機 {matches} 局　奪運 {wins} 次{record}";
    }
}
