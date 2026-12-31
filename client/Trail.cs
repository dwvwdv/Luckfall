using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>
/// 單機闖關：連過九關，電腦愈來愈強、要求的名次愈來愈高。三炷香，沒過關就燒掉一炷，燒完從頭來。
/// 進度存在這台裝置，隨時可以離開再接著闖；最遠紀錄與闖完次數會加上同一個帳號在別台裝置的。
/// </summary>
public sealed class Trail
{
    /// <param name="Level">電腦多強。</param>
    /// <param name="Need">前幾名才過關。</param>
    /// <param name="Twist">這一關的特別玩法。</param>
    public readonly record struct Stage(BotLevel Level, int Need, Twist Twist = Twist.None);

    public static readonly Stage[] Stages =
    [
        new(BotLevel.Easy, 4), new(BotLevel.Easy, 3), new(BotLevel.Easy, 2, Twist.Bags),
        new(BotLevel.Normal, 5), new(BotLevel.Normal, 4), new(BotLevel.Normal, 3, Twist.Bombs),
        new(BotLevel.Hard, 4), new(BotLevel.Hard, 3), new(BotLevel.Hard, 1, Twist.Both),
    ];
    public const int Players = MatchSim.MaxPlayers, Seconds = 120, Sticks = 3;
    private const string Run = "run", Total = "total";

    private string[] _places;
    private const string AlonePath = "user://trail.cfg";
    private string Path => Pair ? "user://trail2.cfg" : AlonePath;

    /// <summary>多人同機一起闖，其中一個進名次就過關。進度另外存，不和一個人的混在一起，也不同步到別台裝置。</summary>
    public bool Pair { get; }

    /// <summary>已經過了幾關。</summary>
    public int Passed { get; private set; }
    /// <summary>還剩幾炷香；開打時先點掉一炷，過關才還回來，所以中途離開也算沒過。</summary>
    public int Incense { get; private set; }
    /// <summary>最多過了幾關，與九關全過幾次。</summary>
    public int Best { get; private set; }
    public int Clears => _clears + (Pair ? 0 : Elsewhere.Sum("trail", Total, "clears"));
    private int _clears;

    public bool Over => Passed >= Stages.Length || Incense <= 0;
    public Stage Now => Stages[Math.Min(Passed, Stages.Length - 1)];
    /// <summary>第幾關對應的場地（只讀不改進度）。</summary>
    // 改版後場地可能換了名字
    public ArenaMap MapAt(int stage) => Maps.All.FirstOrDefault(m => m.Name == _places[Math.Clamp(stage, 0, _places.Length - 1)]) ?? Maps.Courtyard;
    public ArenaMap Map => MapAt(Passed);

    /// <summary>讀出上次的進度，沒闖過或闖完了就是新的一輪。</summary>
    /// <param name="unfinished">上一關打到一半被系統關掉，先把點掉的那炷香還回來。</param>
    public Trail(bool pair = false, bool unfinished = false)
    {
        Pair = pair;
        var file = new ConfigFile();
        // 讀不到就當作第一次
        file.Load(Path);
        (Best, _clears) = (Math.Max(file.GetValue(Total, "best", 0).AsInt32(), pair ? 0 : Elsewhere.Most("trail", Total, "best")), file.GetValue(Total, "clears", 0).AsInt32());
        Passed = Math.Clamp(file.GetValue(Run, "passed", 0).AsInt32(), 0, Stages.Length);
        Incense = Math.Clamp(file.GetValue(Run, "incense", 0).AsInt32() + (unfinished ? 1 : 0), 0, Sticks);
        _places = file.GetValue(Run, "places", System.Array.Empty<string>()).AsStringArray();
        if (Over || _places.Length != Stages.Length) Restart();
        else if (unfinished) Save();
    }

