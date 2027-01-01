using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>單機出戰前的準備：左邊選職業與人數、時間、電腦，右邊看圖選場地。</summary>
public partial class SoloMenu(Settings settings) : Panel
{
    private const int Columns = 4, Rows = 5, Gap = 4;
    private readonly Label _place = Ui.Text("", 24, Palette.Cinnabar), _blurb = Ui.Text("", 24, Palette.InkSoft);

    /// <summary>以前打出的成績，跟著選的場地、時間與電腦變。</summary>
    private ProfessionPicker _picker = null!;
    private readonly Label _record = Ui.Text("", 24, Palette.Jade);
    /// <summary>今日場地上好友拿過的最高氣運，選到那格才顯示。</summary>
    private readonly Label _rivals = Ui.Text("", 24, Palette.InkSoft);
    private TwistMenu? _twistMenu;
    private readonly Dictionary<(int Seconds, BotLevel Level), string> _known = [];
    /// <summary>讀今日場地上自己與好友的成績。</summary>
    public Func<ArenaMap, int, BotLevel, Task<DailyScore[]>>? Scores { private get; init; }
    private int _shown;
    private readonly ArenaDraft?[] _own = [.. Enumerable.Range(0, ArenaStore.Slots).Select(ArenaStore.Load)];
    /// <summary>自己畫的場地有哪些機關。滑鼠或手把每經過一格都要說明一次，別每次都重排整張場地。</summary>
    private readonly string?[] _gimmicks = new string?[ArenaStore.Slots];
    private Button _edit = null!, _delete = null!, _feat = null!, _skip = null!, _sky = null!;
    private bool _sure;
    /// <summary>剛從新手的設定換回一般的，說一聲；動過任何選項就不再提。</summary>
    private bool _grown;
    private readonly Dictionary<string, BotLevel> _wins = SoloRecords.Wins();
    private readonly HashSet<string> _feats = SoloRecords.Feats(), _experts = SoloRecords.Masteries();
    /// <summary>今日差事要去使出絕活的場地。</summary>
    private readonly ArenaMap? _wanted = Errands.WantedPlace();
    private readonly Festival? _feast = Festival.On(DateOnly.FromDateTime(DateTime.Now));
    private readonly MapCard.Thumb[] _cells = new MapCard.Thumb[ArenaStore.Slots], _places = new MapCard.Thumb[Maps.All.Count];

    public event Action? StartRequested, TrailRequested, CouchRequested, BackRequested;
    /// <summary>打開第幾格自訂場地的編輯器。</summary>
    public event Action<int>? EditRequested;

    public SoloMenu() : this(new()) { }

