using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>從頭重看打過的一局：下面一排可以暫停、快轉、拉到任何時間，也能換人看。</summary>
public partial class TapePlayer(MatchTape tape) : Panel
{
    private const int Skip = 10 * MatchConfig.TickRate;
    /// <summary>跳到精彩處時，先讓人看到前面幾格是怎麼來的。</summary>
    private const int Lead = 2 * MatchConfig.TickRate;
    /// <summary>按住單格後退鍵時，每次重建畫面的最短間隔，免得連續重建卡住畫面。</summary>
    private const double BackRepeatInterval = .08;
    private const float ToastSeconds = 1.8f, ToastFade = .4f;
    private static readonly (string Name, double Rate)[] Speeds = [("1 倍", 1), ("2 倍", 2), ("4 倍", 4), ("半速", .5)];

    /// <summary>手指拉的要高一點才按得準；刻度仍畫在中間這麼高的範圍。</summary>
    private static readonly int BarHeight = Handheld.Is ? 48 : MarksHeight;
    private const int MarksHeight = 24;
    /// <summary>進度條兩端讓開瀏海。</summary>
    private readonly Control _left = new(), _right = new();

    private readonly SubViewport _port = new() { HandleInputLocally = false, GuiDisableInput = true };
    private readonly HSlider _bar = new() { MinValue = 0, FocusMode = FocusModeEnum.None, CustomMinimumSize = new(0, BarHeight), SizeFlagsHorizontal = SizeFlags.ExpandFill };
    /// <summary>進度條上的刻度：正在看的人什麼時候炸中別人、什麼時候被炸。</summary>
    private readonly Control _marks = new() { MouseFilter = MouseFilterEnum.Ignore };
    private Label _clock = null!, _toastText = null!;
    private PanelContainer _toast = null!;
    private Button _play = null!, _speed = null!, _who = null!, _wide = null!, _best = null!;
    private MatchView _view = null!;
    private Hud _hud = null!;
    private int _at, _watched, _pace;
    private bool _paused, _whole, _following, _snapped;
    /// <summary>只看精彩：正在看的人炸中別人或被炸的前後，中間沒事的跳過。</summary>
    private bool _reel;
    /// <summary>自己跳過去之後，看精彩要等到這一格才又開始跳過安靜的地方。</summary>
    private int _freeUntil = -1;
    /// <summary>正在看的人炸中別人或被炸的每一格。</summary>
    private int[] _hits = [];
    /// <summary>正在看的人炸中別人的每一格（不含炸到自己），供「下一炸／上一炸」使用。</summary>
    private int[] _blasts = [];
    private double _accumulator, _backCooldown;
    private float _toastLeft;
    /// <summary>正在拖進度或單格後退，放慢重建畫面的次數；沒有要跳時是 -1。</summary>
    private int _seek = -1;

    /// <summary>看完了，要離開。</summary>
    public event Action? Closed;

    public TapePlayer() : this(null!) { }

