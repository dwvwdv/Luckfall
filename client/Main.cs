using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

public partial class Main : Node
{
    private const int LocalId = 0;
    private Control? _menu;
    private LocalMatch? _match;
    private MatchView? _view;
    private Hud? _hud;
    private int _playerCount = 8;
    private double _accumulator;
    private Buttons _latched;
    private bool _paused, _finished;
    private DevOptions _dev = null!;

    public override void _Ready()
    {
        RenderingServer.SetDefaultClearColor(Palette.Ink);
        PlayerInput.Register();
        _dev = DevOptions.Parse(OS.GetCmdlineUserArgs());
        if (_dev.Demo) StartMatch(); else ShowMenu();
    }

    private void ShowMenu()
    {
        EndMatch();
        _menu = new Panel();
        _menu.AddThemeStyleboxOverride("panel", Ui.Box(Palette.Paper, 0));
        _menu.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        var center = new CenterContainer();
        center.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 18);
        box.AddChild(Ui.Centered("奪運", 144, Palette.Cinnabar));
        box.AddChild(Ui.Centered("LUCKFALL", 36, Palette.Ink));
        box.AddChild(Ui.Centered("沒有死亡，只有誰的運氣更好。八分鐘後，氣運最多的人贏。", 24, Palette.InkSoft));
        Button count = null!;
        count = Ui.Button("", () => { _playerCount = _playerCount == 8 ? 4 : _playerCount + 1; count.Text = CountText(); });
        count.Text = CountText();
        Button start = Ui.Button("單機對戰", StartMatch);
        box.AddChild(start);
        box.AddChild(count);
        box.AddChild(Ui.Button("離開", () => GetTree().Quit()));
        center.AddChild(box);
        _menu.AddChild(center);
        AddChild(_menu);
        start.GrabFocus();
        string CountText() => $"人數：{_playerCount}（1 人 + {_playerCount - 1} 電腦）";
    }

    private void StartMatch()
    {
        _menu?.QueueFree();
        _menu = null;
        EndMatch();
        _match = new(Maps.Courtyard, _playerCount, _dev.Seed ?? (ulong)Random.Shared.NextInt64(), _dev.Demo);
        _view = new();
        AddChild(_view);
        _view.Setup(_match.Map, _match.Current, LocalId);
        _hud = new();
        AddChild(_hud);
        _hud.Setup(_match.Current, LocalId);
        _hud.RestartRequested += StartMatch;
        _hud.MenuRequested += ShowMenu;
        _hud.ResumeRequested += TogglePause;
    }

    private void EndMatch()
    {
        _view?.QueueFree();
        _hud?.QueueFree();
        (_view, _hud, _match) = (null, null, null);
        (_paused, _finished, _accumulator, _latched) = (false, false, 0, Buttons.None);
    }

    private void TogglePause()
    {
        if (_match == null || _finished) return;
        _paused = !_paused;
        if (_paused) _hud!.ShowPause(); else _hud!.CloseOverlay();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e.IsActionPressed("ui_cancel")) TogglePause();
    }

    public override void _Process(double delta)
    {
        if (_match == null || _view == null || _hud == null || _paused) return;
        // 記住兩個 tick 之間按過又放開的鍵，快速點按才不會漏掉
        Buttons held = PlayerInput.Held();
        _latched |= held;
        _accumulator += Math.Min(delta, .25) * _dev.Speed;
        while (_accumulator >= MatchConfig.Dt && !_finished)
        {
            _accumulator -= MatchConfig.Dt;
            _match.Step(_latched);
            _latched = held;
            _view.Advance(_match.Current, _match.Events);
            _hud.Refresh(_match.Current);
            if (_match.Current.Phase == MatchPhase.Finished) { _finished = true; _hud.ShowResult(_match.Current); }
            if (_dev.OnTick(this, _match.Current.Tick, _finished)) break;
        }
        _view.Render(_finished ? 1 : (float)(_accumulator / MatchConfig.Dt), (float)delta);
    }
}
