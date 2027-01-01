using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

public partial class Hud : CanvasLayer
{
    private Label _timer = null!, _mode = null!, _center = null!, _own = null!, _place = null!, _gap = null!, _skill = null!, _help = null!, _connection = null!;
    private ProgressBar _cooldown = null!;
    /// <summary>左上角自己的半身像，會跟著場上的自己喊痛或歡呼。</summary>
    private AtlasTexture _portrait = null!;
    private bool _dazed;
    private float _cheer = 1;
    private TextureRect _skillIcon = null!, _trick = null!;
    private BoardRow[] _rows = [];
    private readonly Control _places = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private Control _root = null!;
    /// <summary>分隊時兩隊的總和，紅隊在前。</summary>
    private Label[] _sides = [];
    private TugBar? _tug;
    private Panel? _overlay;
    private Keepsake? _keepsake;
    /// <summary>存成圖片時寫的場地與設定，見 <see cref="Keepsake.Place"/>。</summary>
    public string Place { private get; init; } = "";
    private PanelContainer _strip = null!, _covered = null!;
    private const int PraiseTicks = MatchConfig.TickRate;
    private int _praiseTicks;
    private string _praise = "";
    private float _pop, _tick, _introLeft;
    /// <summary>倒數時介紹這一局的場地，開打後淡出。</summary>
    private PanelContainer _intro = null!;
    /// <summary>時辰到之後停留幾秒才翻結算。</summary>
    private const float LastLook = 1.2f;
    private int _localId, _connectionTicks, _fullTicks, _refreshes;
    /// <summary>操作說明開場顯示這麼久後收起，免得擋住地面上的人；開選單時會再出現。</summary>
    private const int HelpTicks = 20 * MatchConfig.TickRate;
    /// <summary>結算後過這麼久按鈕才有反應，免得還在按跳躍就誤觸重開。</summary>
    private const double ResultDelay = 1;

    /// <summary>這張場地還沒學會的絕活怎麼做；不必提就是空的。</summary>
    public string Feat { private get; set; } = "";
    /// <summary>連線對局不能暫停或重開，選單只留必要選項。</summary>
    public bool Online { get; init; }
    /// <summary>離開前該知道的事，沒有就是空字串。</summary>
    /// <summary>打開邀請好友的那一頁；沒有好友可邀的對局是 null。</summary>
    public Func<InvitePanel>? Invite { private get; init; }
    /// <summary>身邊的人也下場，接手一個電腦；現在不能加時是 null。</summary>
    public Func<(string Text, Action Pressed)?>? Bring { private get; init; }
    public Func<string> LeaveNote { private get; init; } = () => "";
    /// <summary>這場會送到後端，結算時留一行給 <see cref="ShowRecord"/>。</summary>
    public bool Recorded { private get; init; }
    /// <summary>剛在這一局得到的職業稱號與闖關稱號，結算時恭喜；沒有就是空字串。</summary>
    public string Mastered { get; set; } = "";
    /// <summary>這個人帶著的跟班，沒帶是 0。</summary>
    public Func<int, int> PalOf { private get; init; } = _ => 0;
    /// <summary>這一局剛得到的跟班。</summary>
    private int[] Joined { get; set; } = [];
    /// <summary>這一局剛解鎖的跟班。結算記下新稱號之後才問，收集稱號解鎖的那隻才會在同一局說出來。</summary>
    public Func<int[]>? FreshPals { private get; set; }
    /// <summary>這一局剛做完的今日差事，沒有就是空字串。</summary>
    public string Errand { get; set; } = "";
    /// <summary>單機連著幾局太輕鬆或太難時，建議換成哪一種電腦。</summary>
    public BotLevel? Advice { get; set; }
    /// <summary>有 <see cref="Advice"/> 卻放不下那顆按鈕時呼叫，建議就留到下一次。</summary>
    public Action? AdviceUnheard { get; set; }
    /// <summary>照建議換電腦再打一局。</summary>
    public event Action<BotLevel>? LevelRequested;
    private Label? _record;
    /// <summary>那行最寬多少，紙牌才不會比排行表撐得更寬。</summary>
    private const float RecordWidth = 1120;
    /// <summary>後端常比結算畫面還早回覆，先留著，翻出來時再放上去。</summary>
    private string _recordText = "";
    private bool _settled;
    private (int People, Func<Task<string>> Add)? _offer;
    private HBoxContainer? _choices;
    /// <summary>連線結算時這個人要不要再來一局，見 <see cref="NetClient.WantsAgain"/>。</summary>
    public Func<int, bool?> WantsAgain { get; init; } = _ => null;
    /// <summary>沒有下場，畫面跟著別人。</summary>
    public bool Watching { private get; init; }
    /// <summary>重看錄影：操作在畫面外的那一排，這裡不必有按鈕與提示。</summary>
    public bool Rewatching { private get; init; }
    /// <summary>看著這個畫面的人，依 1P、2P 的順序；只有一個人時可以不給。</summary>
    public int[] Us { private get; init; } = [];
    private int Crew => Math.Max(1, Us.Length);
    public Func<int, int> Cooldown { private get; init; } = _ => 0;
    /// <summary>1P 炸到 2P 幾次、2P 炸到 1P 幾次。</summary>
    public Func<IEnumerable<(int From, int To, int Times)>> Exchange { private get; init; } = () => [];
    private CouchPlate[] _plates = [];
    private bool Couch => Crew > 1;
    private bool Ours(int id) => id == _localId || Couch && Us.Contains(id);
    /// <summary>多人同機而且沒有別人。</summary>
    private bool _duel;
    /// <summary>底下那一行整局改寫這個，在大廳邊等邊練習時用。</summary>
    public Func<string>? News { private get; init; }
    public bool Teaching => IsInstanceValid(_coach);
    /// <summary>連線結算時這個人在這間房贏過幾局。</summary>
    public Func<int, int> Wins { get; init; } = _ => 0;
    /// <summary>結算時的系列賽成績。</summary>
    public Func<SeriesInfo> Series { get; init; } = () => SeriesInfo.None;
    /// <summary>連線結算時可以投的下一張場地與票數，見 <see cref="NetClient.NextMaps"/>。</summary>
    public Func<IReadOnlyList<(int Map, int Votes)>> NextMaps { get; init; } = () => [];
    private Action? _refreshAgain;
    public Settings Settings { get; init; } = new();
    /// <summary>結算直接顯示完整結果，供自動截圖使用。</summary>
    public bool Instant { get; init; }
    /// <summary>這一局的最佳一炸，與播放它的方法；播完才翻結算。</summary>
    public Highlight? Highlight { get; init; }
    /// <summary>這一局每次命中的位置，誰炸誰。</summary>
    public Func<IReadOnlyList<(Vec2 Pos, int By, int On)>> Spots { private get; init; } = () => [];
    /// <summary>這局最常炸自己與最常被自己炸的人。</summary>
    public Func<((int Id, int Times)? By, (int Id, int Times)? On)>? Rivals { get; init; }
    /// <summary>這局驚險閃過幾次；太少就不值得寫。</summary>
    public Func<int>? Dodges { private get; init; }
    private const int DodgesWorthTelling = 3;
    /// <summary>這局分身替自己挨了幾次爆竹；只有一次不值得寫。</summary>
    public Func<int>? Fooled { private get; init; }
    public Action<Highlight, Action>? Replay { get; init; }
    /// <summary>再做一份同樣的重播，拍成動圖用。</summary>
    public Func<Highlight, Replay>? Retake { get; init; }
    private Coach? _coach;
    private TouchPad _touch = null!;
    private bool _over;
    /// <summary>見 <see cref="TouchPad.Feed"/>。</summary>
    public void Feed(InputEvent e) => _touch.Feed(e);

    /// <summary>從場地編輯器試玩：暫停與結算都能回去繼續改。</summary>
    public bool Drafting { private get; init; }
    /// <summary>正在闖關；一般的對局是 null。</summary>
    public Trail? Trail { private get; init; }
    /// <summary>這一局的特別玩法，倒數時說明。</summary>
    public Twist Twist { private get; init; }
    /// <summary>自己沒用過這一局的職業，倒數時說明技能。</summary>
    public bool Untried { private get; init; }
    /// <summary>這一關是第幾關、前幾名才過，打完進度就往前走了，所以先記著。</summary>
    private int _stage, _need;

    /// <summary>現排的或朋友做的場地，喜歡可以留下來；不能留的是 null。</summary>
    public ArenaMap? Keep { private get; init; }

    /// <summary>「留下這張場地」；內建場地沒有這個按鈕。</summary>
    private Button? KeepButton()
    {
        if (Keep is not { } map) return null;
        Button b = null!;
        b = Ui.Small("留下這張場地", () => b.Text = ArenaStore.Keep(map));
        b.CustomMinimumSize = new(232, 0);
        b.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;
        return b;
    }

    /// <summary>結算時投給第幾個候選。</summary>
    public event Action<int>? VoteRequested;
    public event Action? RestartRequested, AgainRequested, SetupRequested, MenuRequested, ResumeRequested, ChatRequested;

    private ArenaMap _map = null!;

    public void Setup(ArenaMap map, MatchSnapshot first, int localId)
    {
        _map = map;
        _localId = localId;
        _duel = Couch && first.Players.Length == Crew;
        if (Trail != null) (_stage, _need) = (Trail.Passed + 1, Trail.Now.Need);
        _root = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        _root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AddChild(_root);

        _timer = Ui.Text("5:00", 48, Palette.Ink, Palette.Paper);
        // 寬度固定，倒數到個位數時牌子才不會縮放
        (_timer.HorizontalAlignment, _timer.CustomMinimumSize) = (HorizontalAlignment.Center, new(92, 0));
        // 特別玩法的名字整局掛在時鐘底下，中途加入或只在旁邊看的人才知道
        _mode = Ui.Centered(Twists.All[(int)Twist].Name, 24, Palette.Cinnabar);
        _mode.Visible = Twist != Twist.None;
        var face = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        face.AddThemeConstantOverride("separation", -4);
        face.AddChild(_timer);
        face.AddChild(_mode);
        PanelContainer clock = Ui.Plate(face);
        clock.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterTop, Control.LayoutPresetMode.Minsize, 12);
        clock.GrowHorizontal = Control.GrowDirection.Both;
        _root.AddChild(clock);
        _solid.Add(clock);

