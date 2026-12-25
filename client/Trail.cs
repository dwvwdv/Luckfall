using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>
/// 單機闖關：連過九關，電腦愈來愈強、要求的名次愈來愈高。三炷香，沒過關就燒掉一炷，燒完從頭來。
/// 進度存在這台電腦，隨時可以離開再接著闖。
/// </summary>
public sealed class Trail
{
    /// <param name="Level">電腦多強。</param>
    /// <param name="Need">前幾名才過關。</param>
    /// <param name="Twist">這一關的特別玩法。</param>
    public readonly record struct Stage(BotLevel Level, int Need, Twist Twist = Twist.None);
    [Flags]
    public enum Twist { None, Bags, Bombs }

    public static readonly Stage[] Stages =
    [
        new(BotLevel.Easy, 4), new(BotLevel.Easy, 3), new(BotLevel.Easy, 2, Twist.Bags),
        new(BotLevel.Normal, 5), new(BotLevel.Normal, 4), new(BotLevel.Normal, 3, Twist.Bombs),
        new(BotLevel.Hard, 4), new(BotLevel.Hard, 3), new(BotLevel.Hard, 1, Twist.Bags | Twist.Bombs),
    ];
    public const int Players = MatchSim.MaxPlayers, Seconds = 120, Sticks = 3;
    private const string Path = "user://trail.cfg", Run = "run", Total = "total";

    private string[] _places;

    /// <summary>已經過了幾關。</summary>
    public int Passed { get; private set; }
    /// <summary>還剩幾炷香；開打時先點掉一炷，過關才還回來，所以中途離開也算沒過。</summary>
    public int Incense { get; private set; }
    /// <summary>最多過了幾關，與九關全過幾次。</summary>
    public int Best { get; private set; }
    public int Clears { get; private set; }

    public bool Over => Passed >= Stages.Length || Incense <= 0;
    public Stage Now => Stages[Math.Min(Passed, Stages.Length - 1)];
    // 改版後場地可能換了名字
    public ArenaMap Map => Maps.All.FirstOrDefault(m => m.Name == _places[Math.Min(Passed, _places.Length - 1)]) ?? Maps.Courtyard;

    /// <summary>讀出上次的進度，沒闖過或闖完了就是新的一輪。</summary>
    public Trail()
    {
        var file = new ConfigFile();
        // 讀不到就當作第一次
        file.Load(Path);
        (Best, Clears) = (file.GetValue(Total, "best", 0).AsInt32(), file.GetValue(Total, "clears", 0).AsInt32());
        Passed = Math.Clamp(file.GetValue(Run, "passed", 0).AsInt32(), 0, Stages.Length);
        Incense = Math.Clamp(file.GetValue(Run, "incense", 0).AsInt32(), 0, Sticks);
        _places = file.GetValue(Run, "places", System.Array.Empty<string>()).AsStringArray();
        if (Over || _places.Length != Stages.Length) Restart();
    }

