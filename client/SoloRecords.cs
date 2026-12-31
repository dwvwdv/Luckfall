using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>單機的成績，綁了信箱的帳號會加上別台裝置的：打過幾局、贏過幾局，各場地的最高氣運，贏過多強的電腦，以及學會哪些絕活。</summary>
public static class SoloRecords
{
    private const string Path = "user://solo.cfg", Total = "total", Best = "best", Beaten = "beaten", Learned = "feat", Rival = "rival";

    private static string Key(string place, int seconds, BotLevel level) => $"{place}_{seconds}_{(int)level}";

    /// <summary>今日場地每天分開記。</summary>
    public static string Today => Daily + DateTime.Today.ToString(Day);
    private const string Daily = "今日", Day = "yyyyMMdd";

    /// <summary>今日場地在這台裝置上連續打了幾天，從每天的成績數出來；不滿兩天不提。</summary>
    private static string Run(ConfigFile file)
    {
        if (!file.HasSection(Best)) return "";
        int run = Streak.Of(file.GetSectionKeys(Best).Where(k => k.StartsWith(Daily) && k.Length > Daily.Length + Day.Length)
            .Select(k => DateTime.TryParseExact(k.AsSpan(Daily.Length, Day.Length), Day, null, default, out DateTime d) ? d : default), DateTime.Today);
        return run < 2 ? "" : $"　今日場地連打 {run} 天";
    }

    /// <summary>每張內建場地贏過最強的電腦，沒贏過的不在裡面。</summary>
    public static Dictionary<string, BotLevel> Wins()
    {
        var file = new ConfigFile();
        file.Load(Path);
        return Maps.All.Select(m => (m.Name, Level: BeatenIn(file, m.Name))).Where(m => m.Level >= 0).ToDictionary(m => m.Name, m => (BotLevel)Math.Min(m.Level, BotTuning.All.Count - 1));
    }

    /// <summary>給好友比的單機成績，別台裝置的也算。</summary>
    public static SoloMarks Marks() => new(Trail.SavedBest(), TitleBook.Count(), Feats().Count);

    /// <summary>使出過絕活（<see cref="Feat"/>）的場地。</summary>
    public static HashSet<string> Feats() => [.. FeatCounts().Where(p => p.Value > 0).Select(p => p.Key)];

    /// <summary>一局裡使出夠多次（<see cref="Feat.Mastery"/>）、已經練熟的場地。</summary>
    public static HashSet<string> Masteries()
    {
        Dictionary<string, int> counts = FeatCounts();
        return [.. Maps.All.Where(m => counts[m.Name] >= Feat.Mastery(m)).Select(m => m.Name)];
    }

    /// <summary>每張內建場地的絕活單局最多使出過幾次，還沒學會是 0；別台裝置的成績也算進去。</summary>
    public static Dictionary<string, int> FeatCounts()
    {
        var file = new ConfigFile();
        file.Load(Path);
        return Maps.All.ToDictionary(m => m.Name, m => FeatTimes(file, m.Name));
    }

    /// <summary>這張場地的絕活單局最多使出過幾次，還沒學會是 0。</summary>
    public static int FeatTimes(string place)
    {
        var file = new ConfigFile();
        file.Load(Path);
        return FeatTimes(file, place);
    }

    private static int FeatTimes(ConfigFile file, string place) =>
        Math.Max(file.GetValue(Learned, place, 0).AsInt32(), Elsewhere.Most("solo", Learned, place));

    /// <summary>記下這一局第幾次使出這張場地的絕活，留最多的一局。一使出就存，中途離開也算；連線時使出的也記在這裡。</summary>
    public static void KeepFeat(string place, int times)
    {
        var file = new ConfigFile();
        file.Load(Path);
        file.SetValue(Learned, place, Math.Max(times, file.GetValue(Learned, place, 0).AsInt32()));
        file.Store(Path);
    }

    /// <summary>在這張場地贏過多強的電腦，沒贏過是 -1。</summary>
    private static int BeatenIn(ConfigFile file, string place) => Math.Max(file.GetValue(Beaten, place, -1).AsInt32(), Elsewhere.Most("solo", Beaten, place, -1));

    private static int BestIn(ConfigFile file, string key) => Math.Max(file.GetValue(Best, key, 0).AsInt32(), Elsewhere.Most("solo", Best, key));

    /// <summary>總共幾局或幾勝。</summary>
    private static int All(ConfigFile file, string key) => file.GetValue(Total, key, 0).AsInt32() + Elsewhere.Sum("solo", Total, key);

    /// <summary>這樣的設定拿過的最高氣運，沒打過是 0。</summary>
    public static int BestOf(string place, int seconds, BotLevel level)
    {
        var file = new ConfigFile();
        file.Load(Path);
        return BestIn(file, Key(place, seconds, level));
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
            file.Store(Path);
        }
    }

    /// <summary>選場地時看得到要超過多少；沒選定場地就說總成績，從沒打過則為空字串。</summary>
    public static string Tell(string? place, int seconds, BotLevel level)
    {
        var file = new ConfigFile();
        file.Load(Path);
        if (All(file, "matches") == 0) return "";
        if (place == null) return $"單機 {All(file, "matches")} 局　奪運 {All(file, "wins")} 次　贏過 {Wins().Count}／{Maps.All.Count} 張場地";
        int best = BestIn(file, Key(place, seconds, level));
        string beaten = place == Today ? Run(file) : Wins().TryGetValue(place, out BotLevel top) ? $"　贏過{BotTuning.All[(int)top].Name}電腦" : "";
        return (best == 0 ? "這樣的設定還沒打過" : $"你最高拿過 {best} 氣運") + beaten;
    }

    /// <summary>只算這台裝置的。</summary>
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
    /// <param name="feat">這一局「學會」或「練熟」了這張場地的絕活；都沒有就是空字串。</param>
    public static string Add(string place, string name, int seconds, BotLevel level, int luck, bool won, string feat)
    {
        var file = new ConfigFile();
        // 讀不到就當作第一次打
        file.Load(Path);
        int matches = file.GetValue(Total, "matches", 0).AsInt32() + 1, wins = file.GetValue(Total, "wins", 0).AsInt32() + (won ? 1 : 0);
        string key = Key(place, seconds, level);
        int best = BestIn(file, key), beaten = BeatenIn(file, place);
        file.SetValue(Total, "matches", matches);
        file.SetValue(Total, "wins", wins);
        file.SetValue(Best, key, Math.Max(best, luck));
        // 今日場地每天都不同，不算在內
        bool first = false;
        if (won && Maps.All.Any(m => m.Name == place))
        {
            first = beaten < 0;
            file.SetValue(Beaten, place, Math.Max(beaten, (int)level));
        }
        file.Store(Path);
        (matches, wins) = (All(file, "matches"), All(file, "wins"));
        string record = first ? $"　第一次在{name}奪運！" : feat != "" ? $"　{feat}{name}的絕活！" : best == 0 ? "" : luck > best ? $"　{name}氣運新高！原本是 {best}" : $"　你在{name}最高拿過 {best}";
        return $"單機 {matches} 局　奪運 {wins} 次{record}{(place == Today ? Run(file) : "")}";
    }
}
