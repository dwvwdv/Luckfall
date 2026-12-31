using System.Globalization;
using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>最近打過的對局，單機與連線都記，只留在這台裝置。疊在稱號簿上。</summary>
public partial class Journal : Panel
{
    private const string Path = "user://journal.cfg", Section = "games", Rows = "rows";
    /// <summary>一頁剛好放得下，不必捲動。</summary>
    private const int Kept = 12;
    private const string TimeFormat = "yyyy-MM-dd HH:mm";

    private Action _close = null!;
    /// <summary>按了某一局的「重看」。</summary>
    public static Action<MatchTape>? Rewatch { private get; set; }
    /// <summary>正在讀檔，還沒好之前不再收下一次。</summary>
    private Task<MatchTape?>? _loading;
    private Button? _loadingButton;
    private string[][] _all = [];
    private JournalFilter _filter = JournalFilter.All;
    private Button[] _filters = [];
    private readonly VBoxContainer _body = new() { SizeFlagsHorizontal = SizeFlags.ShrinkCenter };
    private readonly Label _summary = Ui.Centered("", 24, Palette.Jade);
    private Button _done = null!;

    /// <param name="outcome">這一局寫成什麼結果，像是「第 2 名」。</param>
    private static string[] Row(string place, bool online, string outcome, PlayerView me, string title, string tape) =>
        [DateTime.Now.ToString(TimeFormat, CultureInfo.InvariantCulture), online ? "連線" : "單機", place, me.Profession.Info().Name, outcome, $"{me.Luck}", $"{me.HitsLanded}", $"{me.HitsTaken}", title, tape];

    /// <summary>打完一局記一筆，太舊的丟掉。</summary>
    /// <param name="tape">這一局的錄影；沒有錄就是 null。</param>
    public static void Add(string place, bool online, MatchSnapshot s, PlayerView me, MatchTape.Recorder? tape)
    {
        int rank = s.Ranking().First(r => r.PlayerId == me.Id).Rank, lead = s.Teamed ? s.TeamLuck(me.Team) - s.TeamLuck(Teams.Other(me.Team)) : 0;
        string outcome = !s.Teamed ? rank == 1 ? "奪運" : $"第 {rank} 名" : lead > 0 ? "隊伍贏" : lead < 0 ? "隊伍輸" : "平手";
        var file = new ConfigFile();
        string name = tape != null ? $"{DateTime.UtcNow.Ticks}" : "";
        string[][] rows = [.. Load().Prepend(Row(place, online, outcome, me, Titles.Award(s.Players)[me.Id], name)).Take(Kept)];
        file.SetValue(Section, Rows, new Godot.Collections.Array<string[]>(rows));
        file.Store(Path);
        if (tape != null) TapeStore.Keep(name, tape, [.. rows.Select(r => r[Tape])]);
    }

    private static string[][] Load()
    {
        var file = new ConfigFile();
        if (file.Load(Path) != Error.Ok || file.GetValue(Section, Rows, new Godot.Collections.Array()) is not { VariantType: Variant.Type.Array } rows) return [];
        // 檔案被改壞的那幾筆跳過，其他的照樣看得到
        return [.. rows.AsGodotArray().Where(r => r.VariantType == Variant.Type.PackedStringArray).Select(r => r.AsStringArray()).Where(r => r.Length is Tape or Tape + 1).Select(r => r.Length == Tape ? [.. r, ""] : r)];
    }