    private bool AtEnd => _at >= tape.Frames.Count - 1;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _watched = tape.Info.LocalId;
        Skies.Today = tape.Sky;
        var box = new VBoxContainer();
        box.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        box.AddThemeConstantOverride("separation", 0);
        AddChild(box);
        var stage = new Control { SizeFlagsVertical = SizeFlags.ExpandFill };
        var frame = new SubViewportContainer { Stretch = true };
        frame.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        // 點畫面就暫停或繼續
        frame.GuiInput += e => { if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) Toggle(); };
        frame.AddChild(_port);
        stage.AddChild(frame);
        _toastText = Ui.Centered("", 24, Palette.Paper);
        _toast = Ui.Plate(_toastText, "plate_dark", 10);
        _toast.MouseFilter = MouseFilterEnum.Ignore;
        _toast.Visible = false;
        var toastWrap = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore, GrowVertical = GrowDirection.Begin };
        toastWrap.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomWide, LayoutPresetMode.Minsize, 16);
        toastWrap.AddChild(_toast);
        stage.AddChild(toastWrap);
        box.AddChild(stage);

        var foot = new VBoxContainer();
        foot.AddThemeConstantOverride("separation", 4);
        _bar.MaxValue = tape.Frames.Count - 1;
        _bar.ValueChanged += v => { if (!_following) _seek = (int)v; };
        _clock = Ui.Text("", 24, Palette.Ink);
        _clock.CustomMinimumSize = new(64, 0);
        // 進度條離底下的按鈕很近，按在上面不能被當成按偏
        _bar.AddToGroup(TapHelp.Keep);
        _marks.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        (_marks.OffsetTop, _marks.OffsetBottom) = ((BarHeight - MarksHeight) / 2, (MarksHeight - BarHeight) / 2);
        _marks.Draw += DrawMarks;
        _bar.AddChild(_marks);
        HBoxContainer line = Ui.Row(_left, _clock, _bar, Ui.Text("上：炸中", 24, Palette.Cinnabar), Ui.Text("下：被炸", 24, Palette.InkSoft), _right);
        foot.AddChild(line);
        _play = Key("", Toggle, 104, "暫停／播放（P／手把 Start）　單格步進：, / .");
        Button back = Key("退 10 秒", () => Jump(_at - Skip), 136, "退 10 秒（[）");
        Button ahead = Key("進 10 秒", () => Jump(_at + Skip), 136, "進 10 秒（]）");
        Button blast = Key("下一炸", () => JumpBlast(1), 120, "下一炸（N／手把 Y）　上一炸（Shift+N）");
        _best = Key("", ToggleReel, 104, "只看精彩／看全部（R）");
        _speed = Key("", CycleSpeed, 104, "切換倍速（S／手把 X）");
        _who = Key("", () => Follow(1), 236, "換人看（Q／E／手把 LB／RB）");
        _who.Disabled = Watchable().Length < 2;
        _wide = Key("", ToggleWhole, 104, "全景／拉近（V／手把 Back）");
        Button leave = Key("離開", () => Closed?.Invoke(), 104, "離開（Esc／手把 B）");
        HBoxContainer row = Ui.Row(_play, back, ahead, blast, _best, _speed, _who, _wide, leave);
        row.AddThemeConstantOverride("separation", 8);
        foot.AddChild(row);
        box.AddChild(Ui.Plate(foot, "plate", 10));
        FindHits();
        Open();
        Label();
        _play.GrabFocus();
        // 換到這一頁時會先換回選單的配樂
        Callable.From(() => Audio.Instance?.Battle(Art.ThemeOf(_map), Skies.On(_map))).CallDeferred();
    }

    /// <summary>錄影的人每一格的技能冷卻。<see cref="Cooled"/> 會改寫快照裡的那一格，所以先抄下來。</summary>
    private readonly int[] _own = [.. tape?.Frames.Select(f => f.State.SkillCooldown) ?? []];
    private readonly ArenaMap _map = tape?.Info.BuildMap() ?? Maps.Courtyard;

    private static Button Key(string text, Action pressed, int width, string tip)
    {
        Button b = Ui.Small(text, pressed);
        b.CustomMinimumSize = new(width, 0);
        if (!Handheld.Is) b.TooltipText = tip;
        return b;
    }

    /// <summary>從現在這一格重新擺好畫面。特效與鏡頭都跟著時間走，跳到別處或換人看時整個重來最單純。</summary>
    private void Open()
    {
        _view?.QueueFree();
        _hud?.QueueFree();
        MatchTape.Frame now = tape.Frames[_at];
        PlayerCard[] cards = now.Cards;
        Palette.Assign([.. cards.Select(c => c.Team)], [.. cards.Select(c => c.Dye)], cards.Select(c => c.Suits));
        _view = new() { Watching = true, Sight = tape.Info.Twist.Sight(), Teaching = () => true, Whole = _whole, TitleOf = id => Titles.Worn[cards[id].Title], PalOf = id => cards[id].Pal };
        _port.AddChild(_view);
        _view.Setup(_map, now.State, _watched, Audio.Instance);
        _hud = new() { Watching = true, Rewatching = true, Twist = tape.Info.Twist, PalOf = id => cards[id].Pal };
        _port.AddChild(_hud);
        _hud.Setup(_map, Cooled(_at), _watched);
        (_accumulator, _snapped) = (0, false);
        _view.Render(1, 0);
    }

    /// <summary>快照裡只有錄影的人的技能冷卻，看別人時從他上次使出的時間推算。</summary>
    private MatchSnapshot Cooled(int at)
    {
        MatchSnapshot now = tape.Frames[at].State;
        now.SkillCooldown = _watched == tape.Info.LocalId ? _own[at] : Since(at);
        return now;
    }

    private int Since(int at)
    {
        int cooldown = tape.Frames[at].State.Players[_watched].Profession.Info().CooldownTicks;
        for (int i = 0; i < cooldown && i <= at; i++)
            if (tape.Frames[at - i].Events.Any(e => e.Kind == EventKind.SkillUsed && e.PlayerId == _watched)) return cooldown - i;
        return 0;
    }

    private void Toggle()
    {
        if (_seek >= 0) FlushSeek();
        if (AtEnd) Jump(0, byHand: false);
        else
        {
            _paused = !_paused;
            // 單格前進後畫面已停在新的一格，恢復播放時直接進到下一格，才不會先往回閃半格
            if (!_paused && _snapped) (_accumulator, _snapped) = (MatchConfig.Dt, false);
        }
    }

    private void CycleSpeed() => _pace = (_pace + 1) % Speeds.Length;

    private void ToggleReel()
    {
        _reel = !_reel;
        if (_reel && AtEnd) Jump(0, byHand: false);
    }

    private void ToggleWhole() => _whole = _view.Whole = !_whole;

    /// <param name="byHand">自己拖進度條或按跳轉時，看精彩也先照常播到下一次炸中，否則一跳到安靜的地方又馬上被跳走。</param>
    private void Jump(int to, bool pause = false, bool byHand = true)
    {
        _seek = -1;
        _at = Math.Clamp(to, 0, tape.Frames.Count - 1);
        _freeUntil = byHand ? _hits.FirstOrDefault(h => h >= _at, int.MaxValue) : -1;
        if (!pause && AtEnd) _at = Math.Max(0, _at - 1);
        _paused = pause;
        HideToast();
        Open();
    }

    private void FlushSeek()
    {
        int to = _seek;
        _seek = -1;
        Jump(to, _paused);
    }

    /// <summary>往後退一格並維持暫停；重建場景集中在 <see cref="_Process"/> 執行，按住不放時限制頻率。</summary>
    private void StepBack(bool repeat)
    {
        _paused = true;
        if (repeat && _backCooldown > 0) return;
        int from = _seek >= 0 ? _seek : _at;
        int to = MatchTape.Step(from, tape.Frames.Count, -1);
        if (to == from) return;
        _seek = to;
        _backCooldown = BackRepeatInterval;
    }

    /// <summary>往前進一格並維持暫停；直接推進模擬快照與畫面，不重建場景。</summary>
    private void StepForward()
    {
        if (_seek >= 0) FlushSeek();
        _paused = true;
        int to = MatchTape.Step(_at, tape.Frames.Count, 1);
        if (to == _at) return;
        AdvanceOne();
        (_accumulator, _snapped) = (0, true);
        _view.Render(1, (float)MatchConfig.Dt);
        Label();
    }

    private void AdvanceOne()
    {
        var (now, events, said, cards) = tape.Frames[++_at];
        Palette.Dress(cards.Select(c => c.Suits));
        _view.Advance(now, events);
        _view.Say(said);
        if (_view.Praise is { } praise) _hud.Praise(praise, _view.PraiseColor);
        _hud.Refresh(Cooled(_at));
    }

    /// <summary>看精彩時，離下一次還久就直接跳過去；沒有下一次就到結尾。</summary>
    private void SkipDull()
    {
        const int after = MatchConfig.TickRate;
        int next = _hits.FirstOrDefault(h => h >= _at - after, tape.Frames.Count - 1);
        if (_at < _freeUntil) return;
        if (next - _at > Lead) Jump(next - Lead, byHand: false);
    }

    private void FindHits()
    {
        _hits = [.. Enumerable.Range(0, tape.Frames.Count).Where(i => tape.Frames[i].Events.Any(Mine))];
        _blasts = tape.BlastsOf(_watched);
        _marks.QueueRedraw();
    }

    private bool Mine(GameEvent e) => e.Kind == EventKind.PlayerHit && (e.PlayerId == _watched || e.OtherId == _watched);

    private void DrawMarks()
    {
        if (_bar.MaxValue <= 0) return;
        const int thick = 3, tall = 8;
        // 進度條的握把不會超出兩端，刻度要對準握把的中心
        float grip = _bar.GetThemeIcon("grabber").GetWidth(), span = _marks.Size.X - grip;
        foreach (int i in _hits)
            foreach (GameEvent e in tape.Frames[i].Events.Where(Mine))
            {
                bool taken = e.PlayerId == _watched;
                float x = Mathf.Round(grip / 2 + span * i / (float)_bar.MaxValue - thick / 2f);
                _marks.DrawRect(new(x, taken ? _marks.Size.Y - tall : 0, thick, tall), taken ? Palette.InkSoft : Palette.Cinnabar);
            }
    }

    /// <summary>可以換過去看的人。夜黑風高的錄影只記下錄影的人看得到的，換成看不到的人只會對著一片黑，所以只能換到隊友。</summary>
    private int[] Watchable()
    {
        PlayerCard[] cards = tape.Info.Cards;
        int me = tape.Info.LocalId;
        if (tape.Info.Twist.Sight() <= 0) return [.. Enumerable.Range(0, cards.Length)];
        return [.. Enumerable.Range(0, cards.Length).Where(i => i == me || cards[me].Team != Teams.None && cards[i].Team == cards[me].Team)];
    }

    private void Follow(int by)
    {
        int[] who = Watchable();
        if (who.Length < 2) return;
        _seek = -1;
        int at = Math.Max(0, Array.IndexOf(who, _watched));
        _watched = who[((at + by) % who.Length + who.Length) % who.Length];
        HideToast();
        FindHits();
        Open();
    }

    /// <summary>跳到正在看的人下一次或上一次炸中別人之前；完全沒炸中過時提示玩家。</summary>
    private void JumpBlast(int dir)
    {
        int at = _seek >= 0 ? _seek : _at;
        int to = dir > 0 ? MatchTape.NextBlast(_blasts, at, Lead) : MatchTape.PrevBlast(_blasts, at, Lead);
        if (to >= 0) Jump(to);
        else ShowToast("本局沒有炸中別人");
    }

    private void ShowToast(string text)
    {
        _toastText.Text = text;
        _toast.ResetSize();
        _toast.Modulate = Colors.White;
        _toast.Visible = true;
        _toastLeft = ToastSeconds;
    }

    private void HideToast()
    {
        _toastLeft = 0;
        _toast.Visible = false;
    }

    public override void _Process(double delta)
    {
        if (_backCooldown > 0) _backCooldown = Math.Max(0, _backCooldown - delta);
        if (_seek >= 0) FlushSeek();
        if (!_paused && !AtEnd)
        {
            _accumulator += Math.Min(delta, .25) * Speeds[_pace].Rate;
            while (_accumulator >= MatchConfig.Dt && !AtEnd)
            {
                _accumulator -= MatchConfig.Dt;
                AdvanceOne();
            }
        }
        if (_reel && !_paused && !AtEnd) SkipDull();
        if (_toastLeft > 0)
        {
            _toastLeft = Mathf.Max(0, _toastLeft - (float)delta);
            _toast.Modulate = new(1, 1, 1, Mathf.Min(1, _toastLeft / ToastFade));
            if (_toastLeft <= 0) _toast.Visible = false;
        }
        var (left, right) = Handheld.SafeSides(GetViewport());
        (_left.CustomMinimumSize, _right.CustomMinimumSize) = (new(left, 0), new(right, 0));
        bool still = _paused || AtEnd;
        float alpha = AtEnd || (_paused && _snapped) ? 1 : (float)(_accumulator / MatchConfig.Dt);
        _view.Render(alpha, still ? 0 : (float)delta);
        _hud.MakeRoom(_view.LocalOnScreen, _view.OnScreen());
        _view.Plates = _hud.Plates;
        Label();
    }

    private void Label()
    {
        _following = true;
        _bar.Value = _at;
        _following = false;
        int left = (tape.Frames[_at].State.TicksLeft + MatchConfig.TickRate - 1) / MatchConfig.TickRate;
        _clock.Text = $"{left / 60}:{left % 60:00}";
        _play.Text = AtEnd ? "重看" : _paused ? "播放" : "暫停";
        _speed.Text = Speeds[_pace].Name;
        _who.Text = $"看：{tape.Frames[_at].State.Players[_watched].Name}";
        _best.Text = _reel ? "全部" : "精彩";
        _wide.Text = _whole ? "拉近" : "全景";
    }

    public override void _UnhandledInput(InputEvent e)
    {
        // 手把 Start 在 PlayerInput.Menu 裡，要先於 IsBack 處理，改作暫停／播放；B 維持離開
        if (e is InputEventJoypadButton { Pressed: true } pad)
        {
            if (pad.IsEcho()) return;
            switch (pad.ButtonIndex)
            {
                case JoyButton.Start: Toggle(); break;
                case JoyButton.LeftShoulder: Follow(-1); break;
                case JoyButton.RightShoulder: Follow(1); break;
                case JoyButton.Y: JumpBlast(1); break;
                case JoyButton.X: CycleSpeed(); break;
                case JoyButton.Back: ToggleWhole(); break;
                case JoyButton.B: Closed?.Invoke(); break;
                default: return;
            }
            GetViewport().SetInputAsHandled();
            return;
        }
        if (PlayerInput.IsBack(e))
        {
            GetViewport().SetInputAsHandled();
            Closed?.Invoke();
            return;
        }
        if (e is not InputEventKey { Pressed: true } key || key.CtrlPressed || key.AltPressed || key.MetaPressed) return;
        if (key.PhysicalKeycode == Godot.Key.Comma)
        {
            StepBack(key.IsEcho());
            GetViewport().SetInputAsHandled();
            return;
        }
        if (key.PhysicalKeycode == Godot.Key.Period)
        {
            StepForward();
            GetViewport().SetInputAsHandled();
            return;
        }
        if (key.IsEcho()) return;
        switch (key.PhysicalKeycode)
        {
            case Godot.Key.P: Toggle(); break;
            case Godot.Key.Q: Follow(-1); break;
            case Godot.Key.E: Follow(1); break;
            case Godot.Key.Bracketleft: Jump(_at - Skip); break;
            case Godot.Key.Bracketright: Jump(_at + Skip); break;
            case Godot.Key.N: JumpBlast(key.ShiftPressed ? -1 : 1); break;
            case Godot.Key.S: CycleSpeed(); break;
            case Godot.Key.R: ToggleReel(); break;
            case Godot.Key.V: ToggleWhole(); break;
            default: return;
        }
        GetViewport().SetInputAsHandled();
    }
}
