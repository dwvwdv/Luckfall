using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>單機的成績，只存在這台電腦：打過幾局、贏過幾局，以及各場地的最高氣運。</summary>
public static class SoloRecords
{
    private const string Path = "user://solo.cfg", Total = "total", Best = "best";

    private static string Key(ArenaMap map, int seconds, BotLevel level) => $"{map.Name}_{seconds}_{(int)level}";

    /// <summary>選場地時看得到要超過多少；沒選定場地就說總成績，從沒打過則為空字串。</summary>
    public static string Tell(ArenaMap? map, int seconds, BotLevel level)
    {
        var file = new ConfigFile();
        if (file.Load(Path) != Error.Ok) return "";
        if (map == null) return $"單機 {file.GetValue(Total, "matches", 0).AsInt32()} 局　奪運 {file.GetValue(Total, "wins", 0).AsInt32()} 次";
        int best = file.GetValue(Best, Key(map, seconds, level), 0).AsInt32();
        return best == 0 ? "這樣的設定還沒打過" : $"你最高拿過 {best} 氣運";
    }

    /// <summary>記下打完的一局，回傳要寫在結算上的話。</summary>
    /// <param name="seconds">對局長度。時間愈長、電腦愈弱，氣運愈高，所以分開比。</param>
    public static string Add(ArenaMap map, int seconds, BotLevel level, int luck, bool won)
    {
        var file = new ConfigFile();
        // 讀不到就當作第一次打
        file.Load(Path);
        int matches = file.GetValue(Total, "matches", 0).AsInt32() + 1, wins = file.GetValue(Total, "wins", 0).AsInt32() + (won ? 1 : 0);
        string key = Key(map, seconds, level);
        int best = file.GetValue(Best, key, 0).AsInt32();
        file.SetValue(Total, "matches", matches);
        file.SetValue(Total, "wins", wins);
        file.SetValue(Best, key, Math.Max(best, luck));
        file.Save(Path);
        string record = best == 0 ? "" : luck > best ? $"　{map.Name}氣運新高！原本是 {best}" : $"　你在{map.Name}最高拿過 {best}";
        return $"單機 {matches} 局　奪運 {wins} 次{record}";
    }
}