        Profession job = first.Players[localId].Profession;
        _own = Ui.Text("", 36, Palette.Cinnabar);
        _place = Ui.Text("", 24, Palette.InkSoft);
        _place.SizeFlagsVertical = Control.SizeFlags.ShrinkEnd;
        _gap = Ui.Text("", 24, Palette.InkSoft);
        _gap.SizeFlagsVertical = Control.SizeFlags.ShrinkEnd;
        // 位數一直在變，先留三位數的寬度，狀態牌才不會忽寬忽窄
        _own.CustomMinimumSize = new(54, 0);
        if (!first.Teamed) (_place.CustomMinimumSize, _gap.CustomMinimumSize) = (new(90, 0), new(72, 0));
        _skill = Ui.Text("", 24, Palette.Ink);
        _skillIcon = Ui.SkillIcon(job);
        _cooldown = new() { ShowPercentage = false, CustomMinimumSize = new(170, 12), MouseFilter = Control.MouseFilterEnum.Ignore };
        _cooldown.AddThemeStyleboxOverride("background", Ui.Box(Palette.Ink, 0));
        StyleBoxFlat fill = Ui.Box(Palette.Jade, 0);
        // 四周露出 2 像素的底色當外框
        fill.SetExpandMarginAll(-2);
        _cooldown.AddThemeStyleboxOverride("fill", fill);
        var bar = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        foreach (Control c in (Control[])[_skill, _cooldown]) bar.AddChild(c);
        HBoxContainer luck = Ui.Row(Ui.Picture(Art.Icon(Art.Item.Coin), 2), _own, _place, _gap), skill = Ui.Row(_skillIcon, bar, _trick = Ui.Picture(Art.Icon(Trick.None), 2));
        var lines = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        lines.AddThemeConstantOverride("separation", 4);
        foreach (HBoxContainer row in (HBoxContainer[])[luck, skill])
        {
            (row.Alignment, row.MouseFilter) = (BoxContainer.AlignmentMode.Begin, Control.MouseFilterEnum.Ignore);
            row.AddThemeConstantOverride("separation", 8);
            lines.AddChild(row);
        }
        _connection = Ui.Text("", 24, Palette.InkSoft);
        _connection.Visible = false;
        lines.AddChild(_connection);
        HBoxContainer status = Ui.Row(Ui.Plate(Ui.Picture(_portrait = Art.Portrait(job, localId), 2), "inset", 8), lines);
        status.MouseFilter = Control.MouseFilterEnum.Ignore;
        status.AddThemeConstantOverride("separation", 12);
        PanelContainer own = Ui.Plate(status);
        own.Position = new(16, 12);
        _root.AddChild(own);
        _solid.Add(own);
        if (Couch)
        {
            // 每個人的一樣大，分在時鐘兩邊；三個人以上時兩塊併在一起
            own.Visible = false;
            _plates = [.. Us.Select((id, seat) => new CouchPlate(id, seat, first.Players[id].Profession, Crew > 2))];
            _solid.AddRange(_plates);
            int near = Crew > 2 ? 2 : 1;
            HBoxContainer left = Ui.Row([.. _plates.Take(near)]), right = Ui.Row([.. _plates.Skip(near)]);
            foreach (HBoxContainer side in (HBoxContainer[])[left, right])
            {
                side.MouseFilter = Control.MouseFilterEnum.Ignore;
                side.AddThemeConstantOverride("separation", 8);
                _root.AddChild(side);
            }
            left.Position = new(16, 12);
            right.SetAnchorsAndOffsetsPreset(_duel ? Control.LayoutPreset.TopRight : Control.LayoutPreset.CenterTop, Control.LayoutPresetMode.Minsize, 12);
            if (_duel) (right.GrowHorizontal, right.OffsetLeft, right.OffsetRight) = (Control.GrowDirection.Begin, -16, -16);
            else (right.OffsetLeft, right.OffsetRight) = (66, 66);
        }

        _center = Ui.Text("", 96, Palette.Cinnabar, Palette.Paper);
        _center.LabelSettings.OutlineSize = 20; // 字的一格是 8 像素，描邊要夠粗才壓得住底下的平台
        _center.HorizontalAlignment = HorizontalAlignment.Center;
        // 放在角色上方，不擋住自己
        _center.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
        _center.OffsetTop = 110;
        _center.GrowHorizontal = Control.GrowDirection.Both;
        _root.AddChild(_center);

        // 抽籤時最想知道的是自己抽到誰；觀戰的人看的是別人，多人同機各有各的牌子
        ProfessionInfo? drawn = Twist == Twist.Lots && !Watching && !Couch ? first.Players[localId].Profession.Info() : null;
        // 有特別玩法時先說玩法，場地的特色玩過就知道
        string About()
        {
            int index = Maps.All.IndexOf(map);
            var (twist, how) = Twists.All[(int)Twist];
            if (drawn != null) how = $"你抽到{drawn.Name}「{drawn.Skill}」";
            string special = Twist == Twist.None ? "" : $"{twist}：{how}";
            // 多人同機時鏡頭拉得遠、牌子也多，只說這一關多了什麼
            if (Couch && Trail != null) special = how;
            if (Trail != null) return $"第 {_stage} 關　{(Couch ? "一人進" : "")}{Trail.Goal(_need)}{(Couch ? "就" : "")}過關{(special == "" ? "" : $"　{special}")}";
            if (Couch && first.Teamed) return Us.All(id => first.Players[id].Team == first.Players[localId].Team) ? $"{CouchPilot.People(Crew)}同隊，比全隊的氣運總和"
                : string.Join("　", ((int[])[Teams.Red, Teams.Blue]).Select(team => $"{Teams.Names[team]} {string.Join("、", Us.Select((id, seat) => (id, seat)).Where(p => first.Players[p.id].Team == team).Select(p => $"{p.seat + 1}P"))}"));
            if (first.Teamed) return $"你是{Teams.Names[first.Players[localId].Team]}，比全隊的氣運總和{(special == "" ? "" : $"　{(drawn != null ? how : twist)}")}";
            return special != "" ? special : index < 0 ? MapCard.Gimmicks(map) : MapCard.Blurb(index);
        }
        HBoxContainer title = Ui.Row(Ui.Text(Skies.Title(map), 36, Palette.Gold), Ui.Text(About(), 24, Palette.Paper));
        title.AddThemeConstantOverride("separation", 18);
        var about = new VBoxContainer();
        about.AddThemeConstantOverride("separation", 0);
        about.AddChild(title);
        // 第一次用的職業先說技能怎麼用，絕活以後再學
        ProfessionInfo mine = first.Players[localId].Profession.Info();
        if (drawn != null || Untried) about.AddChild(Ui.Centered((drawn == null ? $"第一次當{mine.Name}：" : "") + mine.Summary.Replace("；", "\n"), 24, Palette.PaperShade));
        else if (Feat != "") about.AddChild(Ui.Centered($"絕活：{Feat}", 24, Palette.PaperShade));
        var parts = new List<Control> { about };
        if (drawn != null || Untried)
        {
            // 認識新職業時旁邊站著立繪，只取上半身，牌子才不會太高
            AtlasTexture bust = Art.Standing(first.Players[localId].Profession, Palette.Suited(localId, first.Players[localId].Profession));
            bust.Region = new(bust.Region.Position, new(96, 62));
            parts.Insert(0, Ui.Plate(Ui.Picture(bust, 2), "inset", 6));
            about.Alignment = BoxContainer.AlignmentMode.Center;
        }
        if (drawn != null && first.Phase == MatchPhase.Countdown) parts.Insert(0, new LotCup());
        HBoxContainer whole = Ui.Row([.. parts]);
        whole.AddThemeConstantOverride("separation", 14);
        _intro = Ui.Plate(whole, "plate_dark", 16);
        // 自己站在低處就放上面，站在高處就放下面，不擋住自己
        bool high = first.Players[localId].Pos.Y < map.PixelHeight * .7f;
        _intro.SetAnchorsAndOffsetsPreset(high ? Control.LayoutPreset.CenterBottom : Control.LayoutPreset.CenterTop, Control.LayoutPresetMode.Minsize, high ? 56 : 238);
        (_intro.GrowHorizontal, _intro.GrowVertical) = (Control.GrowDirection.Both, high ? Control.GrowDirection.Begin : Control.GrowDirection.End);
        _intro.Visible = first.Phase == MatchPhase.Countdown;
        _root.AddChild(_intro);

