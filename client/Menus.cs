using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>主選單與連線大廳。</summary>
public partial class MainMenu(Settings settings, string? notice) : Panel
{
    public event Action? SoloRequested, HostRequested, JoinRequested;

    public MainMenu() : this(new(), null) { }

    public override void _Ready()
    {
        VBoxContainer box = Ui.Screen(this);
        box.AddChild(Ui.Centered("奪運", 120, Palette.Cinnabar));
        box.AddChild(Ui.Centered("沒有死亡，只有誰的運氣更好。八分鐘後，氣運最多的人贏。", 24, Palette.InkSoft));
        if (notice != null) box.AddChild(Ui.Centered(notice, 24, Palette.Cinnabar));

        Button solo = Ui.Button("單機對戰", () => Go(SoloRequested));
        Button count = null!;
        count = Ui.Button("", () =>
        {
            settings.PlayerCount = settings.PlayerCount == MatchSim.MaxPlayers ? MatchSim.MinPlayers : settings.PlayerCount + 1;
            count.Text = CountText();
        });
        count.Text = CountText();
        box.AddChild(Ui.Row(solo, count));

        LineEdit name = Ui.Field(settings.PlayerName, Wire.MaxNameLength, t => settings.PlayerName = Wire.CleanName(t));
        LineEdit address = Ui.Field(settings.Address, 64, t => settings.Address = t.Trim());
        box.AddChild(Ui.Row(Ui.Text("名字", 24, Palette.Ink), name, Ui.Text("位址", 24, Palette.Ink), address));
        box.AddChild(Ui.Row(Ui.Button("開房間", () => Go(HostRequested)), Ui.Button("加入", () => Go(JoinRequested)),
            Ui.Button("離開遊戲", () => GetTree().Quit())));
        solo.GrabFocus();
    }

    private void Go(Action? action)
    {
        settings.Save();
        action?.Invoke();
    }

    private string CountText() => $"{settings.PlayerCount} 人（{settings.PlayerCount - 1} 電腦）";
}

public partial class LobbyMenu(NetSession session, string hint) : Panel
{
    private Label _status = null!, _seats = null!;
    private Button _ready = null!;
    private bool _isReady;

    public event Action? LeaveRequested;

    public LobbyMenu() : this(new(), "") { }

    public override void _Ready()
    {
        VBoxContainer box = Ui.Screen(this);
        box.AddChild(Ui.Centered("大廳", 60, Palette.Cinnabar));
        box.AddChild(_status = Ui.Centered("連線中……", 24, Palette.Ink));
        box.AddChild(_seats = Ui.Centered("", 24, Palette.Ink));
        if (hint != "") box.AddChild(Ui.Centered(hint, 24, Palette.InkSoft));
        _ready = Ui.Button("準備", () => { _isReady = !_isReady; session.Client.SetReady(_isReady); });
        box.AddChild(Ui.Row(_ready, Ui.Button("離開", () => LeaveRequested?.Invoke())));
        _ready.GrabFocus();
    }

    public override void _Process(double delta)
    {
        LobbyInfo? lobby = session.Client.State == NetState.Lobby ? session.Client.Lobby : null;
        _ready.Disabled = lobby == null;
        _ready.Text = _isReady ? "取消準備" : "準備";
        if (lobby == null) return;
        _status.Text = $"全員準備後立即開始，否則 {lobby.SecondsLeft} 秒後開局，空位由電腦補上";
        _seats.Text = string.Join("\n", lobby.Seats.Select(s => $"{s.Name}　{(s.Ready ? "已準備" : "等待中")}"));
    }
}
