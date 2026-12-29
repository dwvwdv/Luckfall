using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>生涯成績：單機與連線打完的每一局都算進來，綁了信箱的帳號會加上別台裝置的，見 <see cref="Elsewhere"/>。</summary>
public static class Career
{
    private const string Path = "user://career.cfg", Total = "total", Played = "played", Won = "won";

    /// <summary>打完一局記一次，回傳剛好在這一局練成的職業稱號，沒有就是空字串。</summary>
    public static string Add(PlayerView me, bool won)
    {
        ConfigFile file = Open();
        void Count(string section, string key, int more) => file.SetValue(section, key, file.GetValue(section, key, 0).AsInt32() + more);
        Count(Total, "matches", 1);
        Count(Total, "wins", won ? 1 : 0);
        Count(Total, "hits", me.HitsLanded);
        Count(Total, "taken", me.HitsTaken);
        Count(Total, "picked", me.Collected);
        Count(Played, $"{me.Profession}", 1);
        Count(Won, $"{me.Profession}", won ? 1 : 0);
        file.Store(Path);
        return won && file.GetValue(Won, $"{me.Profession}", 0).AsInt32() + Elsewhere.Sum("career", Won, $"{me.Profession}") == Titles.MasteryWins ? Titles.Mastery[(int)me.Profession] : "";
    }

    /// <summary>總成績裡的一項加一。</summary>
    public static void Bump(string key)
    {
        ConfigFile file = Open();
        file.SetValue(Total, key, file.GetValue(Total, key, 0).AsInt32() + 1);
        file.Store(Path);
    }

    /// <summary>總成績裡的一項，別台裝置的也算。</summary>
    public static int Count(string key) => Open().GetValue(Total, key, 0).AsInt32() + Elsewhere.Sum("career", Total, key);

    /// <summary>練成了幾種職業。</summary>
    public static int Mastered() => Masters().Count();

    /// <summary>練成了哪些職業。</summary>
    private static IEnumerable<Profession> Masters()
    {
        ConfigFile file = Open();
        return Enum.GetValues<Profession>().Where(p => WonAs(file, p) >= Titles.MasteryWins);
    }

    private static int WonAs(ConfigFile file, Profession p) => file.GetValue(Won, $"{p}", 0).AsInt32() + Elsewhere.Sum("career", Won, $"{p}");
    /// <summary>用這個職業奪運幾次。</summary>
    public static int WonAs(Profession p) => WonAs(Open(), p);

    /// <summary>自己要穿名家裝的職業，見 <see cref="PlayerCard.Suits"/>。要讀檔，不要每一格都問。</summary>
    public static int Suits(Settings settings) => settings.Suit ? Masters().Sum(p => 1 << (int)p) : 0;

    /// <summary>後來才加的職業，還沒用過。原本就有的不算，免得第一次玩的人看到一整排「新」。</summary>
    public static bool Untried(Profession p) =>
        p >= Profession.NightWatchman && PlayedAs(p) == 0;

    /// <summary>用這個職業打完幾局。</summary>
    public static int PlayedAs(Profession p) => Open().GetValue(Played, $"{p}", 0).AsInt32() + Elsewhere.Sum("career", Played, $"{p}");

    /// <summary>最常用的職業，一局都沒打過是 null。</summary>
    public static Profession? Favorite()
    {
        ConfigFile file = Open();
        int Played(Profession p) => file.GetValue(Career.Played, $"{p}", 0).AsInt32() + Elsewhere.Sum("career", Career.Played, $"{p}");
        Profession best = Enum.GetValues<Profession>().MaxBy(Played);
        return Played(best) > 0 ? best : null;
    }

    /// <summary>總成績一行，下面是每種職業各打過幾局；一局都沒打過就回傳 null。</summary>
    /// <param name="title">依職業與奪運次數，做出專屬稱號那一行。</param>
    /// <param name="suits">穿著名家裝的職業。</param>
    public static Control? Card(Func<Profession, int, Control> title, int suits)
    {
        ConfigFile file = Open();
        int Get(string section, string key) => file.GetValue(section, key, 0).AsInt32() + Elsewhere.Sum("career", section, key);
        if (Get(Total, "matches") == 0) return null;
        var card = new VBoxContainer();
        card.AddThemeConstantOverride("separation", 10);
        card.AddChild(Ui.Centered($"打過 {Get(Total, "matches")} 局　奪運 {Get(Total, "wins")} 次　炸中 {Get(Total, "hits")}　被炸 {Get(Total, "taken")}　撿到 {Get(Total, "picked")} 氣運", 24, Palette.Ink));
        var jobs = new GridContainer { Columns = 4, SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter };
        jobs.AddThemeConstantOverride("h_separation", 6);
        jobs.AddThemeConstantOverride("v_separation", 16);
        Profession[] all = Enum.GetValues<Profession>();
        int most = all.Max(p => Get(Played, $"{p}"));
        foreach (Profession job in all)
        {
            int played = Get(Played, $"{job}");
            var words = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
            words.AddThemeConstantOverride("separation", 0);
            // 上千局時不空格，四欄加上試炸台才放得下；最常用的那一個標成紅字
            words.AddChild(Ui.Text(job.Info().Name, 24, played == most && most > 0 ? Palette.Cinnabar : Palette.InkSoft));
            words.AddChild(Ui.Text(played == 0 ? "還沒用過" : played < 1000 ? $"{played} 局 {Get(Won, $"{job}")} 勝" : $"{played}局{Get(Won, $"{job}")}勝", 24, played == 0 ? Palette.InkSoft : Palette.Ink));
            words.AddChild(title(job, Get(Won, $"{job}")));
            HBoxContainer one = Ui.Row(Ui.Picture(Art.Portrait(job, suit: (suits >> (int)job & 1) != 0), 2), words);
            one.Alignment = BoxContainer.AlignmentMode.Begin;
            one.AddThemeConstantOverride("separation", 4);
            jobs.AddChild(one);
        }
        card.AddChild(jobs);
        return card;
    }

    private static ConfigFile Open()
    {
        var file = new ConfigFile();
        if (file.Load(Path) == Error.Ok) return file;
        // 之前的版本只記了單機的局數與奪運次數，接著往下算
        (int matches, int wins) = SoloRecords.Totals();
        file.SetValue(Total, "matches", matches);
        file.SetValue(Total, "wins", wins);
        return file;
    }
}
