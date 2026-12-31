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
    private VBoxContainer _box = null!, _lists = null!;
    private Button _try = null!, _reset = null!;
    private TouchPad? _pad;
    private Demo? _current;
    private bool _trying;
    private ulong _startedFrame;
    /// <summary>自己試試時還沒按過的鈕。</summary>
    private List<Buttons> _untried = [];

    public DemoMenu() : this(default) { }

    public override void _Ready()
    {
        _close = Ui.Cover(this);
        _box = Ui.Screen(this);
        _box.AddThemeConstantOverride("separation", 12);
        _lists = new VBoxContainer { CustomMinimumSize = new(220, 0) };
        var tabs = new ButtonGroup();
        var top = new List<Control>();
        foreach (var (name, lessons) in Demo.Chapters)
        {
            // 一排放得下八個，再多就排兩欄
            var list = new GridContainer { Visible = false, Columns = lessons.Length > 8 ? 2 : 1 };
            list.AddThemeConstantOverride("h_separation", 8);
            list.AddThemeConstantOverride("v_separation", 8);
            _lists.AddChild(list);
            var group = new ButtonGroup();
            Button[] buttons = [.. lessons.Select(d => Choice(Ui.Small(d.Name, () => { }), group, () => Play(d)))];
            foreach (Button b in buttons)
            {
                (b.CustomMinimumSize, b.SizeFlagsHorizontal) = (new(0, b.CustomMinimumSize.Y), SizeFlags.ExpandFill);
                list.AddChild(b);
            }
            Button tab = Choice(Ui.Button(name, () => { }), tabs, () =>
            {
                foreach (Control other in _lists.GetChildren().Cast<Control>()) other.Visible = other == list;
                int at = Array.FindIndex(buttons, b => b.ButtonPressed);
                if (at < 0) buttons[0].ButtonPressed = true;
                else Play(lessons[at]);
            });
            tab.CustomMinimumSize = new(156, 0);
            top.Add(tab);
        }
        _try = Ui.Dress(Ui.Button("自己試試", () => { if (_trying) StopTry(); else StartTry(); }), Ui.Look.Main);
        _try.CustomMinimumSize = new(196, 0);
        _reset = Ui.Button("重設", ResetTry);
        _reset.CustomMinimumSize = new(136, 0);
        _reset.Visible = false;
        Button done = Ui.Button("完成", () => { StopTry(false, false); _close(); });
        done.CustomMinimumSize = new(156, 0);
        HBoxContainer bar = Ui.Row([.. top, _try, _reset, done]);
        // _reset 只在練習中顯示（那時選單不拿焦點），平時左右焦點直接連在「自己試試」與「完成」之間
        bar.Ready += () => (_try.FocusNeighborRight, done.FocusNeighborLeft) = (_try.GetPathTo(done), done.GetPathTo(_try));
        _box.AddChild(bar);
        var right = new VBoxContainer();
        right.AddThemeConstantOverride("separation", 8);
        _overlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var framed = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore };
        framed.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        framed.AddChild(_stage);
        framed.AddChild(_overlay);
        foreach (Control c in (Control[])[_title, framed, _step]) right.AddChild(c);
        HBoxContainer body = Ui.Row(_lists, right);
        body.AddThemeConstantOverride("separation", 28);
        _box.AddChild(body);
        ((Button)_lists.GetChild(0).GetChild((int)first)).ButtonPressed = true;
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
        if (_trying) StopTry(false, false);
        _current = demo;
        _title.Text = demo.Title;
        _stage.Open(demo);
        ShowKeys(demo);
    }

    private void StartTry()
    {
        if (_trying || _current == null) return;
        _trying = true;
        _startedFrame = Engine.GetProcessFrames();
        _try.Text = "回示範";
        Ui.Dress(_try, Ui.Look.Dark);
        _reset.Visible = true;
        // 練習中讓場景本身拿著焦點，方向鍵與空白鍵才不會移動選單或按到按鈕
        _box.FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Disabled;
        _stage.FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Enabled;
        _stage.FocusMode = FocusModeEnum.All;
        _stage.GrabFocus();
        if (Handheld.Is)
        {
            // 收起課程清單，場景移到中間，左右的操作鈕才不會蓋住它，也不會誤觸清單
            _lists.Visible = false;
            _untried = [.. _current.Uses];
            AddChild(_pad = new(_current.Job, false, false, bare: true));
        }
        _stage.Try(_current);
    }

    private void ResetTry()
    {
        if (!_trying || _current == null) return;
        _pad?.ReleaseAll();
        _untried = [.. _current.Uses];
        _stage.Try(_current);
    }

    private void StopTry(bool restoreFocus = true, bool restart = true)
    {
        if (!_trying) return;
        _trying = false;
        _pad?.ReleaseAll();
        if (IsInstanceValid(_pad)) _pad!.QueueFree();
        _pad = null;
        _try.Text = "自己試試";
        Ui.Dress(_try, Ui.Look.Main);
        _reset.Visible = false;
        _lists.Visible = true;
        _box.FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Enabled;
        _stage.FocusMode = FocusModeEnum.None;
        _stage.StopTry(restart);
        if (restoreFocus && IsInstanceValid(_try) && _try.IsInsideTree()) _try.GrabFocus();
    }

    public override void _ExitTree() => StopTry(false, false);

    public override void _Process(double delta)
    {
        _step.Text = _trying ? TryHint() : _stage.Words;
        if (_pad != null)
        {
            _pad.Refresh(_stage.PlayerTrick, _stage.SkillCooling, _stage.Standing);
            var (me, others) = _stage.OnScreen();
            _pad.MakeRoom(me, others);
            // 這一招會用到的鈕依序圈出來，按過就換下一顆
            _untried.RemoveAll(_stage.Holding);
            _pad.Pointed = _untried.Count == 0 ? null : TouchPad.PadOf(_untried[0]);
        }
        foreach (var (what, cap) in _keys)
        {
            bool held = _stage.Holding(what);
            cap.Modulate = new(1, 1, 1, held ? 1 : .7f);
            cap.AddThemeStyleboxOverride("panel", held ? _lit : _unlit);
        }
    }

    private static bool BackFree => PlayerInput.Pad.ActionFor((int)JoyButton.Back) < 0;

    private static string TryHint() => PlayerInput.UsingTouch
        ? "用左右操作鈕試試看，按「回示範」或返回鍵結束"
        : PlayerInput.UsingPad
            ? BackFree
                ? $"自由練習中：用手把操作（B 是技能），按 {PlayerInput.PadName(JoyButton.Back)} 重設，Start 回到示範"
                : "自由練習中：用手把操作（B 是技能），按 Start 回到示範"
            : "自由練習中：用自己的按鍵操作，按 Enter 重設，Esc 回到示範";

    /// <summary>畫面上方排出會用到的按鍵，按到哪個就亮哪個。用的是玩家自己的按鍵設定。</summary>
    private void ShowKeys(Demo demo)
    {
        _row?.QueueFree();
        _keys.Clear();
        foreach (Buttons what in demo.Uses)
        {
            string verb = what switch { Buttons.Left => "往左", Buttons.Right => "往右", Buttons.Down => "往下", Buttons.Jump => "跳", Buttons.Bomb => "放爆竹", Buttons.Skill => "技能", _ => "拋出" };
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
        if (_trying)
        {
            // 練習中 Esc／Start／手機返回鍵只退回示範，不關掉整頁或底下的選單
            if (e.IsActionPressed(PlayerInput.Menu))
            {
                GetViewport().SetInputAsHandled();
                StopTry();
            }
            // Enter 不可自訂給任何對局動作；忽略剛進入練習的同一幀，避免按 Enter 進來順便重設
            else if (e is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.Enter or Key.KpEnter } enter
                && !enter.CtrlPressed && !enter.AltPressed && !enter.MetaPressed && Engine.GetProcessFrames() != _startedFrame)
            {
                GetViewport().SetInputAsHandled();
                ResetTry();
            }
            // 手把 Back 未被自訂且目前沒有好友邀請卡片時用來重設；邀請卡片出現時讓給接受邀請
            else if (e is InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.Back } back && !back.IsEcho() && BackFree && !FriendWatch.Offering)
            {
                GetViewport().SetInputAsHandled();
                ResetTry();
            }
            // 手把 B 在練習中是技能鍵，吃掉事件以免漏給底下的頁面觸發返回
            else if (PlayerInput.IsBack(e))
            {
                GetViewport().SetInputAsHandled();
            }
            return;
        }
        if (!PlayerInput.IsBack(e)) return;
        GetViewport().SetInputAsHandled();
        _close();
    }
}

