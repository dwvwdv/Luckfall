using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>看示範：小場景裡照著排好的動作，把每個職業、特殊爆竹與場地機關演一遍。用的是對局真正的規則，不是動畫。</summary>
/// <param name="first">一打開先演哪個職業。</param>
public partial class DemoMenu(Profession first) : Panel
{
    private Action _close = null!;
    private readonly Label _title = Ui.Centered("", 36, Palette.Cinnabar), _step = Ui.Centered("", 24, Palette.Ink);
    private readonly DemoStage _stage = new() { CustomMinimumSize = new(800, 448) };

    public DemoMenu() : this(default) { }

    public override void _Ready()
    {
        _close = Ui.Cover(this);
        VBoxContainer box = Ui.Screen(this);
        box.AddThemeConstantOverride("separation", 12);
        var lists = new VBoxContainer { CustomMinimumSize = new(220, 0) };
        var tabs = new ButtonGroup();
        var top = new List<Control>();
        foreach (var (name, lessons) in Demo.Chapters)
        {
            // 太多就分兩欄，不然底下的會掉出畫面
            bool many = lessons.Length > 8;
            var list = new GridContainer { Visible = false, Columns = many ? 2 : 1 };
            foreach (string gap in (string[])["h_separation", "v_separation"]) list.AddThemeConstantOverride(gap, 8);
            lists.AddChild(list);
            var group = new ButtonGroup();
            Button[] buttons = [.. lessons.Select(d => Choice(Ui.Small(d.Name, () => { }), group, () => Play(d)))];
            foreach (Button b in buttons)
            {
                (b.CustomMinimumSize, b.SizeFlagsHorizontal) = (new(many ? 106 : 220, b.CustomMinimumSize.Y), SizeFlags.ExpandFill);
                list.AddChild(b);
            }
            top.Add(Choice(Ui.Button(name, () => { }), tabs, () =>
            {
                foreach (Control other in lists.GetChildren().Cast<Control>()) other.Visible = other == list;
                int at = Array.FindIndex(buttons, b => b.ButtonPressed);
                if (at < 0) buttons[0].ButtonPressed = true;
                else Play(lessons[at]);
            }));
        }
        box.AddChild(Ui.Row([.. top, Ui.Button("完成", () => _close())]));
        var right = new VBoxContainer();
        right.AddThemeConstantOverride("separation", 8);
        _overlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var framed = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore };
        framed.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        framed.AddChild(_stage);
        framed.AddChild(_overlay);
        foreach (Control c in (Control[])[_title, framed, _step]) right.AddChild(c);
        HBoxContainer body = Ui.Row(lists, right);
        body.AddThemeConstantOverride("separation", 28);
        box.AddChild(body);
        ((Button)lists.GetChild(0).GetChild((int)first)).ButtonPressed = true;
        top[0].GrabFocus();
    }

    /// <summary>移到哪個就選哪個，不必再按一次。</summary>
    private static Button Choice(Button b, ButtonGroup group, Action chosen)
    {
        (b.ToggleMode, b.ButtonGroup) = (true, group);
        b.FocusEntered += () => b.ButtonPressed = true;
        b.Toggled += on => { if (on) chosen(); };
        return b;
    }

    private void Play(Demo demo)
    {
        _title.Text = demo.Title;
        _stage.Open(demo);
        ShowKeys(demo);
    }

    public override void _Process(double delta)
    {
        _step.Text = _stage.Words;
        foreach (var (what, cap) in _keys)
        {
            bool held = _stage.Holding(what);
            cap.Modulate = new(1, 1, 1, held ? 1 : .7f);
            cap.AddThemeStyleboxOverride("panel", held ? _lit : _unlit);
        }
    }

    /// <summary>畫面上方排出會用到的按鍵，按到哪個就亮哪個。用的是玩家自己的按鍵設定。</summary>
    private void ShowKeys(Demo demo)
    {
        _row?.QueueFree();
        _keys.Clear();
        foreach (Buttons what in demo.Uses)
        {
            string verb = what switch { Buttons.Left => "往左", Buttons.Right => "往右", Buttons.Jump => "跳", Buttons.Bomb => "放爆竹", Buttons.Skill => "技能", _ => "拋出" };
            Label key = Ui.Text(PlayerInput.NameOf(what), 24, Palette.Gold);
            _keys.Add((what, Ui.Plate(PlayerInput.UsingTouch && what is not (Buttons.Left or Buttons.Right) ? key : Ui.Row(key, Ui.Text(verb, 24, Palette.Paper)), "plate_dark", 10)));
        }
        _row = Ui.Row([.. _keys.Select(k => k.Cap)]);
        _row.SetAnchorsAndOffsetsPreset(LayoutPreset.TopWide, LayoutPresetMode.Minsize, 10);
        _overlay.AddChild(_row);
    }

    private readonly List<(Buttons What, PanelContainer Cap)> _keys = [];
    private readonly Control _overlay = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly StyleBox _lit = Ui.Skin("main", 10), _unlit = Ui.Skin("plate_dark", 10);
    private HBoxContainer? _row;

    public override void _UnhandledInput(InputEvent e)
    {
        if (!PlayerInput.IsBack(e)) return;
        GetViewport().SetInputAsHandled();
        _close();
    }
}

/// <summary>演示範的小場景，演完從頭再來。</summary>
public partial class DemoStage : SubViewportContainer
{
    private readonly SubViewport _port = new() { HandleInputLocally = false, GuiDisableInput = true };
    private Demo? _demo;
    private MatchSim _sim = null!;
    private MatchView _view = null!;
    private double _accumulator;
    private int _tick;

    public bool Holding(Buttons what) => _demo?.Holding(what, _tick) == true;

    public string Words => _demo?.Words.Last(w => w.From <= _tick).Text ?? "";

    public override void _Ready()
    {
        (Stretch, MouseFilter) = (true, MouseFilterEnum.Ignore);
        AddChild(_port);
    }

    public void Open(Demo demo)
    {
        if (_demo != null) _view.QueueFree();
        (_demo, _tick, _accumulator) = (demo, 0, 0);
        _sim = demo.Begin();
        _port.AddChild(_view = new() { Showcase = true });
        _view.Setup(_sim.Map, MatchSnapshot.Capture(_sim, 0), 0, null);
    }

    public override void _Process(double delta)
    {
        if (_demo == null) return;
        float step = Mathf.Min((float)delta, .1f);
        for (_accumulator += step; _accumulator >= MatchConfig.Dt; _accumulator -= MatchConfig.Dt)
        {
            if (_tick >= _demo.Length) { Open(_demo); return; }
            _demo.Step(_sim, _tick++);
            _view.Advance(MatchSnapshot.Capture(_sim, 0), _sim.Events);
        }
        _view.Render((float)(_accumulator / MatchConfig.Dt), step);
    }
}