    /// <summary>從第一關重來，重新抽九張場地。</summary>
    [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(_places))]
    public void Restart()
    {
        (Passed, Incense) = (0, Sticks);
        var order = new MapOrder(new((ulong)Random.Shared.NextInt64()));
        int at = -1;
        _places = [.. Stages.Select(_ => Maps.All[at = order.Next(at, Players)].Name)];
        Save();
    }

    public void Begin()
    {
        Incense--;
        Save();
    }

    /// <summary>打完一關，回傳寫在結算上的話。</summary>
    public string Finish(int rank)
    {
        int number = Passed + 1, need = Now.Need, before = Best;
        if (rank <= need)
        {
            Passed++;
            Incense++;
            Best = Math.Max(Best, Passed);
            if (Passed == Stages.Length) Clears++;
        }
        Save();
        if (Passed == Stages.Length) return $"九關全過，功德圓滿！　第 {Clears} 次闖完";
        if (rank <= need) return $"第 {number} 關過了，還有 {Incense} 炷香　下一關：{Tell(Passed)}{(Passed > before && before > 0 ? "　最遠紀錄！" : "")}";
        return Incense > 0 ? $"要{Goal(need)}才過關，再試一次　還剩 {Incense} 炷香" : $"香燒完了，這次過了 {Passed} 關　最多過 {Best} 關";
    }

    /// <summary>結算時主要按鈕寫什麼；要在 <see cref="Finish"/> 之後問。</summary>
    /// <param name="passed">剛過關。</param>
    public string Onward(bool passed) => Over ? "重新闖關" : passed ? "下一關" : "再試一次";

    public static string Goal(int need) => need == 1 ? "第 1 名" : $"前 {need} 名";
    public static string Tell(int stage) => $"{BotTuning.All[(int)Stages[stage].Level].Name}電腦，{Goal(Stages[stage].Need)}";

    /// <summary>特別玩法的名稱與說明，一般的關是空字串。設計文件定案的數值都不動。</summary>
    public static (string Name, string How) Describe(Twist twist) => twist switch
    {
        Twist.None => ("", ""),
        Twist.Bags => ("福袋滿天", "福袋一個接一個掉"),
        Twist.Bombs => ("爆竹滿手", "場上能多放兩顆，放得也更快"),
        _ => ("天翻地覆", "福袋滿天，爆竹也滿手"),
    };

    public static MatchConfig Apply(Twist twist, MatchConfig rules)
    {
        if (twist.HasFlag(Twist.Bags)) rules = rules with { BagTicksPerPlayer = 24 * MatchConfig.TickRate, BagFirstDelayTicks = 3 * MatchConfig.TickRate, MaxBags = 8 };
        if (twist.HasFlag(Twist.Bombs)) rules = rules with { MaxActiveBombs = 4, BombCooldownTicks = 6 };
        return rules;
    }

    private void Save()
    {
        var file = new ConfigFile();
        file.SetValue(Total, "best", Best);
        file.SetValue(Total, "clears", Clears);
        file.SetValue(Run, "passed", Passed);
        file.SetValue(Run, "incense", Incense);
        file.SetValue(Run, "places", _places);
        file.Save(Path);
    }
}

/// <summary>闖關的路線頁：九關走到哪、下一關的場地與目標、還剩幾炷香。</summary>
public partial class TrailMenu(Settings settings, Trail trail) : Panel
{
    public event Action? StartRequested, BackRequested;
    /// <summary>已經從頭來過，整頁要重畫。</summary>
    public event Action? RestartRequested;

    public TrailMenu() : this(new(), new()) { }

    public override void _Ready()
    {
        VBoxContainer box = Ui.Screen(this);
        box.AddChild(Ui.Centered("闖關", 48, Palette.Cinnabar));
        HBoxContainer road = Ui.Row([.. Enumerable.Range(0, Trail.Stages.Length).Select(Stop)]);
        road.AddThemeConstantOverride("separation", 8);
        box.AddChild(road);

        var left = new VBoxContainer();
        left.AddThemeConstantOverride("separation", 12);
        left.AddChild(new ProfessionPicker(settings));
        left.AddChild(Ui.Text(trail.Best == 0 ? "三炷香闖九關，沒過關就燒掉一炷" : $"最多過 {trail.Best} 關{(trail.Clears > 0 ? $"　闖完 {trail.Clears} 次" : "")}", 24, Palette.Jade));

        var right = new VBoxContainer { SizeFlagsVertical = SizeFlags.ShrinkCenter };
        right.AddThemeConstantOverride("separation", 10);
        HBoxContainer heading = Ui.Row(Ui.Text($"第 {trail.Passed + 1} 關", 36, Palette.Cinnabar), Ui.Text(trail.Map.Name, 36, Palette.Ink), new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill }, new Censer(trail.Incense));
        right.AddChild(heading);
        var thumb = new MapCard.Thumb(6, 26);
        thumb.Show(trail.Map);
        right.AddChild(thumb);
        right.AddChild(Ui.Text($"{Trail.Tell(trail.Passed)}過關　{Trail.Players} 人、{Trail.Seconds / 60} 分鐘", 24, Palette.Ink));
        var (twist, how) = Trail.Describe(trail.Now.Twist);
        Label blurb = Ui.Text(twist == "" ? MapCard.Blurb(Maps.All.IndexOf(trail.Map)) : $"特別關：{twist}\n{how}", 24, twist == "" ? Palette.InkSoft : Palette.Cinnabar);
        // 說明最長的比縮圖寬，折行才不會把紙牌撐大；留好兩行，換關時版面不變
        (blurb.AutowrapMode, blurb.CustomMinimumSize) = (TextServer.AutowrapMode.Arbitrary, new(0, 60));
        right.AddChild(blurb);