    /// <summary>
    /// 線上戰績裡的某一場在這台裝置的錄影，沒有就是空字串。兩邊沒有共同的編號，用場地、時間與成績認；
    /// 炸中與被炸都很少的短局常常成績一樣，所以時間也要對得上，還有兩筆都對得上時寧可不給，免得放錯那一場。
    /// </summary>
    /// <param name="place">場地的名字；自製場地在後端沒有名字，是 null。</param>
    /// <param name="me">在另一台較新的裝置打的，可能是這一版還沒有的職業。</param>
    /// <param name="time">後端記下這一場的時間（Unix 秒）。</param>
    public static string TapeOf(string? place, PastPlayer me, long time)
    {
        if (me.Profession < 0 || me.Profession >= Professions.All.Count) return "";
        string job = ((Profession)me.Profession).Info().Name;
        string[] found = [.. Load().Where(r => r[1] == "連線" && (place != null ? r[2] == place : Maps.All.All(m => m.Name != r[2])) && r[3] == job
            && r[5] == $"{me.Luck}" && r[6] == $"{me.Hits}" && r[7] == $"{me.Taken}" && Near(r[0], time) && r[Tape] != "" && TapeStore.Has(r[Tape])).Select(r => r[Tape])];
        return found.Length == 1 ? found[0] : "";
    }

    /// <summary>這台裝置記下的時間（只到分鐘）和後端的時間差不到幾分鐘。</summary>
    private static bool Near(string written, long time) =>
        DateTime.TryParseExact(written, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out DateTime at)
        && Math.Abs(new DateTimeOffset(at).ToUnixTimeSeconds() - time) <= 10 * 60;

    private static readonly string[] Heads = ["時間", "", "場地", "職業", "結果", "氣運", "炸中", "被炸", "稱號", ""];
    /// <summary>錄影的檔名在第幾欄；有錄影之前的舊紀錄沒有這一欄。</summary>
    private const int Tape = 9;

    public override void _Ready()
    {
        _close = Ui.Cover(this);
        VBoxContainer box = Ui.Screen(this);
        // 滿 12 筆紀錄再加上近況摘要時，稍微收斂上下留白才放得進 720
        ((PanelContainer)box.GetParent()).AddThemeStyleboxOverride("panel", Ui.Skin("plate", 24, 18));
        box.AddThemeConstantOverride("separation", 10);
        box.AddChild(Ui.Centered("最近對局", 48, Palette.Cinnabar));
        box.AddChild(_summary);
        box.AddChild(_body);

        _all = Load();
        _done = Ui.Button("完成", () => _close());
        if (_all.Length > 0)
        {
            (string Name, JournalFilter Kind)[] choices = [("全部", JournalFilter.All), ("單機", JournalFilter.Solo), ("連線", JournalFilter.Online)];
            _filters = [.. choices.Select(c =>
            {
                Button b = Ui.Small(c.Name, () => SetFilter(c.Kind));
                b.CustomMinimumSize = new(96, 0);
                return b;
            })];
        }
        box.AddChild(Ui.Row([.. _filters, _done]));
        Rebuild();
        _done.GrabFocus();
    }

    private void SetFilter(JournalFilter filter)
    {
        if (_loading != null || _filter == filter) return;
        _filter = filter;
        Rebuild();
    }

    private void Rebuild()
    {
        foreach (Node child in _body.GetChildren())
        {
            _body.RemoveChild(child);
            child.QueueFree();
        }
        for (int i = 0; i < _filters.Length; i++)
            Ui.Dress(_filters[i], (JournalFilter)i == _filter ? Ui.Look.Main : Ui.Look.Quiet);

        string[][] rows = JournalStats.Filter(_all, _filter);
        JournalSummary stats = JournalStats.Summarize(rows);
        _summary.Text = JournalStats.Format(stats, _filter, rows.Length);
        _summary.LabelSettings.FontColor = rows.Length > 0 && stats.Matches > 0 ? Palette.Jade : Palette.InkSoft;

        var replays = new List<Button>();
        if (rows.Length > 0)
        {
            var table = new GridContainer { Columns = Heads.Length, SizeFlagsHorizontal = SizeFlags.ShrinkCenter };
            table.AddThemeConstantOverride("h_separation", 22);
            table.AddThemeConstantOverride("v_separation", 4);
            foreach (string head in Heads) table.AddChild(Ui.Text(head, 24, Palette.InkSoft));
            foreach (string[] row in rows)
            {
                bool won = JournalStats.IsWin(row[4]);
                for (int i = 0; i < Tape; i++)
                {
                    Label cell = Ui.Text(i == 0 ? When(row[0]) : row[i], 24, i == 4 && won ? Palette.Cinnabar : i is 0 or 1 ? Palette.InkSoft : i == 8 ? Palette.Jade : Palette.Ink);
                    if (i is >= 5 and <= 7) cell.HorizontalAlignment = HorizontalAlignment.Right;
                    table.AddChild(cell);
                }
                if (row[Tape] != "" && TapeStore.Has(row[Tape]))
                {
                    string tapeName = row[Tape];
                    Button watch = null!;
                    watch = Ui.Link("▶ 重看", () => StartReplay(tapeName, watch));
                    replays.Add(watch);
                    table.AddChild(watch);
                }
                else
                {
                    table.AddChild(Ui.Text("", 24, Palette.Ink));
                }
            }
            _body.AddChild(table);
        }
        LinkFocus([.. replays]);
    }

