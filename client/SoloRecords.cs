using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>單機的成績，只存在這台電腦：打過幾局、贏過幾局，各場地的最高氣運，以及贏過多強的電腦。</summary>
public static class SoloRecords
{
    private const string Path = "user://solo.cfg", Total = "total", Best = "best", Beaten = "beaten", Rival = "rival";

    private static string Key(string place, int seconds, BotLevel level) => $"{place}_{seconds}_{(int)level}";

    /// <summary>今日場地每天分開記。</summary>
    public static string Today => $"今日{DateTime.Today:yyyyMMdd}";

    /// <summary>每張內建場地贏過最強的電腦，沒贏過的不在裡面。</summary>
    public static Dictionary<string, BotLevel> Wins()
    {
        var file = new ConfigFile();
        if (file.Load(Path) != Error.Ok) return [];
        return Maps.All.Where(m => file.HasSectionKey(Beaten, m.Name)).ToDictionary(m => m.Name, m => (BotLevel)Math.Clamp(file.GetValue(Beaten, m.Name).AsInt32(), 0, BotTuning.All.Count - 1));
    }

    /// <summary>這樣的設定拿過的最高氣運，沒打過是 0。</summary>
    public static int BestOf(string place, int seconds, BotLevel level)
    {
        var file = new ConfigFile();
        return file.Load(Path) == Error.Ok ? file.GetValue(Best, Key(place, seconds, level), 0).AsInt32() : 0;
    }

    /// <summary>最近一次和好友比今日場地：哪一天、哪種設定，以及那時已經贏過自己的好友。重開遊戲後還要記得，才不會重複說。</summary>
    public static (string Place, string Key, int Luck, string[] Ahead)? Compared
    {
        get
        {
            var file = new ConfigFile();
            if (file.Load(Path) != Error.Ok || !file.HasSection(Rival)) return null;
            return (file.GetValue(Rival, "place", "").AsString(), file.GetValue(Rival, "key", "").AsString(), file.GetValue(Rival, "luck", 0).AsInt32(), file.GetValue(Rival, "ahead", System.Array.Empty<string>()).AsStringArray());
        }
        set
        {
            var file = new ConfigFile();
            file.Load(Path);
            if (value is not { } v) return;
            file.SetValue(Rival, "place", v.Place);
            file.SetValue(Rival, "key", v.Key);
            file.SetValue(Rival, "luck", v.Luck);
            file.SetValue(Rival, "ahead", v.Ahead);
            file.Save(Path);
        }
    }

    /// <summary>選場地時看得到要超過多少；沒選定場地就說總成績，從沒打過則為空字串。</summary>
    public static string Tell(string? place, int seconds, BotLevel level)
    {
        var file = new ConfigFile();
        if (file.Load(Path) != Error.Ok) return "";
        if (place == null) return $"單機 {file.GetValue(Total, "matches", 0).AsInt32()} 局　奪運 {file.GetValue(Total, "wins", 0).AsInt32()} 次　贏過 {Wins().Count}／{Maps.All.Count} 張場地";
        int best = file.GetValue(Best, Key(place, seconds, level), 0).AsInt32();
        string beaten = Wins().TryGetValue(place, out BotLevel top) ? $"　贏過{BotTuning.All[(int)top].Name}電腦" : "";
        return (best == 0 ? "這樣的設定還沒打過" : $"你最高拿過 {best} 氣運") + beaten;
    }

    public static (int Matches, int Wins) Totals()
    {
        var file = new ConfigFile();
        file.Load(Path);
        return (file.GetValue(Total, "matches", 0).AsInt32(), file.GetValue(Total, "wins", 0).AsInt32());
    }

    /// <summary>記下打完的一局，回傳要寫在結算上的話。</summary>
    /// <param name="place">記在哪張場地底下。</param>
    /// <param name="name">寫給玩家看的場地名。</param>
    /// <param name="seconds">對局長度。時間愈長、電腦愈弱，氣運愈高，所以分開比。</param>
    public static string Add(string place, string name, int seconds, BotLevel level, int luck, bool won)
    {
        var file = new ConfigFile();
        // 讀不到就當作第一次打
        file.Load(Path);
        int matches = file.GetValue(Total, "matches", 0).AsInt32() + 1, wins = file.GetValue(Total, "wins", 0).AsInt32() + (won ? 1 : 0);
        string key = Key(place, seconds, level);
        int best = file.GetValue(Best, key, 0).AsInt32();
        file.SetValue(Total, "matches", matches);
        file.SetValue(Total, "wins", wins);
        file.SetValue(Best, key, Math.Max(best, luck));
        // 今日場地每天都不同，不算在內
        bool first = false;
        if (won && Maps.All.Any(m => m.Name == place))
        {
            int beaten = file.GetValue(Beaten, place, -1).AsInt32();
            first = beaten < 0;
            file.SetValue(Beaten, place, Math.Max(beaten, (int)level));
        }
        file.Save(Path);
        string record = first ? $"　第一次在{name}奪運！" : best == 0 ? "" : luck > best ? $"　{name}氣運新高！原本是 {best}" : $"　你在{name}最高拿過 {best}";
        return $"單機 {matches} 局　奪運 {wins} 次{record}";
    }
}
