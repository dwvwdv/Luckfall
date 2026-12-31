using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>在大廳等朋友時和電腦打著玩，蓋在大廳上面。用的是房間下一局的場地與玩法，成績都不記；真的開局時跟著大廳一起收掉。</summary>
/// <param name="news">大廳現在的狀況，一直寫在畫面底下。</param>
public partial class Practice(ArenaMap map, Twist chosen, Settings settings, Func<string> news) : Control
{
    private const int Players = 4;
    private readonly SubViewport _port = new() { HandleInputLocally = false, GuiDisableInput = true };
    private readonly InputLatch _keys = new();
    private Action _close = null!;
    private LocalMatch _match = null!;
    private MatchView _view = null!;
    private Hud _hud = null!;
    private double _accumulator;

    /// <summary>「每局不同」還不知道下一局抽到哪種，先用一般的練。</summary>
    private readonly Twist twist = chosen == Twist.Rotate ? Twist.None : chosen;

    public Practice() : this(Maps.Courtyard, Twist.None, new(), () => "") { }

    public override void _Ready()
    {
        _close = Ui.Cover(this);
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        // 自己拿著焦點，按跳躍時才不會按到底下大廳的按鈕
        FocusMode = FocusModeEnum.All;
        GrabFocus();
        _keys.Forget();
        // 裝著對局的框不能自己拿焦點，它會把選單鍵吃掉
        var frame = new SubViewportContainer { Stretch = true, MouseFilter = MouseFilterEnum.Ignore };
        frame.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(frame);
        frame.AddChild(_port);
        // 夜黑風高在有月夜的場地一律是月夜，和正式開打時一樣（見 Main.OpenMatchView）
        if (twist == Twist.Night && Skies.Of(map).Contains(Weather.Night)) Skies.Today = Weather.Night;
        Audio.Instance?.Battle(Art.ThemeOf(map), Skies.On(map));
        Open();
    }

    private void Open()
    {
        _view?.QueueFree();
        _hud?.QueueFree();
        _match = new(map, Players, settings.Profession, BotLevel.Easy, (ulong)Random.Shared.NextInt64(), false, twist.Apply(new()));
        MatchSnapshot first = _match.Current!;
        // 大廳可能是分隊的配色，練習時各打各的
        Palette.Assign([.. first.Players.Select(p => p.Team)], [.. first.Players.Select(p => p.Id == _match.LocalId ? settings.Dye : 0)], [.. first.Players.Select(p => p.Id == _match.LocalId ? Career.Suits(settings) : 0)]);
        _hud = new() { Twist = twist, Settings = settings, News = news };
        _view = new()
        {
            Playing = true,
            Sight = twist.Sight(),
            Teaching = () => _hud.Teaching,
            TitleOf = id => id == _match.LocalId ? settings.Title : "",
            PalOf = id => id == _match.LocalId ? settings.Pal : Pals.OfBot(_match.Current!.Players[id].Name),
        };
        _port.AddChild(_view);
        _view.Setup(map, first, _match.LocalId, Audio.Instance);
        _port.AddChild(_hud);
        _hud.ResumeRequested += Leave;
        _hud.Setup(map, first, _match.LocalId);
        if (!settings.TutorialDone) _hud.StartCoach(first.Players[_match.LocalId].Profession);
    }

    public override void _Process(double delta)
    {
        _keys.Poll(false);
        if (PlayerInput.Shouted() is { } line) _match.Say(line);
        _accumulator += Math.Min(delta, .25);
        while (_accumulator >= MatchConfig.Dt)
        {
            _accumulator -= MatchConfig.Dt;
            Buttons input = _keys.Next();
            _match.Step(input);
            MatchSnapshot now = _match.Current!;
            // 打完直接再來一局，不必結算
            if (now.Phase == MatchPhase.Finished) { Open(); break; }
            _view.Advance(now, _match.Events);
            _view.Say(_match.Said);
            if (_view.Praise is { } praise) _hud.Praise(praise);
            if (_view.Scored) _hud.Cheer();
            _hud.Refresh(now);
            _hud.AdvanceCoach(input, now);
        }
        _view.Render((float)(_accumulator / MatchConfig.Dt), (float)delta);
        _hud.MakeRoom(_view.LocalOnScreen, _view.OnScreen());
        _view.Plates = _hud.Plates;
    }

    /// <summary>在畫面中央喊一聲，例如有人進房了。</summary>
    public void Shout(string text)
    {
        _hud.Praise(text);
        Audio.Instance?.Play(Audio.Sound.Drum);
    }

    // 手把的 B 在這裡是技能，所以只認選單鍵
    public override void _UnhandledInput(InputEvent e)
    {
        if (!e.IsActionPressed(PlayerInput.Menu)) return;
        GetViewport().SetInputAsHandled();
        Leave();
    }

    private void Leave()
    {
        Audio.Instance?.Home();
        _close();
    }

    public override void _Input(InputEvent e)
    {
        if (e is InputEventScreenTouch or InputEventScreenDrag) _hud.Feed(e);
    }
}
