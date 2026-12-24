using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

public partial class Hud : CanvasLayer
{
    private Label _timer = null!, _center = null!, _own = null!;
    private Label[] _rows = [];
    private Control _root = null!;
    private Panel? _overlay;
    private int _localId;

    public event Action? RestartRequested, MenuRequested, ResumeRequested;

    public void Setup(MatchSnapshot first, int localId)
    {
        _localId = localId;
        _root = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        _root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(_root);

        _timer = Ui.Text("8:00", 48, Palette.Ink, Palette.Paper);
        _timer.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterTop, Control.LayoutPresetMode.Minsize, 12);
        _timer.GrowHorizontal = Control.GrowDirection.Both;
        _root.AddChild(_timer);

        _own = Ui.Text("", 36, Palette.Cinnabar, Palette.Paper);
        _own.Position = new(24, 16);
        _root.AddChild(_own);

        _center = Ui.Text("", 96, Palette.Cinnabar, Palette.Paper);
        _center.HorizontalAlignment = HorizontalAlignment.Center;
        _center.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.Center);
        _center.GrowHorizontal = _center.GrowVertical = Control.GrowDirection.Both;
        _root.AddChild(_center);

        var board = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        board.AddThemeStyleboxOverride("panel", Ui.Box(new Color(Palette.Paper, .88f), 10));
        board.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopRight, Control.LayoutPresetMode.Minsize, 16);
        board.GrowHorizontal = Control.GrowDirection.Begin;
        var list = new VBoxContainer();
        list.AddThemeConstantOverride("separation", 2);
        list.AddChild(Ui.Text("氣運榜", 24, Palette.Ink));
        _rows = [.. first.Players.Select(_ => Ui.Text("", 24, Palette.Ink))];
        foreach (Label row in _rows) { row.CustomMinimumSize = new(210, 0); list.AddChild(row); }
        board.AddChild(list);
        _root.AddChild(board);

        Label help = Ui.Text("A/D 移動　空白鍵 跳　S+空白鍵 下平台　J 放爆竹　W+J 拋出　Esc 選單", 24, Palette.Paper, Palette.Ink);
        help.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterBottom, Control.LayoutPresetMode.Minsize, 6);
        help.GrowHorizontal = Control.GrowDirection.Both;
        help.GrowVertical = Control.GrowDirection.Begin;
        _root.AddChild(help);
        Refresh(first);
    }

    public void Refresh(MatchSnapshot s)
    {
        int seconds = (s.TicksLeft + MatchConfig.TickRate - 1) / MatchConfig.TickRate;
        _timer.Text = $"{seconds / 60}:{seconds % 60:00}";
        _timer.LabelSettings.FontColor = seconds <= 60 ? Palette.Cinnabar : Palette.Ink;

        List<RankEntry> ranking = s.Ranking();
        for (int i = 0; i < _rows.Length; i++)
        {
            RankEntry r = ranking[i];
            _rows[i].Text = $"{r.Rank}. {r.Name}　{r.Luck}";
            _rows[i].LabelSettings.FontColor = Palette.Players[r.PlayerId];
            _rows[i].LabelSettings.OutlineSize = r.PlayerId == _localId ? 6 : 0;
        }
        RankEntry me = ranking.First(r => r.PlayerId == _localId);
        _own.Text = $"氣運 {me.Luck}　第 {me.Rank} 名";

        int sinceStart = 8 * 60 * MatchConfig.TickRate - s.TicksLeft;
        _center.Text = s.Phase switch
        {
            MatchPhase.Countdown => ((s.CountdownLeft + MatchConfig.TickRate - 1) / MatchConfig.TickRate).ToString(),
            MatchPhase.Playing when sinceStart < MatchConfig.TickRate => "奪運！",
            MatchPhase.Playing when seconds <= 10 => seconds.ToString(),
            _ => "",
        };
    }

    public void ShowResult(MatchSnapshot s)
    {
        List<RankEntry> ranking = s.Ranking();
        VBoxContainer box = OpenOverlay();
        int mine = ranking.First(r => r.PlayerId == _localId).Rank;
        box.AddChild(Ui.Centered(mine == 1 ? "鴻運當頭！" : $"第 {mine} 名", 60, Palette.Cinnabar));

        var grid = new GridContainer { Columns = 6, SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter };
        grid.AddThemeConstantOverride("h_separation", 34);
        foreach (string h in (string[])["名次", "玩家", "氣運", "炸中", "被炸", "撿取"]) grid.AddChild(Ui.Text(h, 24, Palette.InkSoft));
        foreach (RankEntry r in ranking)
        {
            PlayerView p = s.Players[r.PlayerId];
            Color c = Palette.Players[p.Id];
            foreach (string cell in (string[])[$"{r.Rank}", p.Name, $"{r.Luck}", $"{p.HitsLanded}", $"{p.HitsTaken}", $"{p.Collected}"])
                grid.AddChild(Ui.Text(cell, 24, c));
        }
        box.AddChild(grid);
        AddButtons(box, ("再來一局", () => RestartRequested?.Invoke()), ("回主選單", () => MenuRequested?.Invoke()));
    }

    public void ShowPause()
    {
        VBoxContainer box = OpenOverlay();
        box.AddChild(Ui.Centered("暫停", 60, Palette.Ink));
        AddButtons(box, ("繼續", () => ResumeRequested?.Invoke()), ("重新開始", () => RestartRequested?.Invoke()),
            ("回主選單", () => MenuRequested?.Invoke()));
    }

    public void CloseOverlay() { _overlay?.QueueFree(); _overlay = null; }

    private VBoxContainer OpenOverlay()
    {
        CloseOverlay();
        _overlay = new Panel();
        _overlay.AddThemeStyleboxOverride("panel", Ui.Box(new Color(Palette.Paper, .94f), 0));
        _overlay.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(_overlay);
        var center = new CenterContainer();
        center.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _overlay.AddChild(center);
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 20);
        center.AddChild(box);
        return box;
    }

    private static void AddButtons(VBoxContainer box, params (string Text, Action Pressed)[] buttons)
    {
        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        row.AddThemeConstantOverride("separation", 16);
        foreach (var (text, pressed) in buttons) row.AddChild(Ui.Button(text, pressed));
        box.AddChild(row);
        row.GetChild<Button>(0).CallDeferred(Control.MethodName.GrabFocus);
    }
}