    public override void _Ready()
    {
        _grown = settings.Ease();
        // 上次開了新的一格卻沒畫完
        // 按了「畫新的」卻什麼都沒畫就回來，換回原本選的那張
        if (ArenaStore.Slot(settings.Map) is { } empty && _own[empty] == null) settings.Map = _before ?? -1;
        _before = null;
        VBoxContainer box = Ui.Screen(this);
        // 這一頁最高，間距縮小才不會超出畫面
        box.AddThemeConstantOverride("separation", 8);
        box.AddChild(Ui.Centered("單機對戰", 48, Palette.Cinnabar));

        var left = new VBoxContainer();
        left.AddThemeConstantOverride("separation", 6);
        left.AddChild(Ui.Text("職業", 24, Palette.Cinnabar));
        left.AddChild(_picker = new ProfessionPicker(settings));
        string Played() => $"玩法：{Twists.All[(int)settings.Twist].Name}";
        Button twist = null!;
        // 同一幀按兩下（觸控加模擬滑鼠）不疊兩層，否則關掉的順序不對會把焦點留在停用
        twist = Ui.Small(Played(), () =>
        {
            if (IsInstanceValid(_twistMenu)) return;
            AddChild(_twistMenu = new TwistMenu(settings.Twist, chosen =>
            {
                (_grown, settings.Twist, twist.Text) = (false, chosen, $"玩法：{Twists.All[(int)chosen].Name}");
                Recall();
            }));
        });
        _sky = Cycle(SkyText, () => settings.Sky = NextSky());
        // 三欄等寬，和上面的職業牌左右對齊
        Control[] rules = [Ui.Text("對局", 24, Palette.Cinnabar), _sky, twist,
            Cycle(() => Ui.CountText(settings.PlayerCount, settings.Teamed),
                () => { (settings.PlayerCount, settings.Teamed) = RoomSettings.NextFill(settings.PlayerCount, settings.Teamed); settings.Chose(); }),
            Cycle(() => Ui.LengthText(settings.MatchSeconds), () => settings.MatchSeconds = RoomSettings.NextLength(settings.MatchSeconds)),
            Cycle(() => $"電腦：{BotTuning.All[(int)settings.BotLevel].Name}", () => settings.BotLevel = (BotLevel)(((int)settings.BotLevel + 1) % BotTuning.All.Count))];
        var options = new GridContainer { Columns = 3 };
        options.AddThemeConstantOverride("h_separation", 8);
        options.AddThemeConstantOverride("v_separation", 6);
        foreach (Control rule in rules)
        {
            (rule.CustomMinimumSize, rule.SizeFlagsHorizontal) = (new(196, 0), SizeFlags.ExpandFill);
            options.AddChild(rule);
        }
        left.AddChild(options);
        left.AddChild(_record);
        left.AddChild(_rivals);

        var right = new VBoxContainer();
        right.AddThemeConstantOverride("separation", 6);
        // 選到的名字和標題同一行，省下的高度多放一列場地
        HBoxContainer heading = Ui.Row(Ui.Text("場地", 24, Palette.Cinnabar), _place);
        (heading.Alignment, _place.LabelSettings.FontColor) = (BoxContainer.AlignmentMode.Begin, Palette.Ink);
        heading.AddThemeConstantOverride("separation", 16);
        right.AddChild(heading);
        var grid = new GridContainer { Columns = Columns };
        grid.AddThemeConstantOverride("h_separation", 4);
        grid.AddThemeConstantOverride("v_separation", Gap);
        var group = new ButtonGroup();
        grid.AddChild(MapButton(-1, group));
        grid.AddChild(MapButton(ArenaStore.Daily, group));
        grid.AddChild(MapButton(ArenaStore.Fresh, group));
        for (int i = 0; i < Maps.All.Count; i++) grid.AddChild(MapButton(i, group));
        for (int i = 0; i < ArenaStore.Slots; i++)
            if (_own[i] != null) grid.AddChild(MapButton(ArenaStore.MapOf(i), group));
        // 頁面高度只放得下五列，再多就捲動，選到哪裡捲到哪裡
        var scroll = new ScrollContainer { FollowFocus = true, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        scroll.AddChild(grid);
        float row = grid.GetChild<Control>(0).CustomMinimumSize.Y + Gap;
        bool more = grid.GetChildCount() > Columns * Rows;
        // 多露出半個間距與下一列的上緣，看得出下面還有
        scroll.CustomMinimumSize = new(grid.GetCombinedMinimumSize().X + (more ? 12 : 0), row * Rows - Gap + (more ? 18 : 0));
        // 不必捲動時不裁切，選取框才不會少一邊
        scroll.ClipContents = more;
        right.AddChild(scroll);
        // 版面排好、捲動範圍出來之後才捲得到；只在剛打開時捲一次
        Button chosen = grid.GetChildren().Cast<Button>().First(b => b.ButtonPressed);
        scroll.GetVScrollBar().Connect(Godot.Range.SignalName.Changed, Callable.From(() => scroll.EnsureControlVisible(chosen)), (uint)(ConnectFlags.OneShot | ConnectFlags.Deferred));
        // 每張圖的說明長短不同，留好兩行才不會推擠版面
        (_blurb.AutowrapMode, _blurb.CustomMinimumSize) = (TextServer.AutowrapMode.Arbitrary, new(0, 60));
        right.AddChild(_blurb);
        // 放在標題列右端；選到自己做的場地是編輯它，不然就是畫一張新的。刪除鍵的位置一直留著，版面不會跳動
        heading.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        heading.AddChild(_edit = Ui.Small("編輯", Edit));
        heading.AddChild(_delete = Ui.Small("刪除", Delete));
        // 內建的場地不能刪，同一個位置改放絕活的示範
        heading.AddChild(_feat = Ui.Small("看絕活", () => AddChild(new FeatMenu(settings.Map == ArenaStore.Daily ? _today!.Build() : Maps.All[settings.Map]))));
        heading.AddChild(_skip = Ui.Small("", Skip));
        heading.MoveChild(_skip, _edit.GetIndex());
        _skip.CustomMinimumSize = _edit.CustomMinimumSize = _delete.CustomMinimumSize = _feat.CustomMinimumSize = new(96, 0);
        Describe(settings.Map);
        ShowEdit();
        ShowSky();

        HBoxContainer body = Ui.Row(left, right);
        body.AddThemeConstantOverride("separation", 28);
        box.AddChild(body);
        Button start = Ui.Dress(Ui.Button("開始", () => { if (settings.Map is ArenaStore.Fresh or ArenaStore.Daily) _blurb.Text = "正在排場地，馬上就好……"; Go(StartRequested); }), Ui.Look.Main);
        start.CustomMinimumSize = new(320, 0);
        HBoxContainer actions = Ui.Row(Ui.Button("返回", () => Go(BackRequested)), Ui.Button($"闖關 {new Trail().Passed}/{Trail.Stages.Length}", () => Go(TrailRequested)), start);
        // 手機上兩個人擠不下同一個畫面
        if (!Handheld.Is) { actions.AddChild(Ui.Button("多人同機", () => Go(CouchRequested))); actions.MoveChild(actions.GetChild(-1), 2); }
        box.AddChild(actions);
        start.GrabFocus();
    }

    /// <summary>每按一次換下一個選項的按鈕。</summary>
    private Button Cycle(Func<string> text, Action next)
    {
        Button b = null!;
        b = Ui.Small(text(), () => { _grown = false; next(); b.Text = text(); Recall(); });
        // 字數會變，留好最長的寬度
        b.CustomMinimumSize = new(192, 0);
        return b;
    }

    /// <summary>選的是自己畫的場地，而且畫的時候就指定了天候。</summary>
    private Weather? Fixed => ArenaStore.Slot(settings.Map) is { } slot && _own[slot] is { Sky: not null } draft ? Skies.On(draft.Build()) : null;

    /// <summary>選好的場地會有的天候；還不知道會抽到哪張時全部都能選。</summary>
    private Weather[] Skylines => settings.Map == ArenaStore.Daily ? [_todayMap is { } today ? Skies.Daily(today) : Weather.Usual] : Fixed is { } sky ? [sky] : settings.Map >= 0 ? [Weather.Usual, .. Skies.Of(Maps.All[settings.Map])] : Enum.GetValues<Weather>();

    /// <summary>指定的天候這張場地沒有時，打起來就是平常的樣子，照實寫；今日場地大家都一樣，不能挑。</summary>
    private string SkyText() => $"天候：{(Skylines.Length == 1 ? Skies.NameOf(Skylines[0]) : settings.Sky is { } sky ? Skies.NameOf(Skylines.Contains(sky) ? sky : Weather.Usual) : "隨機")}";

    private Weather? NextSky()
    {
        if (settings.Sky is not { } sky) return Weather.Usual;
        int next = Math.Max(0, Array.IndexOf(Skylines, sky)) + 1;
        return next < Skylines.Length ? Skylines[next] : null;
    }

    private void ShowSky() => (_sky.Text, _sky.Disabled) = (SkyText(), Skylines.Length == 1);

    private MapCard.Thumb _todayCell = null!;
    private ArenaDraft? _today;
    private ArenaMap? _todayMap;

    public override void _Process(double delta)
    {
        // 今日場地在背景排，排好了才畫得出縮圖
        if (_today != null || FreshArena.Today() is not { IsCompletedSuccessfully: true, Result: { } draft }) return;
        _today = draft;
        ArenaMap map = _todayMap = draft.Build();
        int known = SoloRecords.FeatTimes(SoloRecords.Today);
        (_todayCell.Skilled, _todayCell.Expert) = (known > 0, known >= Feat.Mastery(map));
        _todayCell.Show(map);
        ShowSky();
        ShowEdit();
        if (_shown == ArenaStore.Daily) Describe(_shown);
    }

    private Button MapButton(int index, ButtonGroup group)
    {
        var thumb = new MapCard.Thumb(2, 26) { Position = new(4, 4), Mark = index switch { ArenaStore.Fresh => "新", ArenaStore.Daily => "今", < -1 => "+", _ => "?" }, Seal = Seal(index), Skilled = index >= 0 && _feats.Contains(Maps.All[index].Name), Expert = index >= 0 && _experts.Contains(Maps.All[index].Name), Reason = index < 0 ? "" : Maps.All[index].Name == _feast?.Map ? _feast.Name : Maps.All[index] == _wanted ? "差事" : "" };
        thumb.Show(index >= 0 ? Maps.All[index] : ArenaStore.Slot(index) is { } slot ? _own[slot]?.Build() : null);
        if (ArenaStore.Slot(index) is { } own) _cells[own] = thumb;
        if (index == ArenaStore.Daily) _todayCell = thumb;
        if (index >= 0) (_places[index] = thumb).Skipped = settings.Skipped.Contains(Maps.All[index].Name);
        Button b = Ui.Button("", () => { _grown = false; settings.Map = index; settings.Chose(); Describe(index); ShowEdit(); ShowSky(); });
        // 還沒選，移上去就先看得到名字與說明
        // 手指可能只是按著捲動清單，不算在看這一張
        void Peek() { if (!PlayerInput.UsingTouch) Describe(index); }
        b.FocusEntered += Peek;
        b.MouseEntered += Peek;
        b.FocusExited += () => Describe(settings.Map);
        b.MouseExited += () => Describe(settings.Map);
        b.CustomMinimumSize = thumb.CustomMinimumSize + new Vector2(8, 8);
        (b.ToggleMode, b.ButtonGroup, b.ButtonPressed) = (true, group, settings.Map == index);
        b.AddThemeStyleboxOverride("normal", Ui.Box(Colors.Transparent, 0));
        b.AddThemeStyleboxOverride("hover", Ui.Box(Palette.PaperShade, 0));
        b.AddThemeStyleboxOverride("pressed", Ui.Box(Palette.Jade, 0));
        b.AddThemeStyleboxOverride("hover_pressed", Ui.Box(Palette.Jade, 0));
        b.AddChild(thumb);
        return b;
    }

    /// <summary>贏過的場地蓋上電腦難度的頭一個字，看得出哪張還沒贏、哪張可以再挑戰更難的；今日場地排好後和別張縮圖長得一樣，也蓋個字。</summary>
    private string Seal(int index) => index == ArenaStore.Daily ? "今" : index >= 0 && _wins.TryGetValue(Maps.All[index].Name, out BotLevel level) ? BotTuning.All[(int)level].Name[..1] : "";

    /// <summary>第一個還沒用的格子；都滿了就是 -1。</summary>
    private int Blank => Array.IndexOf(_own, null);

    /// <summary>開新場地之前選的那張。頁面回來時是新做的，所以放在這裡。</summary>
    private static int? _before;

    private void Edit()
    {
        int slot = ArenaStore.Slot(settings.Map) ?? Blank;
        _before = ArenaStore.Slot(settings.Map) == null ? settings.Map : null;
        // 畫好回來時就選在新的這一張
        settings.Map = ArenaStore.MapOf(slot);
        Go(() => EditRequested?.Invoke(slot));
    }

    private void ShowEdit()
    {
        int? slot = ArenaStore.Slot(settings.Map);
        _edit.Text = slot is { } own && _own[own] != null ? "編輯" : "畫新的";
        (_edit.Modulate, _edit.Disabled) = slot != null || Blank >= 0 ? (Colors.White, false) : (Colors.Transparent, true);
        (_delete.Modulate, _delete.Disabled) = slot is { } s && _own[s] != null ? (Colors.White, false) : (Colors.Transparent, true);
        (_sure, _delete.Text) = (false, "刪除");
        _feat.Visible = settings.Map >= 0 || settings.Map == ArenaStore.Daily;
        _feat.Disabled = settings.Map == ArenaStore.Daily && _today == null;
        _delete.Visible = !_feat.Visible;
        _skip.Visible = settings.Map >= 0;
        if (_skip.Visible) _skip.Text = settings.Skipped.Contains(Maps.All[settings.Map].Name) ? "要抽" : "不抽";
    }

    /// <summary>選「隨機」時要不要抽到這張場地。</summary>
    private void Skip()
    {
        string name = Maps.All[settings.Map].Name;
        bool skip = settings.Skipped.Add(name);
        if (!skip) settings.Skipped.Remove(name);
        _places[settings.Map].Skipped = skip;
        // 手機上可能直接把遊戲滑掉，不會經過「返回」或「開始」
        settings.Save();
        ShowEdit();
        _blurb.Text = skip ? "選「隨機」時不會再抽到這張" : "選「隨機」時又會抽到這張了";
    }

    /// <summary>刪了救不回來，要按兩次。</summary>
    private void Delete()
    {
        if (!_sure) { (_sure, _delete.Text) = (true, "確定？"); return; }
        int slot = ArenaStore.Slot(settings.Map)!.Value;
        ArenaStore.Delete(slot);
        (_own[slot], _gimmicks[slot]) = (null, null);
        _cells[slot].Show(null);
        ShowEdit();
        ShowSky();
        Describe(settings.Map);
        _edit.GrabFocus();
    }

    private void Describe(int map)
    {
        _shown = map;
        Recall();
        if (ArenaStore.Slot(map) is { } slot)
        {
            _place.Text = _own[slot] is { Name: not "" } draft ? draft.Name : ArenaEditor.NameOf(slot);
            _blurb.Text = _own[slot] is { } kept ? $"{_gimmicks[slot] ??= MapCard.Gimmicks(kept.Build())}\n按「編輯」就能改" : "這一格空出來了，按「畫新的」就能再畫一張";
            return;
        }
        if (map == ArenaStore.Fresh)
        {
            (_place.Text, _blurb.Text) = ("全新場地", "每一局都現排一張沒人玩過的場地");
            return;
        }
        if (map == ArenaStore.Daily)
        {
            (_place.Text, _blurb.Text) = ("今日場地", "每天一張，大家拿到的都一樣，和朋友比誰拿得多");
            if (_today is not { } d || _todayMap is not { } today) return;
            (_place.Text, _blurb.Text) = ($"今日場地「{d.Name}」", $"每天一張，{MapCard.Gimmicks(today)}\n絕活：{Feat.How(today)}");
            return;
        }
        _place.Text = map < 0 ? "隨機" : Maps.All[map].Name;
        _blurb.Text = map < 0 ? $"每一局隨機挑一張場地{(Maps.All.Count(m => settings.Skipped.Contains(m.Name)) is > 0 and var some ? some < Maps.All.Count ? $"，跳過 {some} 張" : "；全都不抽，只好照挑" : "")}\n絕活學會 {_feats.Count}／{Maps.All.Count} 招{(_experts.Count > 0 ? $"，練熟 {_experts.Count} 招" : "")}"
            : $"{MapCard.Blurb(map)}\n{(Maps.All[map] == _wanted ? "差事" : "絕活")}：{Feat.How(Maps.All[map])}";
    }

    private void Recall()
    {
        _picker.Drawn = settings.Twist == Twist.Lots && _shown != ArenaStore.Daily;
        _record.Text = SoloRecords.Tell(_shown == ArenaStore.Daily ? SoloRecords.Today : _shown < 0 ? null : Maps.All[_shown].Name, settings.MatchSeconds, settings.BotLevel);
        if (settings.Twist != Twist.None)
            _record.Text = _shown == ArenaStore.Daily ? "今日場地一律用一般玩法，才好比較" : $"{Twists.All[(int)settings.Twist].How}；不留紀錄";
        if (settings.Eased && settings.Twist == Twist.None) _record.Text = "第一次玩，先從四個人打起";
        // 有特別玩法時那行要說不留紀錄，不能蓋掉
        if (_grown && settings.Twist == Twist.None) _record.Text = "都會了，換八個人、隨機場地試試；人數可以改";
        _rivals.Text = "";
        if (_shown != ArenaStore.Daily || _today == null || Scores == null) return;
        var now = (settings.MatchSeconds, settings.BotLevel);
        if (_known.TryGetValue(now, out string? known)) _rivals.Text = known;
        else Ask(now);
    }

    private async void Ask((int Seconds, BotLevel Level) rules)
    {
        // 先記著，移來移去時不會重複問
        _known[rules] = "";
        DailyScore[] scores = await Scores!(_today!.Build(), rules.Seconds, rules.Level);
        if (!IsInstanceValid(this) || scores.Length == 0) return;
        _known[rules] = "今天的好友：" + string.Join("、", scores.Where(s => !s.Me).Take(3).Select(s => $"{s.Name} {s.Luck}"));
        Recall();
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
}
