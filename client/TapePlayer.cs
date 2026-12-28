using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>從頭重看打過的一局：下面一排可以暫停、快轉、拉到任何時間，也能換人看。</summary>
public partial class TapePlayer(MatchTape tape) : Panel
{
    private const int Skip = 10 * MatchConfig.TickRate;
    /// <summary>跳到精彩處時，先讓人看到前面幾格是怎麼來的。</summary>
    private const int Lead = 2 * MatchConfig.TickRate;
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
    private Label _clock = null!;
    private Button _play = null!, _speed = null!, _who = null!, _wide = null!, _best = null!;
    private MatchView _view = null!;
    private Hud _hud = null!;
    private int _at, _watched, _pace;
    private bool _paused, _whole, _following;
    /// <summary>只看精彩：正在看的人炸中別人或被炸的前後，中間沒事的跳過。</summary>
    private bool _reel;
    /// <summary>正在看的人炸中別人或被炸的每一格。</summary>
    private int[] _hits = [];
    private double _accumulator;
    /// <summary>正在拖進度，放慢重建畫面的次數；沒有要跳時是 -1。</summary>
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
        var frame = new SubViewportContainer { Stretch = true, SizeFlagsVertical = SizeFlags.ExpandFill };
        // 點畫面就暫停或繼續
        frame.GuiInput += e => { if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) Toggle(); };
        frame.AddChild(_port);
        box.AddChild(frame);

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
        _play = Key("", Toggle, 104);
        _speed = Key("", () => _pace = (_pace + 1) % Speeds.Length, 104);
        _who = Key("", () => Follow(1), 236);
        _best = Key("", () =>
        {
            _reel = !_reel;
            if (_reel && AtEnd) Jump(0);
        }, 104);
        _wide = Key("", () => _whole = _view.Whole = !_whole, 104);
        HBoxContainer row = Ui.Row(_play, Key("退 10 秒", () => Jump(_at - Skip), 136), Key("進 10 秒", () => Jump(_at + Skip), 136), Key("下一炸", NextBlast, 120), _best, _speed, _who, _wide, Key("離開", () => Closed?.Invoke(), 104));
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

    private static Button Key(string text, Action pressed, int width)
    {
        Button b = Ui.Small(text, pressed);
        b.CustomMinimumSize = new(width, 0);
        return b;
    }

    /// <summary>從現在這一格重新擺好畫面。特效與鏡頭都跟著時間走，跳到別處或換人看時整個重來最單純。</summary>
    private void Open()
    {
        _view?.QueueFree();
        _hud?.QueueFree();
        MatchTape.Frame now = tape.Frames[_at];
        PlayerCard[] cards = now.Cards;
        Palette.Assign([.. cards.Select(c => c.Team)], [.. cards.Select(c => c.Dye)]);
        _view = new() { Watching = true, Teaching = () => true, Whole = _whole, TitleOf = id => Titles.Worn[cards[id].Title], PalOf = id => cards[id].Pal };
        _port.AddChild(_view);
        _view.Setup(_map, now.State, _watched, Audio.Instance);
        _hud = new() { Watching = true, Rewatching = true, Twist = tape.Info.Twist, PalOf = id => cards[id].Pal };
        _port.AddChild(_hud);
        _hud.Setup(_map, Cooled(_at), _watched);
        _accumulator = 0;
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
        if (AtEnd) Jump(0);
        else _paused = !_paused;
    }

    private void Jump(int to)
    {
        _at = Math.Clamp(to, 0, tape.Frames.Count - 1);
        if (AtEnd) _at = Math.Max(0, _at - 1);
        _paused = false;
        Open();
    }

    /// <summary>看精彩時，離下一次還久就直接跳過去；沒有下一次就到結尾。</summary>
    private void SkipDull()
    {
        const int after = MatchConfig.TickRate;
        int next = _hits.FirstOrDefault(h => h >= _at - after, tape.Frames.Count - 1);
        if (next - _at > Lead) Jump(next - Lead);
    }

    private void FindHits()
    {
        _hits = [.. Enumerable.Range(0, tape.Frames.Count).Where(i => tape.Frames[i].Events.Any(Mine))];
        _marks.QueueRedraw();
    }

    private bool Mine(GameEvent e) => e.Kind == EventKind.PlayerHit && (e.PlayerId == _watched || e.OtherId == _watched);

    private void DrawMarks()
    {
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

    private void Follow(int by)
    {
        _watched = (_watched + by + tape.Info.Cards.Length) % tape.Info.Cards.Length;
        FindHits();
        Open();
    }

    /// <summary>跳到正在看的人下一次炸中別人之前；後面沒有了就從頭找。</summary>
    private void NextBlast()
    {
        bool Hits(int i) => tape.Frames[i].Events.Any(e => e.Kind == EventKind.PlayerHit && e.OtherId == _watched && e.PlayerId != _watched);
        int from = _at + Lead + 1;
        int found = Enumerable.Range(from, Math.Max(0, tape.Frames.Count - from)).FirstOrDefault(Hits, -1);
        if (found < 0) found = Enumerable.Range(0, tape.Frames.Count).FirstOrDefault(Hits, -1);
        if (found >= 0) Jump(found - Lead);
    }

    public override void _Process(double delta)
    {
        if (_seek >= 0)
        {
            bool paused = _paused;
            Jump(_seek);
            (_seek, _paused) = (-1, paused);
        }
        if (!_paused && !AtEnd) _accumulator += Math.Min(delta, .25) * Speeds[_pace].Rate;
        while (_accumulator >= MatchConfig.Dt && !AtEnd)
        {
            _accumulator -= MatchConfig.Dt;
            var (now, events, said, _) = tape.Frames[++_at];
            _view.Advance(now, events);
            _view.Say(said);
            if (_view.Praise is { } praise) _hud.Praise(praise, _view.PraiseColor);
            _hud.Refresh(Cooled(_at));
        }
        if (_reel && !_paused && !AtEnd) SkipDull();
        var (left, right) = Handheld.SafeSides(GetViewport());
        (_left.CustomMinimumSize, _right.CustomMinimumSize) = (new(left, 0), new(right, 0));
        bool still = _paused || AtEnd;
        _view.Render(AtEnd ? 1 : (float)(_accumulator / MatchConfig.Dt), still ? 0 : (float)delta);
        _hud.MakeRoom(_view.LocalOnScreen, _view.OnScreen());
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
        if (!PlayerInput.IsBack(e)) return;
        GetViewport().SetInputAsHandled();
        Closed?.Invoke();
    }
}