    /// <summary>重看鈕靠最右欄，方向鍵照位置找可能跳過，手動接好上下順序。</summary>
    private void LinkFocus(Button[] replays)
    {
        for (int i = 0; i < replays.Length; i++)
        {
            if (i > 0) replays[i].FocusNeighborTop = replays[i].GetPathTo(replays[i - 1]);
            if (i + 1 < replays.Length) replays[i].FocusNeighborBottom = replays[i].GetPathTo(replays[i + 1]);
        }
        Button[] foot = _all.Length > 0 ? [.. _filters, _done] : [_done];
        if (replays.Length == 0)
        {
            foreach (Button b in foot) b.FocusNeighborTop = new NodePath();
            return;
        }
        Button last = replays[^1];
        foreach (Button b in foot) b.FocusNeighborTop = b.GetPathTo(last);
        last.FocusNeighborBottom = last.GetPathTo(_done);
    }

    private void StartReplay(string tapeName, Button button)
    {
        if (_loading != null) return;
        _loadingButton = button;
        button.Text = "讀取中…";
        button.Disabled = true;
        SetFiltersDisabled(true);
        try
        {
            _loading = TapeStore.Load(tapeName);
        }
        catch
        {
            FailReplay();
        }
    }

    private void SetFiltersDisabled(bool disabled)
    {
        foreach (Button b in _filters) b.Disabled = disabled;
    }

    private void RestoreLoadingButton()
    {
        if (_loadingButton is { } btn && IsInstanceValid(btn))
        {
            btn.Text = "▶ 重看";
            btn.Disabled = false;
        }
        _loadingButton = null;
    }

    /// <summary>打不開就寫在那一場的按鈕上，再按一次會重讀。上面的摘要照舊：切換篩選不會把摘要換回來，所以不能借用它。</summary>
    private void FailReplay()
    {
        _loading = null;
        if (_loadingButton is { } btn && IsInstanceValid(btn)) (btn.Text, btn.Disabled) = ("打不開", false);
        _loadingButton = null;
        SetFiltersDisabled(false);
    }

    public override void _Process(double delta)
    {
        if (_loading is not { IsCompleted: true } done) return;
        _loading = null;
        if (done.IsCompletedSuccessfully && done.Result is { } tape)
        {
            RestoreLoadingButton();
            SetFiltersDisabled(false);
            Rewatch?.Invoke(tape);
        }
        else
        {
            FailReplay();
        }
    }

    /// <summary>今天的只寫時間，以前的寫日期。</summary>
    private static string When(string text) =>
        !DateTime.TryParseExact(text, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime at) ? text : at.Date == DateTime.Today ? $"今天 {at:HH:mm}" : $"{at.Month}/{at.Day} {at:HH:mm}";

    public override void _UnhandledInput(InputEvent e)
    {
        if (!PlayerInput.IsBack(e)) return;
        GetViewport().SetInputAsHandled();
        _close();
    }
}
