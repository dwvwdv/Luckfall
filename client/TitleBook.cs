using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>稱號簿：結算時得過哪些稱號、各得過幾次，單機與連線都算，綁了信箱的帳號會加上別台裝置的。疊在主頁上。</summary>
public partial class TitleBook(Settings settings) : Panel
{
    private const string Path = "user://titles.cfg", Section = "earned";

    /// <summary>名稱與怎麼得到，除了闖關、系列賽與絕活的，規則見 <see cref="Titles.Award"/>。</summary>
    private static readonly (string Name, string How)[] All =
    [
        (Titles.Peaceful, "拿下榜首，炸中的次數卻比大家少很多"),
        (Titles.Lucky, "全場被炸最少"),
        (Titles.Bomber, "全場炸中最多"),
        (Titles.Unlucky, "全場被炸最多"),
        (Titles.Collector, "全場撿得最多"),
        (Titles.Passing, "撿得最多，最後卻沒留住"),
        (Titles.Tourist, "全場炸中最少"),
        (Titles.Conqueror, "單機闖關，九關全過"),
        (Titles.Champion, "好友房系列賽，贏過朋友拿下總冠軍"),
        (Titles.Versatile, "每張場地的絕活都使出過"),
    ];

    private Action _close = null!;
    private TrialBlast _trial = null!;
    private readonly List<(string Name, string Idle, Label Mark)> _earned = [];

    public TitleBook() : this(new()) { }

    /// <summary>記下這一局得到的稱號，回傳是不是第一次得到。</summary>
    public static bool Keep(string title)
    {
        var file = new ConfigFile();
        // 讀不到就當作第一次
        file.Load(Path);
        int before = file.GetValue(Section, title, 0).AsInt32();
        file.SetValue(Section, title, before + 1);
        file.Store(Path);
        return before + Elsewhere.Sum("titles", Section, title) == 0;
    }

    /// <summary>得過沒有，別台裝置的也算。</summary>
    public static bool Has(string title)
    {
        var file = new ConfigFile();
        file.Load(Path);
        return file.GetValue(Section, title, 0).AsInt32() + Elsewhere.Sum("titles", Section, title) > 0;
    }

    /// <summary>總共得過幾種，包含職業專屬的。</summary>
    public static int Count() => All.Count(t => Has(t.Name)) + Career.Mastered();

    public override void _Ready()
    {
        _close = Ui.Cover(this);
        _trial = new(settings);
        var file = new ConfigFile();
        file.Load(Path);
        VBoxContainer box = Ui.Screen(this, .6f);
        box.AddChild(Ui.Centered("稱號簿", 48, Palette.Cinnabar));
        var table = new GridContainer { Columns = 3, SizeFlagsHorizontal = SizeFlags.ShrinkCenter };
        table.AddThemeConstantOverride("h_separation", 28);
        table.AddThemeConstantOverride("v_separation", 0);
        int have = 0;
        // 先做成績那頁，練成的專屬稱號才算得進總數
        Control? career = Career.Card(Master, Career.Suits(settings));
        foreach ((string name, string how) in All)
        {
            int times = file.GetValue(Section, name, 0).AsInt32() + Elsewhere.Sum("titles", Section, name);
            if (times > 0) have++;
            Label way = Ui.Text(how, 24, times > 0 ? Palette.Ink : Palette.InkSoft), count = Ui.Text(times > 0 ? $"{times} 次" : "還沒得過", 24, times > 0 ? Palette.Jade : Palette.InkSoft);
            way.SizeFlagsVertical = count.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            table.AddChild(times > 0 ? Shown(name, Pick(name)) : Shown(name, Ui.Text(name, 24, Palette.InkSoft), true));
            if (times > 0) _earned.Add((name, $"{times} 次", count));
            table.AddChild(way);
            table.AddChild(count);
        }
        Action link = () => { };
        if (career == null) box.AddChild(Beside(table));
        else
        {
            var (heads, pages) = Ui.Tabs(("稱號", table), ("各職業成績", career));
            box.AddChild(heads);
            box.AddChild(Beside(pages));
            link = () => Link([.. heads.GetChildren().Cast<Button>()], pages.GetCurrentTabControl(), [.. box.GetChild(-1).GetChildren().OfType<Button>()]);
            pages.TabChanged += _ => link();
        }
        Refresh();
        int all = All.Length + Titles.Mastery.Count;
        Button done = Ui.Button("完成", () => _close());
        // 清單長，說明和按鈕同一行才放得下
        HBoxContainer foot = Ui.Row(Ui.Text(have == 0 ? "打完一局在結算頒發" : $"收集了 {have} / {all}，戴上就炸出它的花樣", 24, Palette.Jade), Ui.Small("最近對局", () => AddChild(new Journal())), Ui.Small("裝扮", () => AddChild(new PalBook(settings))), done);
        foot.AddThemeConstantOverride("separation", 28);
        box.AddChild(foot);
        link();
        done.GrabFocus();
        // 還沒戴就先放一種得過的，一打開就看得到花樣
        _trial.Try(settings.Title != "" ? settings.Title : _earned.Select(t => t.Name).FirstOrDefault(""));

        // 試炸台擺在右邊，換分頁時不動
        HBoxContainer Beside(Control list)
        {
            HBoxContainer row = Ui.Row(list, _trial);
            row.AddThemeConstantOverride("separation", 16);
            return row;
        }

        // 練成了可以戴上，還沒練成就寫進度
        Control Master(Profession job, int wins)
        {
            string name = Titles.Mastery[(int)job];
            if (wins < Titles.MasteryWins) return Ui.Text($"{name} {wins}/{Titles.MasteryWins}", 24, Palette.InkSoft);
            have++;
            Label mark = Ui.Text("", 24, Palette.Jade);
            _earned.Add((name, "", mark));
            return Ui.Row(Shown(name, Pick(name)), mark);
        }
    }