        var list = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        PanelContainer board = Ui.Plate(list, "plate", 10);
        board.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopRight, Control.LayoutPresetMode.Minsize, 12);
        board.GrowHorizontal = Control.GrowDirection.Begin;
        list.AddThemeConstantOverride("separation", 0);
        if (first.Teamed)
        {
            _sides = [Ui.Text("", 24, Palette.Team(Teams.Red)), Ui.Text("", 24, Palette.Team(Teams.Blue))];
            HBoxContainer sides = Ui.Row(_sides);
            sides.MouseFilter = Control.MouseFilterEnum.Ignore;
            list.AddChild(sides);
            list.AddChild(_tug = new TugBar());
        }
        else list.AddChild(Ui.Centered(Trail != null ? $"{Trail.Goal(_need)}過關" : "氣運榜", 24, Palette.Cinnabar));
        _rows = [.. first.Players.Select(_ => new BoardRow())];
        // 每人固定一列，名次變動時整列滑過去，所以自己擺位置而不用直排容器
        foreach (BoardRow row in _rows) _places.AddChild(row);
        list.AddChild(_places);
        // 兩個人單挑時，左右兩塊牌子已經寫了氣運與名次
        board.Visible = !_duel;
        _root.AddChild(board);
        _solid.Add(board);

        // 和教學提示同一個位置，代打時教學先收起
        _covered = Ui.Plate(Ui.Centered("電腦代打中，按任一操作鍵接手", 24, Palette.Paper), "plate_dark", 16);
        _covered.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterTop, Control.LayoutPresetMode.Minsize, PlateTop);
        _covered.GrowHorizontal = Control.GrowDirection.Both;
        _covered.Visible = false;
        _root.AddChild(_covered);

        _watched = first.Players[localId].Name;
        _touch = new(job, Watching, Online);
        _touch.MenuRequested += () => ResumeRequested?.Invoke();
        _touch.ChatRequested += () => ChatRequested?.Invoke();
        _root.AddChild(_touch);
        _help = Ui.Text(Help(), 24, Palette.PaperShade);
        PanelContainer strip = _strip = Ui.Plate(_help);
        // 半透明墨條壓在地面圖塊上，只留一行字的高度
        StyleBoxFlat ink = Ui.Box(new Color(Palette.Ink, .82f), 0);
        (ink.ContentMarginLeft, ink.ContentMarginRight, ink.ContentMarginTop, ink.ContentMarginBottom) = (18, 18, 2, 2);
        strip.AddThemeStyleboxOverride("panel", ink);
        strip.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterBottom, Control.LayoutPresetMode.Minsize);
        strip.GrowHorizontal = Control.GrowDirection.Both;
        strip.GrowVertical = Control.GrowDirection.Begin;
        _root.AddChild(strip);
        // 中途加入時不知道整局多長，就不顯示開場字樣
        _fullTicks = first.Phase == MatchPhase.Countdown ? first.TicksLeft : int.MaxValue;
        Refresh(first);
    }

    /// <summary>時鐘、狀態牌與氣運榜：位置固定，後面有人或爆竹時變淡。</summary>
    private readonly List<Control> _solid = [];
    /// <summary>這些牌子在畫面上的範圍。</summary>
    public IReadOnlyList<Rect2> Plates => [.. _solid.Where(p => p.IsVisibleInTree()).Select(p => p.GetGlobalRect())];
    private const float SeeThrough = .35f, FadePerSecond = 5;

    /// <summary>站在最上層時，教學與代打的牌子會蓋住自己，改放到畫面下方；固定的牌子則變淡，看得到後面。</summary>
    /// <param name="others">場上的人與爆竹在畫面上的範圍。</param>
    public void MakeRoom(Rect2 me, IReadOnlyList<Rect2> others)
    {
        _touch.MakeRoom(me, others);
        // 讓開瀏海；轉個方向瀏海就換邊
        var (left, right) = Handheld.SafeSides(GetViewport());
        (_root.OffsetLeft, _root.OffsetRight) = (left, -right);
        foreach (Control plate in _solid) Thin(plate, others, Palette.Paper);
        me.Position -= _root.Position;
        foreach (Control? plate in (Control?[])[_coach, _covered])
        {
            if (plate == null || !IsInstanceValid(plate) || !plate.Visible) continue;
            var top = new Rect2(plate.Position.X, PlateTop, plate.Size);
            // 回到上面要離遠一點才算，免得在邊緣來回跳
            bool low = plate.Position.Y > PlateTop, hidden = top.Grow(low ? 40 : 0).Intersects(me);
            if (hidden != low) plate.Position = new(plate.Position.X, hidden ? PlateLow : PlateTop);
            Thin(plate, others, Palette.Ink);
        }
    }

    /// <summary>後面有人或爆竹時變淡。主要是底牌變淡，字只淡一點，名次與氣運還讀得到。</summary>
    private void Thin(Control plate, IReadOnlyList<Rect2> others, Color outline)
    {
        // 已經變淡的要離遠一點才變回來，免得在邊緣一直閃
        Rect2 area = plate.GetGlobalRect().Grow(plate.SelfModulate.A < 1 ? 12 : 0);
        float before = plate.SelfModulate.A, alpha = Mathf.MoveToward(before, others.Any(r => area.Intersects(r)) ? SeeThrough : 1, FadePerSecond * (float)GetProcessDeltaTime());
        // 變淡的期間每次都描：教學換一步時字是新的
        if (alpha < 1 || before < 1) Trace(plate, alpha < 1, outline);
        (plate.SelfModulate, plate.Modulate) = (new(1, 1, 1, alpha), new(1, 1, 1, (3 + alpha) / 4));
    }

    /// <summary>底牌變淡時，沒有描邊的字補上描邊（深色字用紙色，淺色字用墨色），襯在場地上才讀得到。</summary>
    private static void Trace(Node plate, bool on, Color outline)
    {
        foreach (Node child in plate.GetChildren())
        {
            if (child is Label { LabelSettings: { } look } && look.OutlineSize == (on ? 0 : FadedOutline))
                (look.OutlineSize, look.OutlineColor) = (on ? FadedOutline : 0, outline);
            Trace(child, on, outline);
        }
    }

    private const int FadedOutline = 7;

    /// <summary>時鐘與左上角的狀態牌下方；站在最上層時改用畫面下方。</summary>
    public const int PlateTop = 180;
    private const int PlateLow = 590;
    private int _ticksLeft;
    /// <summary>剩這麼多秒開始最後衝刺：喊一聲，並加入戰鼓。</summary>
    public const int RushSeconds = 30;

    /// <summary>自己一次炸到好幾個人，在中央喝采一下。</summary>
    /// <param name="color">省略就是平常的朱紅。</param>
    public void Praise(string text, Color? color = null) => (_praise, _praiseTicks, _praiseColor) = (text, PraiseTicks, color ?? Palette.Cinnabar);
    private Color _praiseColor;

    private string _watched = "";
    /// <summary>底下那一行。觀戰的人沒有別的提示，所以整局都留著。</summary>
    private string Help() => News != null ? News() : Couch ? CouchHelp() : Watching ? $"觀戰中：{_watched}　{PlayerInput.WatchText()}　打完就能一起玩" : PlayerInput.HelpText(Online);

    private string CouchHelp()
    {
        // 用手把的人按的都一樣，寫一次就好
        int keyboards = CouchPilot.Sharing ? 2 : 1;
        // 三段會超出畫面，字距縮小，也不寫選單鍵
        bool tight = keyboards == 2 && Crew > 2;
        string gap = tight ? " " : "　";
        string Of(string who, int seat)
        {
            var p = new CouchPilot(seat);
            return $"{who}{gap}{p.NameOf(Buttons.Jump)} 跳{gap}{p.NameOf(Buttons.Bomb)} 放{gap}{p.NameOf(PlayerInput.Throw)} 拋{gap}{p.NameOf(Buttons.Skill)} 技能";
        }
        List<string> parts = [.. Enumerable.Range(0, keyboards).Select(i => Of($"{i + 1}P", i))];
        if (keyboards < Crew) parts.Add(Of(string.Join("、", Enumerable.Range(keyboards + 1, Crew - keyboards).Select(i => $"{i}P")), Crew - 1));
        if (!tight) parts.Add("Esc 選單");
        return string.Join(tight ? "　　" : "　　　", parts);
    }

    /// <summary>快轉用：只記走勢與時間。</summary>
    public void Skim(MatchSnapshot s)
    {
        _ticksLeft = s.TicksLeft;
        string clock = Clock(s);
        if (clock == _timer.Text && _trace.Count > 0) return;
        if (s.Phase == MatchPhase.Playing) Trace(s);
        _timer.Text = clock;
    }

    private static int Seconds(MatchSnapshot s) => (s.TicksLeft + MatchConfig.TickRate - 1) / MatchConfig.TickRate;
    /// <summary>最後十秒直接在時鐘牌上放大倒數，不擋住場上的人。</summary>
    private static bool Closing(MatchSnapshot s) => s.Phase == MatchPhase.Playing && Seconds(s) <= 10;
    private static string Clock(MatchSnapshot s) => Closing(s) ? $"{Seconds(s)}" : $"{Seconds(s) / 60}:{Seconds(s) % 60:00}";

    public void Refresh(MatchSnapshot s)
    {
        string help = Help();
        // 改用手把後字變短，墨條要跟著縮回來才會置中
        if (_help.Text != help) { _help.Text = help; _strip.ResetSize(); }
        _strip.Visible = !Rewatching && (_overlay != null || Watching || News != null || ++_refreshes < HelpTicks && !PlayerInput.UsingTouch);
        _over = s.Phase == MatchPhase.Finished;
        int seconds = Seconds(s);
        bool closing = Closing(s);
        string clock = Clock(s);
        if (closing && clock != _timer.Text) _tick = 1;
        if (s.Phase == MatchPhase.Playing && (clock != _timer.Text || _trace.Count == 0)) Trace(s);
        if (s.Phase == MatchPhase.Playing && seconds == RushSeconds && _timer.Text == "0:31") Praise("最後三十秒！");
        _timer.Text = clock;
        _timer.LabelSettings.FontSize = closing ? 72 : 48;
        // 最後倒數的字變大，讓出位置
        _mode.Visible = Twist != Twist.None && !closing;
        _timer.LabelSettings.FontColor = seconds <= 60 ? Palette.Cinnabar : Palette.Ink;

        List<RankEntry> ranking = s.Ranking();
        for (int i = 0; i < _rows.Length; i++) _rows[ranking[i].PlayerId].Show(i, ranking[i], s.Players[ranking[i].PlayerId].Profession, Ours(ranking[i].PlayerId));
        for (int i = 0; i < _plates.Length; i++) _plates[i].Refresh(s, i == 0 ? s.SkillCooldown : Cooldown(Us[i]));
        // 列高要等字型套用之後才量得準
        Vector2 one = _rows[0].GetCombinedMinimumSize();
        _places.CustomMinimumSize = new(one.X, one.Y * _rows.Length);
        RankEntry me = ranking.First(r => r.PlayerId == _localId);
        if (_ownLuck >= 0 && me.Luck != _ownLuck) (_swing, _gained) = (1, me.Luck > _ownLuck);
        _ownLuck = me.Luck;
        _dazed = s.Players[_localId].Stunned;
        _own.Text = $"{me.Luck}";
        _place.Text = s.Teamed ? Lead(s) switch { 0 => "平手", > 0 and var ahead => $"領先 {ahead}", var behind => $"落後 {-behind}" } : $"第 {me.Rank} 名";
        // 闖關時一眼看得出現在算不算過關
        if (_need > 0) _place.LabelSettings.FontColor = me.Rank <= _need ? Palette.Jade : Palette.Cinnabar;
        if (!s.Teamed) (_gap.Text, _gap.LabelSettings.FontColor) = Gap(ranking, me);
        _tug?.Pull(s.TeamLuck(Teams.Red), s.TeamLuck(Teams.Blue));
        for (int i = 0; i < _sides.Length; i++) _sides[i].Text = $"{Teams.Names[i + 1][..1]} {s.TeamLuck(i + 1)}";

        // 手上的特殊爆竹。沒有時留著空位，狀態牌才不會忽寬忽窄
        Trick trick = s.Players[_localId].Trick;
        ((AtlasTexture)_trick.Texture).Region = Art.Icon(trick).Region;
        _trick.Modulate = trick == Trick.None ? Colors.Transparent : Colors.White;

        ProfessionInfo job = s.Players[_localId].Profession.Info();
        _touch.Refresh(trick, (float)s.SkillCooldown / job.CooldownTicks, s.Players[_localId].OnGround);
        _cooldown.MaxValue = job.CooldownTicks;
        _cooldown.Value = job.CooldownTicks - s.SkillCooldown;
        bool broke = s.Players[_localId].Profession == Profession.ShadowPuppeteer && s.Players[_localId].Luck < Professions.DecoyCost;
        _skill.Text = broke ? "氣運不足" : s.SkillCooldown == 0 ? $"{job.Skill}　可用" : $"{job.Skill}　{(s.SkillCooldown - 1) / MatchConfig.TickRate + 1} 秒";
        _skill.LabelSettings.FontColor = s.SkillCooldown == 0 && !broke ? Palette.Jade : Palette.InkSoft;
        _skillIcon.Modulate = s.SkillCooldown == 0 && !broke ? Colors.White : new(.5f, .48f, .5f);

        // 時間不會自己跳，少了一大截就是伺服器提前收尾
        if (s.Phase == MatchPhase.Playing && _ticksLeft - s.TicksLeft > 5 * MatchConfig.TickRate) Praise("對手都離開了");
        _ticksLeft = s.TicksLeft;

        int sinceStart = _fullTicks - s.TicksLeft;
        string big = s.Phase switch
        {
            MatchPhase.Countdown => ((s.CountdownLeft + MatchConfig.TickRate - 1) / MatchConfig.TickRate).ToString(),
            MatchPhase.Playing when sinceStart < MatchConfig.TickRate => "奪運！",
            MatchPhase.Finished => "時辰到！",
            MatchPhase.Playing when _praiseTicks-- > 0 => _praise,
            _ => "",
        };
        if (big != "" && big != _center.Text) _pop = 1;
        _center.Text = big;
        // 喝采時還在打，字要小一點，別擋住底下的人；觀戰時前面多了名字，再小一點才不會壓到兩邊的牌子
        _center.LabelSettings.FontSize = big == "" || big != _praise ? 96 : Watching || Couch ? 48 : 60;
        _center.LabelSettings.FontColor = big != "" && big == _praise ? _praiseColor : Palette.Cinnabar;
        if (s.Phase != MatchPhase.Countdown && _introLeft == 0 && _intro.Visible) _introLeft = 1;
    }

    /// <summary>每秒每個人的氣運，結算時畫成走勢；分隊則記兩隊的總和。</summary>
    private readonly List<int[]> _trace = [];
    private int _traceFrom;

    private void Trace(MatchSnapshot s)
    {
        if (_trace.Count == 0) _traceFrom = s.TicksLeft;
        _trace.Add(s.Teamed ? [s.TeamLuck(Teams.Red), s.TeamLuck(Teams.Blue)] : [.. s.Players.Select(p => p.Luck)]);
    }

    /// <summary>自己炸到人或登上榜首，左上角的半身像歡呼一次。</summary>
    public void Cheer() => _cheer = 0;

    /// <summary>自己這隊比對方多多少。</summary>
    private int Lead(MatchSnapshot s)
    {
        int mine = s.Players[_localId].Team;
        return s.TeamLuck(mine) - s.TeamLuck(Teams.Other(mine));
    }

    // 自己的氣運一變，數字跳一下：賺到變橘，被炸掉變墨黑
    private int _ownLuck = -1;
    private float _swing;
    private bool _gained;

    /// <summary>倒數每跳一個數字，字就放大再縮回。</summary>
    public override void _Process(double delta)
    {
        _refreshAgain?.Invoke();
        _touch.Visible = PlayerInput.UsingTouch && !Rewatching && _overlay == null && !_over;
        Art.AnimatePortrait(_portrait, _cheer += (float)delta, _dazed);
        if (_tick > 0)
        {
            _tick = Mathf.Max(0, _tick - (float)delta * 5);
            _timer.PivotOffset = _timer.Size / 2;
            _timer.Scale = Vector2.One * (1 + _tick * _tick * .3f);
        }
        if (_swing > 0)
        {
            _swing = Mathf.Max(0, _swing - (float)delta * 2.5f);
            _own.LabelSettings.FontColor = Palette.Cinnabar.Lerp(_gained ? new("e08a00") : Palette.Ink, Mathf.Min(1, _swing * 2));
            _own.PivotOffset = _own.Size / 2;
            _own.Scale = Vector2.One * (1 + _swing * _swing * .25f);
        }
        if (_introLeft > 0)
        {
            _introLeft = Mathf.Max(0, _introLeft - (float)delta * 2);
            _intro.Modulate = new(1, 1, 1, _introLeft);
            _intro.Visible = _introLeft > 0;
        }
        if (_pop <= 0) return;
        _pop = Mathf.Max(0, _pop - (float)delta * 5);
        _center.PivotOffset = _center.Size / 2;
        _center.Scale = Vector2.One * (1 + _pop * _pop * .6f);
    }

    private const double StalledMs = 1500;

    /// <summary>連線狀況，單機時不出現。掉包平常不顯示，多到有感才提醒。</summary>
    public void ShowConnection(double roundTripMs, double loss)
    {
        // 伺服器一停止回應全場就凍住，但要幾秒後才算斷線；先說明原因，才不會以為遊戲當掉
        if (roundTripMs > StalledMs) Notice("連線不穩");
        if (_connectionTicks++ % 15 != 0) return; // 數字跳太快讀不到
        bool lossy = loss > .05;
        _connection.Text = $"延遲 {roundTripMs:0} ms{(lossy ? $"　掉包 {loss * 100:0}%" : "")}";
        _connection.LabelSettings.FontColor = lossy || roundTripMs > 250 ? Palette.Cinnabar : Palette.InkSoft;
        _connection.Visible = true;
    }

    /// <summary>太久沒操作而由電腦代打時的提示。</summary>
    public void ShowCovered(bool covered)
    {
        _covered.Visible = covered && !Watching;
        if (covered && IsInstanceValid(_coach)) _coach!.Visible = false;
    }

    public void StartCoach(Profession profession) => _root.AddChild(_coach = new(Settings, profession, _localId));

    public void AdvanceCoach(Buttons input, MatchSnapshot now)
    {
        if (!IsInstanceValid(_coach)) return;
        _coach!.Advance(input, now);
        HideCoachBehindText();
        _touch.Pointed = _coach.Pointing;
    }

    /// <summary>畫面中央的臨時訊息，下一次 Refresh 會蓋掉。</summary>
    public void Notice(string text)
    {
        // 剛好接在藍隊反超之後時，字會留著藍色
        (_center.Text, _center.LabelSettings.FontColor) = (text, Palette.Cinnabar);
        HideCoachBehindText();
    }

    /// <summary>中央的大字和教學提示位置重疊，有大字時先收起提示；字消失後 Coach 會自己再出現。</summary>
    private void HideCoachBehindText()
    {
        if (_center.Text != "" && IsInstanceValid(_coach)) _coach!.Visible = false;
    }

    /// <summary>先停在最後一刻讓人看清楚，再翻出結算。</summary>
    public void ShowResult(MatchSnapshot s)
    {
        if (Instant) { OpenResult(s); return; }
        Tween pause = CreateTween();
        pause.TweenInterval(LastLook);
        pause.TweenCallback(Callable.From(() =>
        {
            if (Highlight is not { Clip.Count: > 1 } best || Replay == null) { OpenResult(s); return; }
            _root.Visible = false;
            HBoxContainer line = Caption(best, s.Players[best.PlayerId].Name, 36);
            line.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            Label skip = Ui.Text(PlayerInput.UsingTouch ? "點一下略過" : "按任意鍵略過", 24, Palette.InkSoft.Lightened(.4f));
            skip.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterRight, Control.LayoutPresetMode.Minsize, 24);
            skip.GrowHorizontal = Control.GrowDirection.Begin;
            // 上下黑邊從畫面外滑進來
            var top = new ColorRect { Color = Palette.Ink };
            var bottom = new ColorRect { Color = Palette.Ink };
            bottom.AddChild(line);
            bottom.AddChild(skip);
            top.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopWide);
            bottom.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide);
            AddChild(top);
            AddChild(bottom);
            Tween slide = CreateTween().SetParallel().SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
            slide.TweenProperty(top, "offset_bottom", Luckfall.Client.Replay.TopBar, .35f);
            slide.TweenProperty(bottom, "offset_top", -Luckfall.Client.Replay.BottomBar, .35f);
            Replay(best, () =>
            {
                top.QueueFree();
                bottom.QueueFree();
                _root.Visible = true;
                OpenResult(s);
            });
        }));
    }

    /// <summary>最佳一炸是誰、炸得多好。</summary>
    private static HBoxContainer Caption(Highlight best, string name, int size)
    {
        HBoxContainer line = Ui.Row(Ui.Text("本局最佳一炸", size, Palette.Gold), Ui.Text(name, size, Palette.Players[best.PlayerId].Lightened(.35f)),
            Ui.Text($"一次炸到 {best.Victims} 人，打散 {best.Luck} 氣運", 24, Palette.Paper));
        line.AddThemeConstantOverride("separation", 18);
        return line;
    }

    private void OpenResult(MatchSnapshot s)
    {
        Func<Action<Gif>, Node>? film = Highlight is { Clip.Count: > 1 } best && Retake != null
            // 單機時表格裡的自己叫「你」，動圖是傳給朋友看的，要寫名字
            ? done => new Film(Retake(best), Caption(best, best.PlayerId == _localId && !Online && !Instant ? Settings.PlayerName : s.Players[best.PlayerId].Name, 24), done) : null;
        _center.Text = "";
        List<RankEntry> ranking = s.Ranking();
        List<RankEntry> top = ranking;
        VBoxContainer box = OpenOverlay();
        int mine = ranking.First(r => r.PlayerId == _localId).Rank, side = s.Players[_localId].Team;
        bool won = s.Teamed ? Lead(s) > 0 : mine <= Math.Max(1, _need);
        string verdict = _need > 0 ? won ? Trail!.Passed == Trail.Stages.Length ? "九關全過！" : $"過關！第 {mine} 名" : $"第 {mine} 名，沒過關"
            : !s.Teamed ? Watching ? $"{top[0].Name} 奪運！" : won ? "鴻運當頭！" : $"第 {mine} 名"
            : Lead(s) == 0 ? "平分秋色" : $"{Teams.Names[won ? side : Teams.Other(side)]}獲勝";
        if (Couch && !s.Teamed)
        {
            RankEntry[] ours = [.. ranking.Where(r => Us.Contains(r.PlayerId))], ahead = [.. ours.Where(r => r.Rank == ours[0].Rank)];
            int highest = ours[0].Rank;
            won = highest <= Math.Max(1, _need);
            bool even = ahead.Length == Crew;
            string who = even ? $"{CouchPilot.People(Crew)}都" : $"{string.Join("、", ahead.Select(r => r.Name))} ";
            verdict = _need > 0 ? !won ? $"{who}第 {highest} 名，沒過關" : Trail!.Passed == Trail.Stages.Length ? "九關全過！" : $"過關！{who}第 {highest} 名"
                : even ? $"{CouchPilot.People(Crew)}平手" : won ? $"{who}奪運！" : Crew == 2 ? $"{who}贏了 {ours[^1].Name}" : $"{who}最高，第 {highest} 名";
        }
        if (s.Teamed)
        {
            // 贏的那隊排前面，隊內再依氣運
            int first = s.TeamLuck(Teams.Blue) > s.TeamLuck(Teams.Red) ? Teams.Blue : Teams.Red;
            ranking = [.. ranking.OrderBy(r => s.Players[r.PlayerId].Team != first)];
        }
        Label title = _verdict = Ui.Centered(verdict, 60, s.Teamed && Lead(s) != 0 ? Palette.Team(won ? side : Teams.Other(side)) : Palette.Cinnabar);
        // 比數各用各隊的顏色，才看得出哪邊是哪隊；揭曉後才出現
        Label Score(int team) => Ui.Text($"{s.TeamLuck(team)}", 60, Palette.Team(team));
        HBoxContainer tally = Ui.Row(Score(Teams.Red), Ui.Text("：", 60, Palette.InkSoft), Score(Teams.Blue));
        tally.AddThemeConstantOverride("separation", 0);
        // 先占好位子只是看不見，揭曉時標題才不會往旁邊跳
        (tally.Visible, tally.Modulate) = (s.Teamed, Colors.Transparent);
        HBoxContainer heading = Ui.Row(title, tally);
        heading.AddThemeConstantOverride("separation", 48);
        box.AddChild(heading);

        // 分隊贏的是整隊，全員一起上台；平手時照個人名次
        int champions = !s.Teamed || Lead(s) == 0 ? Teams.None : won ? side : Teams.Other(side);
        HBoxContainer podium = champions != Teams.None
            ? Ui.Row(Stage([.. top.Select(r => s.Players[r.PlayerId]).Where(p => p.Team == champions)]))
            : Ui.Row([.. ((int[])[1, 0, 2]).Where(i => i < top.Count).Select(i => Step(s.Players[top[i].PlayerId], top[i].Rank, i))]);
        podium.AddThemeConstantOverride("separation", 6);
        podium.SizeFlagsVertical = Control.SizeFlags.ShrinkEnd;

        var table = new VBoxContainer { SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
        table.AddThemeConstantOverride("separation", 2);
        var again = new List<(PlayerView Player, Label Cell)>();
        table.AddChild(Line([.. (string[])["", "玩家", "職業", "氣運", "炸中", "被炸", "撿取", " 稱號"], .. Online ? ["續局"] : (string[])[]], Palette.InkSoft, false));
        string[] titles = Titles.Award(s.Players);
        foreach (RankEntry r in ranking)
        {
            PlayerView p = s.Players[r.PlayerId];
            PanelContainer line = Line([$"{r.Rank}", p.Name, p.Profession.Info().Name, $"{r.Luck}", $"{p.HitsLanded}", $"{p.HitsTaken}", $"{p.Collected}", $" {titles[p.Id]}", .. Online ? [""] : (string[])[]],
                Palette.Written(p.Id), Ours(p.Id) && !Watching, p.Team);
            table.AddChild(line);
            // 沒上台的人也找得到是誰在說話
            Label name = line.GetChild(0).GetChild<Label>(1);
            _onStage.Add((name, said => { if (said.Seat == p.Id && said.Name == p.Name) Ui.Hop(name); }));
            if (Online) again.Add((p, line.GetChild(0).GetChild<Label>(-1)));
        }
        // 放在頒獎台底下的空位，整張紙牌不會變高
        var rivals = new VBoxContainer { SizeFlagsVertical = Control.SizeFlags.ShrinkEnd };
        rivals.AddThemeConstantOverride("separation", 2);
        rivals.AddChild(podium);
        string own = titles[_localId];
        bool debut = own != "" && !Watching && !Couch && !Drafting && !Instant && TitleBook.Keep(own);
        // 只問一次：問過的跟班就不算新的了
        if (FreshPals is { } ask) (Joined, FreshPals) = (ask(), null);
        string news = string.Join("、", ((string[])[Mastered, debut ? own : ""]).Where(t => t != ""));
        Label fresh = Ui.Centered("", 24, Palette.Cinnabar), tip = Ui.Centered("", 24, Palette.Jade);
        List<Label> told = [];
        if (!Watching && Rivals?.Invoke() is var (by, on))
        {
            List<(string Text, Color Color)> tales = [];
            if (by is { } foe) tales.Add(($"{s.Players[foe.Id].Name} 炸你 {foe.Times} 次", Palette.Written(foe.Id)));
            if (Fooled?.Invoke() is > 1 and var fooled) tales.Add(($"分身騙到爆竹 {fooled} 次", Palette.Jade));
            if (Dodges?.Invoke() is >= DodgesWorthTelling and var dodges) tales.Add(($"驚險閃過 {dodges} 次", Palette.Jade));
            if (on is { } prey) tales.Add(($"你炸 {s.Players[prey.Id].Name} {prey.Times} 次", Palette.Written(prey.Id)));
            told = [.. tales.Select(t => Ui.Centered(t.Text, 24, t.Color))];
            foreach (Label tale in told) rivals.AddChild(tale);
        }
        if (Couch && !s.Teamed)
        {
            foreach (var (from, to, times) in Exchange().Take(2))
                rivals.AddChild(Ui.Centered($"{s.Players[from].Name} 炸 {s.Players[to].Name} {times} 次", 24, Palette.Written(from)));
        }
        // 揭曉後才寫，免得先說出輸贏
        rivals.AddChild(fresh);
        rivals.AddChild(tip);
        void MakeRoom()
        {
            fresh.Visible = news != "";
            // 一個都還沒戴的人多半不知道可以戴
            tip.Visible = Joined.Length > 0 || Errand != "" || news != "" && Settings.Title == "";
            // 底下最多兩行，再多紙牌會超出畫面；有新稱號就讓給它
            for (int i = 0; i < told.Count; i++) told[i].Visible = i < (tip.Visible ? 0 : fresh.Visible ? 1 : 2);
        }
        MakeRoom();
        Button? keep = KeepButton();
        if (keep != null) rivals.AddChild(keep);
        // 只對自己有用的，存成圖片時藏起來
        Button? advise = null;
        Control[] extra = keep != null ? [tip, keep] : [tip];
        Trace(s);
        int me = s.Teamed ? side - 1 : _localId;
        var chart = new LuckChart(_trace, (_traceFrom - s.TicksLeft) / MatchConfig.TickRate,
            s.Teamed ? [("紅隊", Palette.Team(Teams.Red)), ("藍隊", Palette.Team(Teams.Blue))] : [.. s.Players.Select(p => (p.Name, Palette.Players[p.Id]))],
            Watching ? -1 : me) { Visible = false };
        var spots = new BlastChart(_map, Spots(), Watching ? [] : Couch ? [.. Us.Select((id, seat) => (id, $"{seat + 1}P"))] : [(_localId, "")]) { Visible = false };
        HBoxContainer board = Ui.Row(rivals, table, chart, spots);
        board.AddThemeConstantOverride("separation", 36);
        box.AddChild(board);
        // 自己或自己這隊贏了才灑，和其他名次的結算分得開
        bool shown = false, crowned = false;
        void ShowNews()
        {
            if (news != "") (fresh.Text, tip.Text) = ($"新稱號：{news}", Settings.Suit && Mastered.Split('、').Any(Titles.Mastery.Contains) ? "名家裝也到手了，下一局就穿上" : "到稱號簿戴上看看");
            if (Errand != "") tip.Text = Errand;
            if (Joined.Length == 0) return;
            // 前面空兩格，畫上牠的樣子
            tip.Text = Joined.Length == 1 ? $"　　新跟班：{Pals.Names[Joined[0]]}，見「裝扮」" : $"　　新跟班 {Joined.Length} 隻，見「裝扮」";
            // 系列賽冠軍晚一點才送到時會再寫一次，跟班只畫一隻
            if (!tip.GetChildren().OfType<NewPals>().Any()) tip.AddChild(new NewPals(Joined));
        }
        Action cheer = () =>
        {
            shown = true;
            bool mineToo = won && !Watching;
            if (mineToo) _overlay!.AddChild(new Fortune());
            // 並列第一時沒有誰能得意；分隊的標題長，沒有空位
            if (!s.Teamed && top.Count(r => r.Rank == 1) == 1 && s.Players[top[0].PlayerId] is var star)
                _overlay!.AddChild(_boast = new Boast(star.Profession, Palette.Suited(star.Id, star.Profession), podium, title, table, box.GetParent<Control>()));
            // 對局的曲子到這裡才收，揭曉名次時還要有緊張感
            // 奪運次數會先說出輸贏，揭曉後才寫
            _settled = true;
            tally.Modulate = Colors.White;
            if (!Online && _record != null) _record.Text = _recordText;
            if (advise != null) advise.Visible = true;
            ShowNews();
            if (tip.Visible || fresh.Visible) Stamp(fresh, tip);
            // 先讓人看清楚自己過關了，再謝幕
            if (Trail is { } all && all.Passed == Trail.Stages.Length)
            {
                (Profession, bool)[] cast = [.. (Couch ? Us : [_localId]).Select(id => (s.Players[id].Profession, Palette.Suited(id, s.Players[id].Profession)))];
                Panel stay = _overlay!;
                // 剛好按了存成圖片就等拍完，不然拍到的是謝幕
                void Curtain()
                {
                    if (_keepsake?.Busy == true) stay.CreateTween().TweenCallback(Callable.From(Curtain)).SetDelay(.3);
                    else stay.AddChild(new Encore(cast, all.Clears));
                }
                stay.CreateTween().TweenCallback(Callable.From(Curtain)).SetDelay(2);
            }
            Audio.Instance?.Home();
            Audio.Instance?.Play(mineToo ? Audio.Sound.Victory : Audio.Sound.Settled);
        };
        if (Recorded || Online || _recordText != "") _record = Ui.Centered("", 24, Palette.Jade);
        // 紀錄太長時同一行放不下按鈕，這次先不提，留到下一局
        if (Advice is { } level && _record != null && _record.GetThemeDefaultFont().GetStringSize(_recordText, fontSize: 24).X < RecordWidth - 360)
        {
            // 名次揭曉後才出現，不會先說出打得好不好
            advise = Ui.Small($"換「{BotTuning.All[(int)level].Name}」電腦再打", () => LevelRequested?.Invoke(level));
            advise.Visible = false;
            box.AddChild(Ui.Row(_record, advise));
        }
        else
        {
            if (_record != null) box.AddChild(_record);
            if (Advice != null) AdviceUnheard?.Invoke();
        }
        Button flip = null!;
        flip = Ui.Button("走勢", () =>
        {
            // 還在揭曉時先不給看，免得說出輸贏
            if (!shown) return;
            // 三頁一樣大，紙牌才不會跳動
            if (table.Visible) chart.CustomMinimumSize = spots.CustomMinimumSize = table.Size;
            // 名次、走勢、炸點輪流；按鈕寫的是下一頁
            (table.Visible, chart.Visible, spots.Visible) = (spots.Visible, table.Visible, chart.Visible);
            flip.Text = table.Visible ? "走勢" : chart.Visible ? "炸點" : "名次";
        });
        // 五顆按鈕並排，字少的這顆縮窄才放得進紙牌
        flip.CustomMinimumSize = new(130, 0);
        Button save = Ui.Button("存成圖片", () => _keepsake!.Save());
        if (Instant) cheer(); else Reveal(title, table, podium, cheer);
        if (Online)
        {
            Label wait = Ui.Centered("", 24, Palette.InkSoft);
            // 投票和等誰放同一行，紙牌才不會變高
            HBoxContainer line = Ui.Row(wait);
            line.AddThemeConstantOverride("separation", 12);
            box.AddChild(line);
            List<Button> votes = [];
            int voted = -1;
            void OfferMaps(IReadOnlyList<(int Map, int Votes)> maps)
            {
                if (votes.Count == 0 && maps.Count > 0) line.AddChild(Ui.Text("　下一張", 24, Palette.Ink));
                for (int i = votes.Count; i < maps.Count; i++)
                {
                    int choice = i;
                    Button vote = Ui.Small("", () =>
                    {
                        if (voted >= 0) Ui.Dress(votes[voted], Ui.Look.Quiet);
                        Ui.Dress(votes[voted = choice], Ui.Look.Main);
                        VoteRequested?.Invoke(choice);
                    });
                    // 左邊放場地的小圖；場地名最長三個字，再留票數的位置，數字變了按鈕才不會動
                    var thumb = new MapCard.Thumb(1);
                    vote.AddChild(thumb);
                    thumb.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterLeft, Control.LayoutPresetMode.Minsize, 12);
                    thumb.Show(Maps.All[maps[i].Map]);
                    vote.Alignment = HorizontalAlignment.Right;
                    vote.CustomMinimumSize = new(200, 0);
                    MapCard.PeekFrom(vote, maps[i].Map);
                    votes.Add(vote);
                    line.AddChild(vote);
                }
                for (int i = 0; i < maps.Count; i++)
                {
                    votes[i].Text = Maps.All[maps[i].Map].Name + (maps[i].Votes > 0 ? $" {maps[i].Votes}" : "");
                    // 和底下的按鈕一起等，免得連按跳躍時誤投
                    votes[i].Disabled = _choices?.GetChild<Button>(0).Disabled ?? true;
                    // 小圖跟著按鈕一起變暗，不然看起來像已經可以投
                    if (votes[i].GetChildren().OfType<MapCard.Thumb>().FirstOrDefault() is { } thumb) thumb.Modulate = new(1, 1, 1, votes[i].Disabled ? .45f : 1);
                }
            }
            bool pressed = false;
            _refreshAgain = () =>
            {
                foreach (var (p, cell) in again)
                {
                    bool? wants = WantsAgain(p.Id);
                    cell.Text = wants switch { true => "好", false => "……", null => "" };
                    cell.LabelSettings.FontColor = wants == true ? Palette.Jade : Palette.InkSoft;
                }
                // 總冠軍比結算晚一點才從伺服器送到
                if (!crowned && !Watching && Series().Crowns(s.Players[_localId].Name))
                {
                    crowned = true;
                    if (TitleBook.Keep(Titles.Champion))
                    {
                        news = news == "" ? Titles.Champion : $"{news}、{Titles.Champion}";
                        MakeRoom();
                        if (shown) ShowNews();
                    }
                }
                // 名次揭曉之後才顯示，不然會先說出是誰贏
                (string, int)[] wins = shown ? [.. again.Select(a => (a.Player.Name, Wins(a.Player.Id)))] : [];
                SeriesInfo series = shown ? Series() : SeriesInfo.None;
                _record!.LabelSettings.FontColor = series.Games > 0 && series.Rounds == series.Games ? Palette.Cinnabar : Palette.Jade;
                // 名字長又很多人贏過時會把紙牌撐出畫面，放不下就少列幾個，最後只留戰績
                // 每一格都會跑到這裡：先在旁邊量好，只設一次字，沒變就不用重排
                string line = "";
                for (int most = 4; most >= -1; most--)
                {
                    line = string.Join("　", ((string[])[series.Games > 0 ? Ui.Standings(series, Watching || most < 0 ? "" : s.Players[_localId].Name, most) : Ui.Tally(wins, most), _recordText]).Where(t => t != ""));
                    if (_record!.GetThemeDefaultFont().GetStringSize(line, fontSize: 24).X <= RecordWidth) break;
                }
                if (_record!.Text != line) _record.Text = line;
                string[] Names(bool wants) => [.. again.Where(a => (Watching || a.Player.Id != _localId) && WantsAgain(a.Player.Id) == wants).Select(a => a.Player.Name)];
                string[] others = Names(!pressed);
                IReadOnlyList<(int, int)> maps = NextMaps();
                // 名字太多會把紙牌撐寬，超過兩個就只說人數；旁邊有投票時更窄，只寫得下一個
                string who = others.Length > (maps.Count > 0 ? 1 : 2) ? $"{others.Length} 人" : string.Join("、", others);
                OfferMaps(maps);
                wait.Text = (pressed, who, maps.Count > 0) switch
                {
                    (true, "", _) => "馬上開始……",
                    (true, _, true) => $"還在等 {who}",
                    (true, _, _) => $"還在等 {who} 按「再來一局」",
                    (_, "", true) => "都按「再來一局」就開始",
                    (_, "", _) => "大家都按「再來一局」就馬上開始，否則稍後回到大廳",
                    (_, _, true) => $"{who} 想再戰",
                    _ => $"{who} 想再來一局",
                };
            };
            _refreshAgain();
            Button againButton = null!;
            againButton = Ui.Button("再來一局", () =>
            {
                AgainRequested?.Invoke();
                pressed = true;
                // 焦點留在這裡，再按也沒有作用；移到旁邊的話，連按跳躍會誤觸離開
                againButton.Text = "已準備";
            });
            HBoxContainer row = AddButtons(box, ResultDelay, [againButton, Ui.Button("離開房間", () => MenuRequested?.Invoke()), flip, save,
                // 結算蓋住了操作鈕，手機沒有別的地方可以打字
                .. Handheld.Is ? (Button[])[Ui.Button("聊天", () => ChatRequested?.Invoke())] : []]);
            _keepsake = new(box, row, save)
            {
                Hide = [line, table.GetChild(0).GetChild(0).GetChild<Label>(-1), .. again.Select(a => a.Cell), .. extra],
                Ready = () => shown && !_stamping,
                Place = Place,
                Film = film,
            };
            _choices = row;
            if (_offer is { } offer) OfferFriends(offer.People, offer.Add);
        }
        else
        {
            HBoxContainer row = AddButtons(box, ResultDelay,
                Ui.Button(Trail?.Onward(won) ?? "再來一局", () => RestartRequested?.Invoke()),
                Ui.Button(Drafting ? "繼續改場地" : Trail is { } trail ? trail.Pair ? "換職業或玩法" : "闖關路線" : "換職業或場地", () => SetupRequested?.Invoke()),
                Ui.Button("回主選單", () => MenuRequested?.Invoke()),
                flip, save);
            _keepsake = new(box, row, save) { Name = Settings.PlayerName, Hide = advise != null ? [.. extra, advise] : extra, Ready = () => shown && !_stamping, Place = Place, Film = film };
        }
    }

    /// <summary>結算上的那行紀錄。</summary>
    public string Record => _recordText;

    /// <summary>後端算好之後，告訴玩家這場有沒有列入戰績。</summary>
    public void ShowRecord(string text)
    {
        _recordText = text;
        // 單機補上好友成績時可能已經翻出來了
        if (_settled && !Online && _record != null) _record.Text = text;
    }

    /// <summary>同場的真人還不是好友時，可以當場一起加；剛打完最想加，之後就要到好友頁找。</summary>
    /// <param name="add">全部送出後回傳要告訴玩家的話。</param>
    public void OfferFriends(int people, Func<Task<string>> add)
    {
        if (people == 0) return;
        if (_choices == null) { _offer = (people, add); return; }
        Button ask = null!;
        ask = Ui.Button($"加好友（{people} 人）", async () =>
        {
            // 按鈕收掉後焦點要有地方去，手把才有東西可按
            _choices.GetChild<Button>(0).GrabFocus();
            ask.QueueFree();
            string done = await add();
            if (IsInstanceValid(this)) ShowRecord(done);
        });
        // 剛翻出結算時其他按鈕還不能按，免得誤觸；一起等
        ask.Disabled = _choices.GetChild<Button>(0).Disabled;
        _choices.AddChild(ask);
    }

    /// <summary>結算曲的第一句過後，新稱號與差事像蓋章一樣落下來，不會和名次搶著看。</summary>
    /// <summary>新稱號還在落下；存成圖片要等蓋好，才不會拍到空白或拍到不該拍的提示。</summary>
    private bool _stamping;

    private void Stamp(params Label[] news)
    {
        const float wait = .8f, fall = .12f;
        Label[] shown = [.. news.Where(l => l.Visible && l.Text != "")];
        _stamping = shown.Length > 0;
        if (shown.Length == 0) return;
        foreach (Label l in shown) l.Modulate = Colors.Transparent;
        Tween tween = shown[0].CreateTween();
        tween.Finished += () => _stamping = false;
        tween.TweenInterval(wait);
        tween.TweenCallback(Callable.From(() =>
        {
            foreach (Label l in shown) (l.PivotOffset, l.Modulate) = (l.Size / 2, Colors.White);
            Audio.Instance?.Play(Audio.Sound.Stamp);
        }));
        foreach (Label l in shown) tween.Parallel().TweenProperty(l, "scale", Vector2.One, fall).From(Vector2.One * Big(l)).SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.In);
    }

    /// <summary>蓋章從多大落下：從中間放大，靠邊或很長的字放到 1.7 倍會超出畫面，就放小一點。</summary>
    private static float Big(Label l)
    {
        Rect2 area = l.GetGlobalRect();
        float room = Mathf.Min(area.GetCenter().X, l.GetViewportRect().Size.X - area.GetCenter().X) - 4;
        return area.Size.X <= 0 ? 1.7f : Mathf.Clamp(room / (area.Size.X / 2), 1, 1.7f);
    }

    /// <summary>從最後一名往上逐列揭曉，頒獎台跟著第三、二、一名亮起，最後才公布自己的名次。</summary>
    private static void Reveal(Label title, VBoxContainer table, HBoxContainer podium, Action revealed)
    {
        string verdict = title.Text;
        title.Text = "時辰到！";
        Tween show = title.CreateTween();
        // 只改透明度，版面從一開始就固定
        void Next(Control item, float seconds)
        {
            item.Modulate = Colors.Transparent;
            show.TweenProperty(item, "modulate", Colors.White, seconds);
        }
        // 頒獎台由左到右是第二、一、三名；只有兩人時沒有第三名
        Control[] steps = [.. ((int[])[1, 0, 2]).Where(i => i < podium.GetChildCount()).Select(i => podium.GetChild<Control>(i))];
        for (int row = table.GetChildCount() - 1; row >= 1; row--)
        {
            Next(table.GetChild<Control>(row), .1f);
            if (row <= steps.Length) Next(steps[row - 1], .15f);
        }
        show.TweenCallback(Callable.From(() => { title.Text = verdict; revealed(); }));
    }

    /// <summary>結算時說話會有反應的：頒獎台上的人做動作，成績表的名字跳一下。</summary>
    private readonly List<(Control Who, Action<ChatLine> Say)> _onStage = [];

    /// <summary>結算時有人說話。</summary>
    public void Say(ChatLine line)
    {
        _onStage.RemoveAll(w => !IsInstanceValid(w.Who));
        // 聊天寫在同一塊空位，有人說話就讓給它
        if (IsInstanceValid(_boast)) _boast!.QueueFree();
        foreach (var (_, say) in _onStage) say(line);
    }

    /// <summary>頒獎台的一階：名次越前面站得越高。</summary>
    /// <param name="place">站在第幾階：0 中間、1 左邊、2 右邊。並列時名次和位置不一定對得上，臉要朝中間的人。</param>
    private VBoxContainer Step(PlayerView p, int rank, int place)
    {
        var step = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        step.AddThemeConstantOverride("separation", 0);
        if (rank == 1) step.AddChild(Ui.Picture(Ui.Image("crown"), 2));
        var winner = new Winner(p with { Facing = place switch { 1 => 1, 2 => -1, _ => p.Facing } }, PalOf(p.Id), rank);
        _onStage.Add((winner, winner.Say));
        step.AddChild(winner);
        Label number = Ui.Centered($"{rank}", 48, rank == 1 ? new("f0c860") : Palette.Paper);
        number.VerticalAlignment = VerticalAlignment.Center;
        PanelContainer block = Ui.Plate(number, rank == 1 ? "main" : "button", 8);
        block.CustomMinimumSize = new(112, rank switch { 1 => 132, 2 => 100, _ => 72 });
        step.AddChild(block);
        return step;
    }

    /// <summary>獲勝的隊伍全員站在同一座台上，氣運最多的人戴皇冠。</summary>
    /// <param name="members">依氣運由多到少。</param>
    private VBoxContainer Stage(PlayerView[] members)
    {
        var stage = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        stage.AddThemeConstantOverride("separation", 0);
        var squad = new Squad(members, PalOf);
        _onStage.Add((squad, squad.Say));
        stage.AddChild(squad);
        Label name = Ui.Centered(Teams.Names[members[0].Team], 48, Palette.Paper);
        name.VerticalAlignment = VerticalAlignment.Center;
        PanelContainer block = Ui.Plate(name, "button", 8);
        // 台面用隊伍的顏色，配上原本的木框
        block.SelfModulate = Palette.Team(members[0].Team).Lightened(.35f) * 2.4f;
        block.CustomMinimumSize = new(Squad.Width, 100);
        stage.AddChild(block);
        return stage;
    }

    /// <summary>一排一起歡呼的角色，放大三倍。</summary>
    private sealed partial class Squad(PlayerView[] members, Func<int, int> palOf) : Control
    {
        // 先查好：離開對局後結算畫面還會多畫一格，那時已經查不到了
        private readonly int[] _pals = [.. members.Select(m => palOf(m.Id))];
        public const int Width = 348;
        private const int Scaling = 3, Body = 32, Tall = 52;
        private float _time;
        private readonly (Art.Pose Pose, float Since)[] _acts = new (Art.Pose, float)[members.Length];

        public void Say(ChatLine line)
        {
            if (Array.FindIndex(members, m => m.Id == line.Seat && m.Name == line.Name) is >= 0 and var i && Shouts.Of(line.Text) is { } said) _acts[i] = (Art.Feeling(said), _time);
        }

        public Squad() : this([], _ => 0) { }

        public override void _Ready() => (CustomMinimumSize, MouseFilter) = (new(Width, Tall * Scaling), MouseFilterEnum.Ignore);

        public override void _Process(double delta)
        {
            _time += (float)delta;
            QueueRedraw();
        }

        public override void _Draw()
        {
            DrawSetTransform(Vector2.Zero, 0, Vector2.One * Scaling);
            float gap = members.Length < 2 ? 0 : Mathf.Min(Body, ((float)Width / Scaling - Body) / (members.Length - 1));
            // 第一名在中間，其餘依序往左右排；從外往內畫，中間的人才不會被擋住
            for (int i = members.Length - 1; i >= 0; i--)
            {
                float x = (float)Width / Scaling / 2 + (i % 2 == 0 ? -i / 2 : (i + 1) / 2) * gap - (members.Length % 2 == 0 ? gap / 2 : 0);
                var (pose, since) = _acts[i];
                // 一隻接一隻翻圈；主人大笑或歡呼時也翻
                PalView.Stand(this, _pals[i], new(x, Tall), _time, pose is Art.Pose.Laugh or Art.Pose.Cheer && _time - since < 1 ? _time - since : (_time + 4 - i * .25f) % 4);
                bool acting = Art.Busy(pose, _time - since);
                Art.DrawPlayer(this, members[i] with { OnGround = true, Vel = default, Stunned = false, Rolling = false }, new(x, Tall), _time, Colors.White, acting ? pose : Art.Pose.Victory, _time - since);
                if (i == 0) Effects.DrawCrown(this, new(x, 9));
            }
        }
    }

    /// <summary>頒獎台上的角色，放大三倍：第一名一直做勝利動作，第二名朝他作揖，第三名等得有點無聊。</summary>
    private partial class Winner(PlayerView player, int pal, int rank) : Control
    {
        private const int Scaling = 3;
        private float _time, _since;
        private Art.Pose _pose;

        public void Say(ChatLine line)
        {
            if (line.Seat == player.Id && line.Name == player.Name && Shouts.Of(line.Text) is { } said) (_pose, _since) = (Art.Feeling(said), _time);
        }

        public Winner() : this(default, 0, 1) { }

        public override void _Ready()
        {
            CustomMinimumSize = new Vector2(32, 34) * Scaling;
            SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
            MouseFilter = MouseFilterEnum.Ignore;
        }

        public override void _Process(double delta)
        {
            _time += (float)delta;
            QueueRedraw();
        }

        public override void _Draw()
        {
            DrawSetTransform(Vector2.Zero, 0, Vector2.One * Scaling);
            // 冠軍的跟班每四秒翻一圈；主人大笑或歡呼時也翻
            PalView.Stand(this, pal, new(16, 34), _time, _pose is Art.Pose.Laugh or Art.Pose.Cheer && _time - _since < 1 ? _time - _since : rank == 1 ? _time % 4 : 1);
            // 時辰到的時候可能還在半空或暈著，上台就站好；左右兩邊的人都看向中間
            PlayerView standing = player with { OnGround = true, Vel = default, Stunned = false, Rolling = false };
            if (Art.Busy(_pose, _time - _since)) Art.DrawPlayer(this, standing, new(16, 34), _time, Colors.White, _pose, _time - _since);
            else Art.DrawPlayer(this, standing, new(16, 34), _time, Colors.White, rank switch { 1 => Art.Pose.Victory, 2 => Art.Pose.Salute, _ => Art.Pose.Auto }, _time % 4, still: rank > 2 ? _time + 2 : 0);
        }
    }

    private static readonly int[] ColumnWidths = [30, 130, 80, 60, 60, 60, 64, 112, 60];

    /// <summary>成績表的一列；自己那列襯底色，分隊時左緣畫上隊伍的顏色。</summary>
    private static PanelContainer Line(string[] cells, Color color, bool mine, int team = Teams.None)
    {
        var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 10);
        for (int i = 0; i < cells.Length; i++)
        {
            Label cell = Ui.Text(cells[i], 24, color);
            cell.CustomMinimumSize = new(ColumnWidths[i], 0);
            // 名字、職業與稱號靠左，數字靠右對齊
            if (i is not (1 or 2 or 7)) cell.HorizontalAlignment = HorizontalAlignment.Right;
            if (i == 1) (cell.ClipText, cell.TextOverrunBehavior) = (true, TextServer.OverrunBehavior.TrimEllipsis);
            row.AddChild(cell);
        }
        PanelContainer line = Ui.Plate(row);
        StyleBoxFlat box = Ui.RowBox(mine, 8, 3);
        if (team != Teams.None) (box.BorderWidthLeft, box.BorderColor) = (6, Palette.Team(team));
        line.AddThemeStyleboxOverride("panel", box);
        return line;
    }

    /// <summary>離前一名還差多少，第一名則是領先多少；同分就不寫。這樣隨時知道值不值得冒險。</summary>
    private static (string, Color) Gap(IReadOnlyList<RankEntry> ranking, RankEntry me)
    {
        if (me.Rank > 1) return ($"差 {ranking.Where(r => r.Luck > me.Luck).Min(r => r.Luck) - me.Luck}", Palette.InkSoft);
        int next = ranking.Where(r => r.PlayerId != me.PlayerId).Select(r => r.Luck).DefaultIfEmpty(me.Luck).Max();
        return (next == me.Luck ? "" : $"多 {me.Luck - next}", Palette.Jade);
    }

    /// <summary>兩隊氣運的差距，像拔河一樣往贏的那邊推。差距放大一倍畫，小幅領先也看得出來。</summary>
    private sealed partial class TugBar : Control
    {
        private float _share = .5f, _shown = .5f;

        public override void _Ready() => (CustomMinimumSize, MouseFilter) = (new(0, 14), MouseFilterEnum.Ignore);

        public void Pull(int red, int blue) => _share = red + blue == 0 ? .5f : .5f + (float)(red - blue) / (red + blue);

        public override void _Process(double delta)
        {
            _shown = Mathf.Lerp(_shown, _share, 1 - Mathf.Exp(-6 * (float)delta));
            QueueRedraw();
        }

        public override void _Draw()
        {
            // 介面的像素是兩倍大，位置都取偶數
            float width = Size.X, split = Mathf.Round(Mathf.Clamp(_shown, .06f, .94f) * width / 2) * 2;
            DrawRect(new(0, 2, width, 10), Palette.Ink);
            DrawRect(new(2, 4, split - 2, 6), Palette.Team(Teams.Red));
            DrawRect(new(split, 4, width - split - 2, 6), Palette.Team(Teams.Blue));
            DrawRect(new(width / 2 - 1, 2, 2, 10), Palette.Paper);
            DrawRect(new(split - 2, 0, 4, 14), Palette.Gold);
        }
    }

    /// <summary>氣運榜的一列：名次、頭像、名字、氣運。整張榜寬度固定，MatchView 靠它留出右側空間。</summary>
    private sealed partial class BoardRow : PanelContainer
    {
        private static readonly StyleBoxFlat Mine = Ui.RowBox(true, 4, 1), Other = Ui.RowBox(false, 4, 1);
        /// <summary>滑動途中用的不透明底，經過別列時字才不會疊在一起。</summary>
        private static readonly StyleBoxFlat MineSolid = Solid(Mine), OtherSolid = Solid(Other);
        private readonly Label _rank = Ui.Text("", 24, Palette.InkSoft), _name = Ui.Text("", 24, Palette.Ink), _luck = Ui.Text("", 24, Palette.Ink);
        private readonly AtlasTexture _head = Art.Head(Profession.Commoner);
        /// <summary>氣運剛變動，1 漸漸退到 0。</summary>
        private float _pulse;
        private int _slot = -1, _held;
        private bool _gained, _mine, _solid;
        private StyleBoxFlat? _box;
        private Color _own;

        public BoardRow()
        {
            MouseFilter = MouseFilterEnum.Ignore;
            CustomMinimumSize = new(204, 0);
            _rank.CustomMinimumSize = new(14, 0);
            (_name.ClipText, _name.TextOverrunBehavior, _name.SizeFlagsHorizontal) = (true, TextServer.OverrunBehavior.TrimEllipsis, SizeFlags.ExpandFill);
            var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
            row.AddThemeConstantOverride("separation", 4);
            foreach (Control c in (Control[])[_rank, Ui.Picture(_head, 2), _name, _luck]) row.AddChild(c);
            AddChild(row);
        }

        public override void _Process(double delta)
        {
            float home = _slot * Size.Y;
            if (Position.Y != home) Position = new(0, Mathf.MoveToward(Mathf.Lerp(Position.Y, home, 1 - Mathf.Exp(-12 * (float)delta)), home, (float)delta * 20));
            if (_solid != (Position.Y != home)) Dress(!_solid);
            if (_pulse <= 0) return;
            _pulse = Mathf.Max(0, _pulse - (float)delta * 2);
            // 得到時閃金色，失去時閃紅色
            _luck.LabelSettings.FontColor = _own.Lerp(_gained ? new("e08a00") : Palette.Cinnabar, _pulse);
            _luck.PivotOffset = new(_luck.Size.X, _luck.Size.Y / 2);
            _luck.Scale = Vector2.One * (1 + _pulse * _pulse * .3f);
        }

        /// <param name="slot">從上往下第幾列。</param>
        public void Show(int slot, RankEntry r, Profession job, bool mine)
        {
            if (_slot < 0) (Position, _held) = (new(0, slot * GetCombinedMinimumSize().Y), r.Luck);
            // 往上爬的蓋在被超過的人上面
            if (slot != _slot) ZIndex = slot < _slot ? 1 : 0;
            _slot = slot;
            if (r.Luck != _held) (_gained, _pulse, _held) = (r.Luck > _held, 1, r.Luck);
            _head.Atlas = Art.Sheet(job, r.PlayerId);
            (_rank.Text, _name.Text, _luck.Text) = ($"{r.Rank}", r.Name, $"{r.Luck}");
            _name.LabelSettings.FontColor = _own = Palette.Written(r.PlayerId);
            if (_pulse <= 0) _luck.LabelSettings.FontColor = _own;
            _mine = mine;
            Dress(_solid);
        }

        private void Dress(bool solid)
        {
            _solid = solid;
            StyleBoxFlat box = (_mine, solid) switch { (true, true) => MineSolid, (true, _) => Mine, (_, true) => OtherSolid, _ => Other };
            // 換底板會讓整列重排，每個 tick 都換的話八列加起來很花時間
            if (_box != box) AddThemeStyleboxOverride("panel", _box = box);
        }

        private static StyleBoxFlat Solid(StyleBoxFlat from)
        {
            var box = (StyleBoxFlat)from.Duplicate();
            (box.BgColor, box.DrawCenter) = (new Color("e6dcc3").Blend(from.DrawCenter ? from.BgColor : Colors.Transparent), true);
            return box;
        }
    }

    /// <param name="why">不是自己按的暫停，說明原因。</param>
    /// <summary>正在快轉回上次打到的地方，這時沒有什麼可按。</summary>
    public void ShowCatchUp() => OpenOverlay().AddChild(Ui.Centered("接回剛才那一局…", 48, Palette.Ink));

    public void ShowPause(string why = "")
    {
        VBoxContainer box = OpenOverlay();
        _strip.Visible = true;
        box.AddChild(Ui.Centered(Online ? "對局仍在進行" : "暫停", 60, Palette.Ink));
        if (why != "") box.AddChild(Ui.Centered(why, 24, Palette.Cinnabar));
        if (KeepButton() is { } keep) box.AddChild(keep);
        // 連線時對局沒有停，不讓人在裡面看片段看到忘記
        if (Feat != "") box.AddChild(Online ? Ui.Centered($"絕活：{Feat}", 24, Palette.InkSoft)
            : Ui.Row(Ui.Text($"絕活：{Feat}", 24, Palette.InkSoft), Ui.Link("▶ 看怎麼使", () => _overlay!.AddChild(new FeatMenu(_map)))));
        // 打到一半點了朋友的連結切過來；中途離開會有損失的，只說之後去哪裡找
        if (InviteClip.Linked) box.AddChild(Online || Trail != null || Drafting ? Ui.Centered("你點了朋友的連結，打完回主選單就看得到", 24, Palette.Jade)
            : Ui.Row(Ui.Text("你點了朋友的連結", 24, Palette.Jade), Ui.Link("▶ 不打了，去看看", () => MenuRequested?.Invoke())));
        if (Trail != null) box.AddChild(Ui.Centered("放棄的話，這一關的香就燒掉了", 24, Palette.InkSoft));
        if (LeaveNote() is { Length: > 0 } note) box.AddChild(Ui.Centered(note, 24, Palette.InkSoft));
        if (Trail != null) AddButtons(box, 0, ("繼續", () => ResumeRequested?.Invoke()), ("放棄這一關", () => SetupRequested?.Invoke()));
        else if (Online) AddButtons(box, 0, ("繼續", () => ResumeRequested?.Invoke()), ("離開房間", () => MenuRequested?.Invoke()));
        else AddButtons(box, 0, ("繼續", () => ResumeRequested?.Invoke()), ("重新開始", () => RestartRequested?.Invoke()),
            Drafting ? ("繼續改場地", () => SetupRequested?.Invoke()) : ("回主選單", () => MenuRequested?.Invoke()));
        HBoxContainer more = Ui.Row(Ui.Small("設定", () => _overlay!.AddChild(new OptionsMenu(Settings))), Ui.Small("玩法說明", () => _overlay!.AddChild(new RulesMenu())));
        // 晚到的朋友接手電腦就能一起玩，不必等回大廳
        if (Invite is { } invite) more.AddChild(Ui.Small("邀請好友", () => _overlay!.AddChild(invite())));
        if (Bring?.Invoke() is { } bring) more.AddChild(Ui.Small(bring.Text, bring.Pressed));
        foreach (Button button in more.GetChildren().Cast<Button>()) button.CustomMinimumSize = new(200, 0);
        box.AddChild(more);
    }

    /// <summary>結算時聊天放在頒獎台上方的空白，冠軍的皇冠要露出來；標題長的時候（分隊會寫比分）縮窄，不蓋住字。</summary>
    public Rect2 ChatArea
    {
        get
        {
            Vector2 at = (_root.Size - new Vector2(1160, 720)) / 2 + new Vector2(0, 14);
            float words = _verdict is { } v && IsInstanceValid(v) ? v.GetGlobalRect().GetCenter().X - v.GetMinimumSize().X / 2 : float.MaxValue;
            return new(at, new(Mathf.Clamp(words - 20 - at.X, 260, 400), 146));
        }
    }
    private Label? _verdict;
    private Boast? _boast;

    public void CloseOverlay() { _overlay?.QueueFree(); (_overlay, _refreshAgain) = (null, null); }

    private VBoxContainer OpenOverlay()
    {
        CloseOverlay();
        // 指定畫在最上層。只靠節點順序的話，關過一次再開，第一格會畫在對局介面底下
        _overlay = new Panel { ZIndex = 1 };
        AddChild(_overlay);
        return Ui.Screen(_overlay, .94f);
    }

    private static HBoxContainer AddButtons(VBoxContainer box, double delay, params (string Text, Action Pressed)[] buttons) =>
        AddButtons(box, delay, [.. buttons.Select(b => Ui.Button(b.Text, b.Pressed))]);

    private static HBoxContainer AddButtons(VBoxContainer box, double delay, params Button[] buttons)
    {
        HBoxContainer row = Ui.Row(buttons);
        box.AddChild(row);
        Button first = Ui.Dress(buttons[0], Ui.Look.Main);
        if (delay <= 0) { first.CallDeferred(Control.MethodName.GrabFocus); return row; }
        foreach (Button b in buttons) b.Disabled = true;
        row.GetTree().CreateTimer(delay).Timeout += () =>
        {
            if (!IsInstanceValid(row)) return;
            foreach (Button b in row.GetChildren().Cast<Button>()) b.Disabled = false;
            first.GrabFocus();
        };
        return row;
    }
}