/// <summary>演示範的小場景，演完從頭再來；按「自己試試」改由玩家即時操作。</summary>
public partial class DemoStage : SubViewportContainer
{
    private const float FlashSeconds = .22f;
    private readonly SubViewport _port = new() { HandleInputLocally = false, GuiDisableInput = true };
    private readonly InputLatch _keys = new();
    private readonly Dictionary<Buttons, float> _flash = [];
    private Demo? _demo;
    private MatchSim _sim = null!;
    private MatchView _view = null!;
    private Puppeteer? _puppeteer;
    private double _accumulator;
    private int _tick;
    private bool _trying;
    private Buttons _held;

    public Trick PlayerTrick => _demo != null ? _sim.Players[0].Trick : Trick.None;

    public float SkillCooling => _demo != null
        ? (float)_sim.Players[0].Motion.SkillCooldown / _sim.Players[0].Profession.Info().CooldownTicks
        : 0;

    public bool Standing => _demo == null || _sim.Players[0].Motion.OnGround;

    /// <summary>自己與其他人在整個畫面上的位置。</summary>
    public (Rect2 Me, IReadOnlyList<Rect2> Others) OnScreen()
    {
        Rect2 Out(Rect2 r) => new(r.Position + GlobalPosition, r.Size);
        return (Out(_view.LocalOnScreen), [.. _view.OnScreen().Select(Out)]);
    }