    /// <summary>最遠闖到第幾關，別台裝置的也算。只讀檔，不像建構時那樣會重抽打完的這一輪。</summary>
    public static int SavedBest()
    {
        var file = new ConfigFile();
        file.Load(AlonePath);
        return Math.Max(file.GetValue(Total, "best", 0).AsInt32(), Elsewhere.Most("trail", Total, "best"));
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
            if (Passed == Stages.Length) _clears++;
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
    /// <summary>這一關怎麼算過：只寫「前 4 名」看起來像在說對手。</summary>
    public static string Tell(int stage) => $"{BotTuning.All[(int)Stages[stage].Level].Name}電腦，{Goal(Stages[stage].Need)}過關";

    private void Save()
    {
        var file = new ConfigFile();
        file.SetValue(Total, "best", Best);
        file.SetValue(Total, "clears", _clears);
        file.SetValue(Run, "passed", Passed);
        file.SetValue(Run, "incense", Incense);
        file.SetValue(Run, "places", _places);
        file.Store(Path);
    }
}

/// <summary>闖關的路線頁：九關走到哪、下一關的場地與目標、還剩幾炷香；點選任一關可預覽場地與看絕活。</summary>
public partial class TrailMenu(Settings settings, Trail trail) : Panel
{
    private const int RightWidth = 480;
    private readonly StyleBox _card = Ui.Skin("card", 8), _inset = Ui.Skin("inset", 8);
    private readonly PanelContainer[] _stops = new PanelContainer[Trail.Stages.Length];
    private readonly Button[] _covers = new Button[Trail.Stages.Length];
    private readonly HashSet<string> _feats = SoloRecords.Feats(), _experts = SoloRecords.Masteries();
    private readonly Label _stage = Ui.Text("", 36, Palette.Cinnabar), _place = Ui.Text("", 36, Palette.Ink),
        _tag = Ui.Text("", 24, Palette.InkSoft), _info = Ui.Text("", 24, Palette.Ink), _blurb = Ui.Text("", 24, Palette.InkSoft);
    private readonly MapCard.Thumb _thumb = new(6, 24) { SizeFlagsHorizontal = SizeFlags.ShrinkCenter };
    private Button _start = null!;
    private int _shown;

    public event Action? StartRequested, BackRequested;
    /// <summary>已經從頭來過，整頁要重畫。</summary>
    public event Action? RestartRequested;

    public TrailMenu() : this(new(), new()) { }

    public override void _Ready()
    {
        VBoxContainer box = Ui.Screen(this);
        // 手機上的按鈕比較高，用預設的間隔會超出畫面
        box.AddThemeConstantOverride("separation", 8);
        box.AddChild(Ui.Centered("闖關", 48, Palette.Cinnabar));
        HBoxContainer road = Ui.Row([.. Enumerable.Range(0, Trail.Stages.Length).Select(Stop)]);
        road.AddThemeConstantOverride("separation", 8);
        box.AddChild(road);

        var left = new VBoxContainer();
        left.AddThemeConstantOverride("separation", 12);
        left.AddChild(new ProfessionPicker(settings));
        HBoxContainer record = Ui.Row(Ui.Text(trail.Best == 0 ? "三炷香闖九關，沒過關就燒掉一炷" : $"最多過 {trail.Best} 關{(trail.Clears > 0 ? $"　闖完 {trail.Clears} 次" : "")}", 24, Palette.Jade));
        record.Alignment = BoxContainer.AlignmentMode.Begin;
        if (trail.Clears > 0) record.AddChild(Ui.Link("▶ 看謝幕", () => AddChild(new Encore([(settings.Profession, (Career.Suits(settings) >> (int)settings.Profession & 1) != 0)], trail.Clears))));
        left.AddChild(record);

        // 固定右欄寬度，切換到最長場地名加上「（之後）」時版面也不會跳動
        var right = new VBoxContainer { SizeFlagsVertical = SizeFlags.ShrinkCenter, CustomMinimumSize = new(RightWidth, 0) };
        right.AddThemeConstantOverride("separation", 10);
        _tag.SizeFlagsVertical = SizeFlags.ShrinkEnd;
        HBoxContainer heading = Ui.Row(_stage, _place, _tag, new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill }, new Censer(trail.Incense));
        heading.AddThemeConstantOverride("separation", 8);
        right.AddChild(heading);
        right.AddChild(_thumb);
        Button feat = Ui.Small("看絕活", () => AddChild(new FeatMenu(trail.MapAt(_shown))));
        feat.CustomMinimumSize = new(96, 0);
        HBoxContainer meta = Ui.Row(_info, new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill }, feat);
        meta.AddThemeConstantOverride("separation", 8);
        right.AddChild(meta);
        // 說明最長的比縮圖寬，折行才不會把紙牌撐大；留好兩行，換關時版面不變
        (_blurb.AutowrapMode, _blurb.CustomMinimumSize) = (TextServer.AutowrapMode.Arbitrary, new(RightWidth, 68));
        right.AddChild(_blurb);