        HBoxContainer body = Ui.Row(left, right);
        body.AddThemeConstantOverride("separation", 32);
        box.AddChild(body);

        Button start = Ui.Dress(Ui.Button("出發", () => Go(StartRequested)), Ui.Look.Main);
        start.CustomMinimumSize = new(320, 0);
        HBoxContainer row = Ui.Row(Ui.Button("返回", () => Go(BackRequested)));
        if (trail.Passed > 0 || trail.Incense < Trail.Sticks)
        {
            Button again = null!;
            bool sure = false;
            // 進度救不回來，要按兩次
            again = Ui.Button("從頭來過", () =>
            {
                if (!sure) { (sure, again.Text) = (true, "確定？"); return; }
                trail.Restart();
                RestartRequested?.Invoke();
            });
            row.AddChild(again);
        }
        row.AddChild(start);
        box.AddChild(row);
        start.GrabFocus();
    }

    /// <summary>路上的一站：過了的蓋章，下一關襯金色。</summary>
    private PanelContainer Stop(int i)
    {
        bool done = i < trail.Passed, next = i == trail.Passed;
        var words = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        words.AddThemeConstantOverride("separation", 0);
        HBoxContainer top = Ui.Row(Ui.Text(done ? "過" : $"{i + 1}", 36, done || next ? Palette.Cinnabar : Palette.InkSoft));
        top.AddThemeConstantOverride("separation", 4);
        // 特別關畫出多了什麼，還沒走到就知道前面有好玩的
        if (Trail.Stages[i].Twist.HasFlag(Trail.Twist.Bags)) top.AddChild(Ui.Picture(Art.Icon(Trick.None)));
        if (Trail.Stages[i].Twist.HasFlag(Trail.Twist.Bombs)) top.AddChild(Ui.Picture(Art.Icon(Art.Item.Firecracker)));
        words.AddChild(top);
        words.AddChild(Ui.Centered(BotTuning.All[(int)Trail.Stages[i].Level].Name, 24, next ? Palette.Ink : Palette.InkSoft));
        words.AddChild(Ui.Centered(Trail.Goal(Trail.Stages[i].Need), 24, next ? Palette.Ink : Palette.InkSoft));
        PanelContainer stop = Ui.Plate(words, next ? "card" : "inset", 8);
        stop.CustomMinimumSize = new(116, 0);
        if (next) stop.SelfModulate = new Color("ffe2a0");
        return stop;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!PlayerInput.IsBack(e)) return;
        GetViewport().SetInputAsHandled();
        Go(BackRequested);
    }

    private void Go(Action? action)
    {
        settings.Save();
        action?.Invoke();
    }

    /// <summary>香爐：還在的香頂端亮著，燒掉的只剩一截。</summary>
    private partial class Censer(int left) : Control
    {
        private const int Dot = 3;
        private float _time;

        public Censer() : this(Trail.Sticks) { }

        public override void _Ready() => (CustomMinimumSize, SizeFlagsVertical, MouseFilter) = (new(20 * Dot, 14 * Dot), SizeFlags.ShrinkCenter, MouseFilterEnum.Ignore);

        public override void _Process(double delta)
        {
            _time += (float)delta;
            QueueRedraw();
        }

        public override void _Draw()
        {
            void Box(int x, int y, int w, int h, Color c) => DrawRect(new Rect2(x * Dot, y * Dot, w * Dot, h * Dot), c);
            for (int i = 0; i < Trail.Sticks; i++)
            {
                int x = 4 + i * 5;
                if (i >= left) { Box(x, 8, 1, 2, Palette.InkSoft); continue; }
                Box(x, 2, 1, 8, Palette.Cinnabar);
                Box(x, 1, 1, 1, Palette.Gold.Lightened(.25f + .25f * Mathf.Sin(_time * 4 + i * 2)));
                // 一縷煙，左右飄
                Box(x + (int)Mathf.Round(Mathf.Sin(_time * 2 + i)), 0, 1, 1, new Color(Palette.InkSoft, .5f));
            }
            Box(1, 10, 18, 1, Palette.Ink);
            Box(2, 11, 16, 2, Palette.Gold.Darkened(.25f));
            Box(3, 13, 2, 1, Palette.Ink);
            Box(15, 13, 2, 1, Palette.Ink);
        }
    }
}