    public bool Holding(Buttons what)
    {
        if (!_trying) return _demo?.Holding(what, _tick) == true;
        // 拋是上加放，按拋的時候不算按了放，不然教放爆竹的那一圈會被跳過
        bool active = what switch
        {
            PlayerInput.Throw => _held.HasFlag(Buttons.Up) && _held.HasFlag(Buttons.Bomb),
            Buttons.Bomb => _held.HasFlag(Buttons.Bomb) && !_held.HasFlag(Buttons.Up),
            _ => _held.HasFlag(what),
        };
        return active || _flash.GetValueOrDefault(what) > 0;
    }

    public string Words => _demo?.Words.Last(w => w.From <= _tick).Text ?? "";

    public override void _Ready()
    {
        (Stretch, MouseFilter) = (true, MouseFilterEnum.Ignore);
        AddChild(_port);
    }

    public void Open(Demo demo) => Begin(demo, false);

    public void Try(Demo demo)
    {
        _keys.Forget();
        _keys.Clear();
        Begin(demo, true);
    }

    public void StopTry(bool restart = true)
    {
        _trying = false;
        _keys.Forget();
        _keys.Clear();
        _held = Buttons.None;
        _flash.Clear();
        if (restart && _demo != null) Begin(_demo, false);
    }

    private void Begin(Demo demo, bool trying)
    {
        if (_demo != null && IsInstanceValid(_view)) _view.QueueFree();
        (_demo, _trying, _tick, _accumulator, _held) = (demo, trying, 0, 0, Buttons.None);
        _flash.Clear();
        _sim = demo.Begin();
        _puppeteer = trying ? new Puppeteer(new NavGraph(_sim.Map), 3) : null;
        _port.AddChild(_view = new() { Showcase = true, Fixed = trying ? null : Frame(demo) });
        _view.Setup(_sim.Map, MatchSnapshot.Capture(_sim, 0), 0, trying ? Audio.Instance : null);
    }

    /// <summary>剛好裝下整段動作的鏡頭。倍率一次跳半倍，像素才不會大小不一；自己試試時會到處跑，所以維持看整張場地。</summary>
    private (Vector2, float) Frame(Demo demo)
    {
        if (_frames.TryGetValue(demo, out var known)) return known;
        var (min, max) = demo.Area();
        // 腳下的地面也露出來
        float floor = _sim.Map.PixelHeight;
        Vector2 size = CustomMinimumSize;
        float zoom = Mathf.Clamp(Mathf.Floor(Mathf.Min(size.X / (max.X - min.X), size.Y / (floor - min.Y)) * 2) / 2, 2, 3);
        return _frames[demo] = (new((min.X + max.X) / 2, floor - size.Y / zoom / 2), zoom);
    }

    private readonly Dictionary<Demo, (Vector2, float)> _frames = [];

    public override void _Process(double delta)
    {
        if (_demo == null) return;
        float step = Mathf.Min((float)delta, .1f);
        if (_trying)
        {
            _keys.Poll(false);
            foreach (Buttons k in _flash.Keys.ToArray()) _flash[k] = Mathf.Max(0, _flash[k] - step);
        }
        for (_accumulator += step; _accumulator >= MatchConfig.Dt; _accumulator -= MatchConfig.Dt)
        {
            if (_trying)
            {
                if (_sim.Phase == MatchPhase.Finished) { Begin(_demo, true); return; }
                Buttons input = _keys.Next();
                _held = input;
                Flash(input);
                _demo.Step(_sim, _tick++, input, _puppeteer);
            }
            else
            {
                if (_tick >= _demo.Length) { Begin(_demo, false); return; }
                _demo.Step(_sim, _tick++);
            }
            _view.Advance(MatchSnapshot.Capture(_sim, 0), _sim.Events);
        }
        _view.Render((float)(_accumulator / MatchConfig.Dt), step);
    }

    private void Flash(Buttons input)
    {
        if (input == Buttons.None) return;
        if (input.HasFlag(Buttons.Up) && input.HasFlag(Buttons.Bomb)) _flash[PlayerInput.Throw] = FlashSeconds;
        foreach (Buttons b in (Buttons[])[Buttons.Left, Buttons.Right, Buttons.Down, Buttons.Jump, Buttons.Bomb, Buttons.Skill])
            if (input.HasFlag(b) && !(b == Buttons.Bomb && input.HasFlag(Buttons.Up))) _flash[b] = FlashSeconds;
    }
}