        HBoxContainer body = Ui.Row(left, right);
        body.AddThemeConstantOverride("separation", 32);
        box.AddChild(body);

        _start = Ui.Dress(Ui.Button("出發", () => Go(StartRequested)), Ui.Look.Main);
        _start.CustomMinimumSize = new(320, 0);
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
        row.AddChild(_start);
        box.AddChild(row);
        ShowStage(trail.Passed);
        // 九站一路接著選；讓引擎自己找的話，底下的按鈕有時比隔壁那站近，會跳過去
        for (int i = 1; i < _covers.Length; i++)
        {
            _covers[i].FocusNeighborLeft = _covers[i].GetPathTo(_covers[i - 1]);
            _covers[i - 1].FocusNeighborRight = _covers[i - 1].GetPathTo(_covers[i]);
        }
        _start.GrabFocus();
    }

    /// <summary>預覽第幾關的場地與目標；只看畫面，不改闖關進度。</summary>
    private void ShowStage(int stage)
    {
        _shown = Math.Clamp(stage, 0, Trail.Stages.Length - 1);
        int current = Math.Min(trail.Passed, Trail.Stages.Length - 1);
        ArenaMap map = trail.MapAt(_shown);
        _stage.Text = $"第 {_shown + 1} 關";
        _place.Text = map.Name;
        _tag.Text = _shown == current ? "" : _shown < current ? "（已過）" : "（之後）";
        _thumb.Skilled = _feats.Contains(map.Name);
        _thumb.Expert = _experts.Contains(map.Name);
        _thumb.Show(map);
        _info.Text = $"{Trail.Tell(_shown)}　{Trail.Players} 人 {Trail.Seconds / 60} 分鐘";
        var (twist, how) = Twists.All[(int)Trail.Stages[_shown].Twist];
        _blurb.Text = how == "" ? MapCard.Blurb(Maps.All.IndexOf(map)) : $"特別關：{twist}\n{how}";
        _blurb.LabelSettings.FontColor = how == "" ? Palette.InkSoft : Palette.Cinnabar;
        _start.Text = _shown == current ? "出發" : $"出發（第 {current + 1} 關）";
        for (int i = 0; i < _stops.Length; i++)
        {
            bool next = i == current, picked = i == _shown;
            _stops[i].AddThemeStyleboxOverride("panel", next || picked ? _card : _inset);
            _stops[i].SelfModulate = next ? new Color("ffe2a0") : picked ? new Color("dfead2") : Colors.White;
        }
    }

    /// <summary>路上的一站：過了的蓋章，下一關襯金色；點一下就能預覽那一關。</summary>
    private PanelContainer Stop(int i)
    {
        bool done = i < trail.Passed, next = i == trail.Passed;
        var words = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        words.AddThemeConstantOverride("separation", 0);
        HBoxContainer top = Ui.Row(Ui.Text(done ? "過" : $"{i + 1}", 36, done || next ? Palette.Cinnabar : Palette.InkSoft));
        top.AddThemeConstantOverride("separation", 4);
        // 特別關畫出多了什麼，還沒走到就知道前面有好玩的
        if (Trail.Stages[i].Twist is Twist.Bags or Twist.Both) top.AddChild(Ui.Picture(Art.Icon(Trick.None)));
        if (Trail.Stages[i].Twist is Twist.Bombs or Twist.Both) top.AddChild(Ui.Picture(Art.Icon(Art.Item.Firecracker)));
        words.AddChild(top);
        words.AddChild(Ui.Centered(BotTuning.All[(int)Trail.Stages[i].Level].Name, 24, next ? Palette.Ink : Palette.InkSoft));
        words.AddChild(Ui.Centered(Trail.Goal(Trail.Stages[i].Need), 24, next ? Palette.Ink : Palette.InkSoft));
        PanelContainer stop = Ui.Plate(words, next ? "card" : "inset", 8);
        stop.CustomMinimumSize = new(116, 0);
        int stage = i;
        _covers[i] = Ui.Cover(stop, () => ShowStage(stage));
        return _stops[i] = stop;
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
