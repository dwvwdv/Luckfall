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
        box.AddThemeConstantOverride("separation", 12);
        box.AddChild(Ui.Centered("奪運", 84, Palette.Cinnabar));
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
        Button map = null!;
        string MapText() => settings.Map < 0 ? "場地：隨機" : $"場地：{Maps.All[settings.Map].Name}";
        map = Ui.Button("", () =>
        {
            settings.Map = settings.Map + 1 < Maps.All.Count ? settings.Map + 1 : -1;
            map.Text = MapText();
        });
        map.Text = MapText();
        Button level = null!;
        string LevelText() => $"電腦：{BotTuning.All[(int)settings.BotLevel].Name}";
        level = Ui.Button("", () =>
        {
            settings.BotLevel = (BotLevel)(((int)settings.BotLevel + 1) % BotTuning.All.Count);
            level.Text = LevelText();
        });
        level.Text = LevelText();
        box.AddChild(Ui.Row(solo, count, level, map));

        box.AddChild(new ProfessionPicker(settings));

        LineEdit name = Ui.Field(settings.PlayerName, Wire.MaxNameLength, t => settings.PlayerName = Wire.CleanName(t));
        LineEdit address = Ui.Field(settings.Address, 64, t => settings.Address = t.Trim());
        LineEdit room = Ui.Field(settings.Room, Wire.MaxRoomLength, t => settings.Room = Wire.CleanRoom(t));
        room.PlaceholderText = "可不填";
        room.CustomMinimumSize = new(130, 0);
        box.AddChild(Ui.Row(Ui.Text("名字", 24, Palette.Ink), name, Ui.Text("位址", 24, Palette.Ink), address,
            Ui.Text("房號", 24, Palette.Ink), room));
        box.AddChild(Ui.Row(Ui.Button("開房間", () => Go(HostRequested)), Ui.Button("加入", () => Go(JoinRequested)),
            Ui.Button("離開遊戲", () => GetTree().Quit())));
        box.AddChild(Ui.Row(Ui.VolumeRow(settings), Ui.ControlsButton(this, settings)));
        solo.GrabFocus();
    }

    private void Go(Action? action)
    {
        settings.Save();
        action?.Invoke();
    }

    private string CountText() => $"{settings.PlayerCount} 人（{settings.PlayerCount - 1} 電腦）";
}

public partial class LobbyMenu(NetSession session, Settings settings, string hint) : Panel
{
    private Label _status = null!;
    private Label[] _seats = [];
    private Button _ready = null!;
    private bool _isReady;

    public event Action? LeaveRequested;

    public LobbyMenu() : this(new(), new(), "") { }

    public override void _Ready()
    {
        VBoxContainer box = Ui.Screen(this);
        box.AddChild(Ui.Centered("大廳", 60, Palette.Cinnabar));
        box.AddChild(_status = Ui.Centered("連線中……", 24, Palette.Ink));
        // 兩欄排列，滿 8 人時整頁仍放得進畫面
        var seats = new GridContainer { Columns = 2, SizeFlagsHorizontal = SizeFlags.ShrinkCenter };
        seats.AddThemeConstantOverride("h_separation", 60);
        _seats = [.. Enumerable.Range(0, MatchSim.MaxPlayers).Select(_ => Ui.Text("", 24, Palette.Ink))];
        foreach (Label seat in _seats) seats.AddChild(seat);
        box.AddChild(seats);
        var picker = new ProfessionPicker(settings);
        picker.Picked += p => { if (session.Client.State == NetState.Lobby) session.Client.Pick(p); };
        box.AddChild(picker);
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
        _status.Text = $"房號 {lobby.Room}，場地「{Maps.All[lobby.MapIndex].Name}」。全員準備後開始，否則 {lobby.SecondsLeft} 秒後開局，空位由電腦補上";
        for (int i = 0; i < _seats.Length; i++)
        {
            _seats[i].Visible = i < lobby.Seats.Length;
            if (i >= lobby.Seats.Length) continue;
            LobbySeat s = lobby.Seats[i];
            _seats[i].Text = $"{s.Name}　{s.Profession.Info().Name}　{(s.Ready ? "已準備" : "等待中")}";
            _seats[i].LabelSettings.FontColor = s.Ready ? Palette.Jade : Palette.Ink;
        }
    }
}
