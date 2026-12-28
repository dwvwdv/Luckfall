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

    /// <summary>線上戰績裡的某一場在這台裝置的錄影，沒有就是空字串。兩邊沒有共同的編號，用場地與成績認。</summary>
    /// <param name="place">場地的名字；自製場地在後端沒有名字，是 null。</param>
    /// <param name="me">在另一台較新的裝置打的，可能是這一版還沒有的職業。</param>
    public static string TapeOf(string? place, PastPlayer me) => me.Profession >= Professions.All.Count ? "" : Load().FirstOrDefault(r => r[1] == "連線" && (place == null || r[2] == place) && r[3] == ((Profession)me.Profession).Info().Name
        && r[5] == $"{me.Luck}" && r[6] == $"{me.Hits}" && r[7] == $"{me.Taken}" && r[Tape] != "" && TapeStore.Has(r[Tape]))?[Tape] ?? "";

    private static readonly string[] Heads = ["時間", "", "場地", "職業", "結果", "氣運", "炸中", "被炸", "稱號", ""];
    /// <summary>錄影的檔名在第幾欄；有錄影之前的舊紀錄沒有這一欄。</summary>
    private const int Tape = 9;

    public override void _Ready()
    {
        _close = Ui.Cover(this);
        VBoxContainer box = Ui.Screen(this);
        box.AddChild(Ui.Centered("最近對局", 48, Palette.Cinnabar));
        string[][] rows = Load();
        if (rows.Length == 0) box.AddChild(Ui.Centered("還沒有紀錄，打完一局就會寫在這裡", 24, Palette.InkSoft));
        else
        {
            var table = new GridContainer { Columns = Heads.Length, SizeFlagsHorizontal = SizeFlags.ShrinkCenter };
            table.AddThemeConstantOverride("h_separation", 26);
            table.AddThemeConstantOverride("v_separation", 6);
            foreach (string head in Heads) table.AddChild(Ui.Text(head, 24, Palette.InkSoft));
            foreach (string[] row in rows)
            {
                bool won = row[4] is "奪運" or "隊伍贏";
                for (int i = 0; i < Tape; i++)
                {
                    Label cell = Ui.Text(i == 0 ? When(row[0]) : row[i], 24, i == 4 && won ? Palette.Cinnabar : i is 0 or 1 ? Palette.InkSoft : i == 8 ? Palette.Jade : Palette.Ink);
                    if (i is >= 5 and <= 7) cell.HorizontalAlignment = HorizontalAlignment.Right;
                    table.AddChild(cell);
                }
                table.AddChild(row[Tape] != "" && TapeStore.Has(row[Tape]) ? Ui.Link("▶ 重看", () => _loading ??= TapeStore.Load(row[Tape])) : Ui.Text("", 24, Palette.Ink));
            }
            box.AddChild(table);
        }
        Button done = Ui.Button("完成", () => _close());
        box.AddChild(Ui.Row(done));
        done.GrabFocus();
    }

    public override void _Process(double delta)
    {
        if (_loading is not { IsCompleted: true } done) return;
        _loading = null;
        if (done.IsCompletedSuccessfully && done.Result is { } tape) Rewatch?.Invoke(tape);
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
