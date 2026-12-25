using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>單機出戰前的準備：左邊選職業與人數、時間、電腦，右邊看圖選場地。</summary>
public partial class SoloMenu(Settings settings) : Panel
{
    private const int Columns = 4, Rows = 4, Gap = 4;
    private readonly Label _place = Ui.Text("", 24, Palette.Cinnabar), _blurb = Ui.Text("", 24, Palette.InkSoft);

    /// <summary>以前打出的成績，跟著選的場地、時間與電腦變。</summary>
    private readonly Label _record = Ui.Text("", 24, Palette.Jade);
    private int _shown;

    public event Action? StartRequested, BackRequested;

    public SoloMenu() : this(new()) { }

    public override void _Ready()
    {
        VBoxContainer box = Ui.Screen(this);
        box.AddChild(Ui.Centered("單機對戰", 48, Palette.Cinnabar));

        var left = new VBoxContainer();
        left.AddThemeConstantOverride("separation", 12);
        left.AddChild(Ui.Text("職業", 24, Palette.Cinnabar));
        var picker = new ProfessionPicker(settings);
        left.AddChild(picker);
        left.AddChild(Ui.Text("對局", 24, Palette.Cinnabar));
        HBoxContainer rules = Ui.Row(
            Cycle(() => Ui.CountText(settings.PlayerCount, settings.Teamed),
                () => (settings.PlayerCount, settings.Teamed) = RoomSettings.NextFill(settings.PlayerCount, settings.Teamed)),
            Cycle(() => Ui.LengthText(settings.MatchSeconds), () => settings.MatchSeconds = RoomSettings.NextLength(settings.MatchSeconds)),
            Cycle(() => $"電腦：{BotTuning.All[(int)settings.BotLevel].Name}", () => settings.BotLevel = (BotLevel)(((int)settings.BotLevel + 1) % BotTuning.All.Count)));
        left.AddChild(rules);
        left.AddChild(_record);

        var right = new VBoxContainer();
        right.AddThemeConstantOverride("separation", 12);
        // 選到的名字和標題同一行，省下的高度多放一列場地
        HBoxContainer heading = Ui.Row(Ui.Text("場地", 24, Palette.Cinnabar), _place);
        (heading.Alignment, _place.LabelSettings.FontColor) = (BoxContainer.AlignmentMode.Begin, Palette.Ink);
        heading.AddThemeConstantOverride("separation", 16);
        right.AddChild(heading);
        var grid = new GridContainer { Columns = Columns };
        grid.AddThemeConstantOverride("h_separation", 4);
        grid.AddThemeConstantOverride("v_separation", Gap);
        var group = new ButtonGroup();
        for (int i = -1; i < Maps.All.Count; i++) grid.AddChild(MapButton(i, group));
        // 頁面高度只放得下四列，再多就捲動，選到哪裡捲到哪裡
        var scroll = new ScrollContainer { FollowFocus = true, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        scroll.AddChild(grid);
        float row = grid.GetChild<Control>(0).CustomMinimumSize.Y + Gap;
        bool more = grid.GetChildCount() > Columns * Rows;
        // 多露出半個間距與下一列的上緣，看得出下面還有
        scroll.CustomMinimumSize = new(grid.GetCombinedMinimumSize().X + (more ? 12 : 0), row * Rows - Gap + (more ? 18 : 0));
        // 不必捲動時不裁切，選取框才不會少一邊
        scroll.ClipContents = more;
        right.AddChild(scroll);
        if (settings.Map >= 0) Callable.From(() => scroll.EnsureControlVisible(grid.GetChild<Control>(settings.Map + 1))).CallDeferred();
        // 每張圖的說明長短不同，留好兩行才不會推擠版面
        (_blurb.AutowrapMode, _blurb.CustomMinimumSize) = (TextServer.AutowrapMode.Arbitrary, new(0, 60));
        right.AddChild(_blurb);
        Describe(settings.Map);

        HBoxContainer body = Ui.Row(left, right);
        body.AddThemeConstantOverride("separation", 28);
        box.AddChild(body);
        Button start = Ui.Dress(Ui.Button("開始", () => Go(StartRequested)), Ui.Look.Main);
        start.CustomMinimumSize = new(320, 0);
        box.AddChild(Ui.Row(Ui.Button("返回", () => Go(BackRequested)), start));
        start.GrabFocus();
    }

    /// <summary>每按一次換下一個選項的按鈕。</summary>
    private Button Cycle(Func<string> text, Action next)
    {
        Button b = null!;
        b = Ui.Small(text(), () => { next(); b.Text = text(); Recall(); });
        // 字數會變，留好最長的寬度
        b.CustomMinimumSize = new(192, 0);
        return b;
    }

    private Button MapButton(int index, ButtonGroup group)
    {
        var thumb = new MapCard.Thumb(2) { Position = new(4, 4) };
        thumb.Show(index < 0 ? null : Maps.All[index]);
        Button b = Ui.Button("", () => { settings.Map = index; Describe(index); });
        // 還沒選，移上去就先看得到名字與說明
        b.FocusEntered += () => Describe(index);
        b.MouseEntered += () => Describe(index);
        b.FocusExited += () => Describe(settings.Map);
        b.MouseExited += () => Describe(settings.Map);
        b.CustomMinimumSize = thumb.CustomMinimumSize + new Vector2(8, 8);
        (b.ToggleMode, b.ButtonGroup, b.ButtonPressed) = (true, group, settings.Map == index);
        b.AddThemeStyleboxOverride("normal", Ui.Box(Colors.Transparent, 0));
        b.AddThemeStyleboxOverride("hover", Ui.Box(Palette.PaperShade, 0));
        b.AddThemeStyleboxOverride("pressed", Ui.Box(Palette.Jade, 0));
        b.AddThemeStyleboxOverride("hover_pressed", Ui.Box(Palette.Jade, 0));
        b.AddChild(thumb);
        return b;
    }

    private void Describe(int map)
    {
        _shown = map;
        Recall();
        _place.Text = map < 0 ? "隨機" : Maps.All[map].Name;
        _blurb.Text = map < 0 ? "每一局隨機挑一張場地" : MapCard.Blurb(map);
    }

    private void Recall() => _record.Text = SoloRecords.Tell(_shown < 0 ? null : Maps.All[_shown], settings.MatchSeconds, settings.BotLevel);

    public override void _UnhandledInput(InputEvent e)
    {
        if (!PlayerInput.IsBack(e)) return;
        GetViewport().SetInputAsHandled();
        Go(BackRequested);
    }

    private void Go(Action? action)
    {
        settings.Save();
        action?.Invoke();
    }
}
