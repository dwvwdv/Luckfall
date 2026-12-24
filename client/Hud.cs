using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

public partial class Hud : CanvasLayer
{
    private Label _timer = null!, _center = null!, _own = null!, _skill = null!;
    private ProgressBar _cooldown = null!;
    private Label[] _rows = [];
    private Control _root = null!;
    private Panel? _overlay;
    private int _localId;

    /// <summary>連線對局不能暫停或重開，選單只留必要選項。</summary>
    public bool Online { get; init; }
    public Settings Settings { get; init; } = new();
    private Coach? _coach;

    public event Action? RestartRequested, MenuRequested, ResumeRequested;

    public void Setup(MatchSnapshot first, int localId)
    {
        _localId = localId;
        _root = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        _root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AddChild(_root);

        _timer = Ui.Text("8:00", 48, Palette.Ink, Palette.Paper);
        PanelContainer clock = Ui.Plate(_timer);
        clock.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterTop, Control.LayoutPresetMode.Minsize, 12);
        clock.GrowHorizontal = Control.GrowDirection.Both;
        _root.AddChild(clock);

        _own = Ui.Text("", 36, Palette.Cinnabar, Palette.Paper);
        _skill = Ui.Text("", 24, Palette.Ink);
        _cooldown = new() { ShowPercentage = false, CustomMinimumSize = new(0, 10), MouseFilter = Control.MouseFilterEnum.Ignore };
        _cooldown.AddThemeStyleboxOverride("background", Ui.Box(Palette.PaperShade, 0));
        _cooldown.AddThemeStyleboxOverride("fill", Ui.Box(Palette.Jade, 0));
        var status = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        foreach (Control c in (Control[])[_own, _skill, _cooldown]) status.AddChild(c);
        PanelContainer own = Ui.Plate(status);
        own.Position = new(16, 12);
        _root.AddChild(own);

        _center = Ui.Text("", 96, Palette.Cinnabar, Palette.Paper);
        _center.HorizontalAlignment = HorizontalAlignment.Center;
        // 放在角色上方，不擋住自己
        _center.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
        _center.OffsetTop = 110;
        _center.GrowHorizontal = Control.GrowDirection.Both;
        _root.AddChild(_center);

        var list = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        PanelContainer board = Ui.Plate(list);
        board.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopRight, Control.LayoutPresetMode.Minsize, 16);
        board.GrowHorizontal = Control.GrowDirection.Begin;
        list.AddThemeConstantOverride("separation", 2);
        list.AddChild(Ui.Text("氣運榜", 24, Palette.Ink));
        _rows = [.. first.Players.Select(_ => Ui.Text("", 24, Palette.Ink))];
        foreach (Label row in _rows) { row.CustomMinimumSize = new(210, 0); list.AddChild(row); }
        _root.AddChild(board);

        Label help = Ui.Text("A/D 移動　空白鍵 跳　S+空白鍵 下平台　J 放爆竹　W+J 拋出　L 技能　Esc 選單", 24, Palette.Paper, Palette.Ink);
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

        ProfessionInfo job = s.Players[_localId].Profession.Info();
        _cooldown.MaxValue = job.CooldownTicks;
        _cooldown.Value = job.CooldownTicks - s.SkillCooldown;
        _skill.Text = s.SkillCooldown == 0 ? $"{job.Skill}　可用" : $"{job.Skill}　{(s.SkillCooldown - 1) / MatchConfig.TickRate + 1} 秒";
        _skill.LabelSettings.FontColor = s.SkillCooldown == 0 ? Palette.Jade : Palette.InkSoft;

        int sinceStart = 8 * 60 * MatchConfig.TickRate - s.TicksLeft;
        _center.Text = s.Phase switch
        {
            MatchPhase.Countdown => ((s.CountdownLeft + MatchConfig.TickRate - 1) / MatchConfig.TickRate).ToString(),
            MatchPhase.Playing when sinceStart < MatchConfig.TickRate => "奪運！",
            MatchPhase.Playing when seconds <= 10 => seconds.ToString(),
            _ => "",
        };
    }

    public void StartCoach(Profession profession) => _root.AddChild(_coach = new(Settings, profession, _localId));

    public void AdvanceCoach(Buttons input, MatchSnapshot now)
    {
        if (IsInstanceValid(_coach)) _coach!.Advance(input, now);
    }

    /// <summary>畫面中央的臨時訊息，下一次 Refresh 會蓋掉。</summary>
    public void Notice(string text) => _center.Text = text;

    public void ShowResult(MatchSnapshot s)
    {
        List<RankEntry> ranking = s.Ranking();
        VBoxContainer box = OpenOverlay();
        int mine = ranking.First(r => r.PlayerId == _localId).Rank;
        box.AddChild(Ui.Centered(mine == 1 ? "鴻運當頭！" : $"第 {mine} 名", 60, Palette.Cinnabar));

        var grid = new GridContainer { Columns = 7, SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter };
        grid.AddThemeConstantOverride("h_separation", 34);
        foreach (string h in (string[])["名次", "玩家", "職業", "氣運", "炸中", "被炸", "撿取"]) grid.AddChild(Ui.Text(h, 24, Palette.InkSoft));
        foreach (RankEntry r in ranking)
        {
            PlayerView p = s.Players[r.PlayerId];
            Color c = Palette.Players[p.Id];
            foreach (string cell in (string[])[$"{r.Rank}", p.Name, p.Profession.Info().Name, $"{r.Luck}", $"{p.HitsLanded}", $"{p.HitsTaken}", $"{p.Collected}"])
                grid.AddChild(Ui.Text(cell, 24, c));
        }
        box.AddChild(grid);
        if (Online)
        {
            box.AddChild(Ui.Centered("稍後自動回到大廳", 24, Palette.InkSoft));
            AddButtons(box, ("離開房間", () => MenuRequested?.Invoke()));
        }
        else AddButtons(box, ("再來一局", () => RestartRequested?.Invoke()), ("回主選單", () => MenuRequested?.Invoke()));
    }

    public void ShowPause()
    {
        VBoxContainer box = OpenOverlay();
        box.AddChild(Ui.Centered(Online ? "對局仍在進行" : "暫停", 60, Palette.Ink));
        box.AddChild(Ui.VolumeRow(Settings));
        if (Online) AddButtons(box, ("繼續", () => ResumeRequested?.Invoke()), ("離開房間", () => MenuRequested?.Invoke()));
        else AddButtons(box, ("繼續", () => ResumeRequested?.Invoke()), ("重新開始", () => RestartRequested?.Invoke()),
            ("回主選單", () => MenuRequested?.Invoke()));
    }

    public void CloseOverlay() { _overlay?.QueueFree(); _overlay = null; }

    private VBoxContainer OpenOverlay()
    {
        CloseOverlay();
        _overlay = new Panel();
        AddChild(_overlay);
        return Ui.Screen(_overlay, .94f);
    }

    private static void AddButtons(VBoxContainer box, params (string Text, Action Pressed)[] buttons)
    {
        HBoxContainer row = Ui.Row([.. buttons.Select(b => Ui.Button(b.Text, b.Pressed))]);
        box.AddChild(row);
        row.GetChild<Button>(0).CallDeferred(Control.MethodName.GrabFocus);
    }
}