    /// <summary>得過的稱號靠左，方向鍵照位置找會直接跳過，所以接好上下的順序：分頁、稱號、底下那一排。</summary>
    private static void Link(Button[] heads, Control page, Button[] foot)
    {
        Button[] picks = [.. page.FindChildren("*", "Button", owned: false).Cast<Button>()];
        void Join(Button above, Button below, bool down, bool up)
        {
            if (down) above.FocusNeighborBottom = above.GetPathTo(below);
            if (up) below.FocusNeighborTop = below.GetPathTo(above);
        }
        Button first = picks.FirstOrDefault(foot[^1]), last = picks.LastOrDefault(heads.First(h => h.ButtonPressed));
        foreach (Button h in heads) Join(h, first, true, false);
        foreach (Button b in foot) Join(last, b, false, true);
        if (picks.Length == 0) return;
        Join(heads.First(h => h.ButtonPressed), first, false, true);
        Join(last, foot[^1], true, false);
    }

    /// <summary>前面擺上戴著時爆竹炸出的花樣。</summary>
    /// <param name="secret">還沒得過，花樣只露出剪影。</param>
    private static HBoxContainer Shown(string name, Control label, bool secret = false)
    {
        TextureRect picture = Flourish.Picture(name);
        if (secret) picture.SelfModulate = new(0, 0, 0, .35f);
        HBoxContainer row = Ui.Row(picture, label);
        row.Alignment = BoxContainer.AlignmentMode.Begin;
        row.AddThemeConstantOverride("separation", 8);
        return row;
    }

    /// <summary>得過的稱號，再按一次就拿下來。平常只有字，指到才出現底色。</summary>
    private Button Pick(string name)
    {
        Button pick = Ui.Small(name, () =>
        {
            settings.Title = settings.Title == name ? "" : name;
            settings.Save();
            Refresh();
            _trial.Try(settings.Title, again: true);
        });
        // 指到或選到就先看花樣，不必戴上
        pick.MouseEntered += () => _trial.Try(name);
        pick.FocusEntered += () => _trial.Try(name);
        // 上下不留白，和還沒得過的那幾列一樣高
        pick.AddThemeStyleboxOverride("normal", new StyleBoxEmpty());
        foreach (string state in (string[])["hover", "pressed"]) pick.AddThemeStyleboxOverride(state, Ui.Skin($"quiet_{state}", 0, 0));
        foreach (string color in (string[])["font_color", "font_hover_color", "font_pressed_color", "font_focus_color"]) pick.AddThemeColorOverride(color, Palette.Cinnabar);
        pick.CustomMinimumSize = Vector2.Zero;
        return pick;
    }

    private void Refresh()
    {
        foreach (var (name, idle, mark) in _earned) mark.Text = settings.Title == name ? "戴著" : idle;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!PlayerInput.IsBack(e)) return;
        GetViewport().SetInputAsHandled();
        _close();
    }
}
