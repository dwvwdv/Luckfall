using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>幾個人用同一台電腦時怎麼打：只有自己人、加入電腦混戰、同隊打電腦、一起闖關，或分成兩隊。編號會存檔，新的加在最後。</summary>
public enum CouchMode { Duel, Melee, Allies, Trail, Rivals }

/// <summary>
/// 多人同機的準備頁：一人一格，用自己對局時的鍵選職業，每個人都按跳就開始。手把按 Start 加入或退出。
/// 這裡不用一般的焦點，大家才能同時選；順便也先試過自己的鍵。
/// </summary>
public partial class CouchMenu(Settings settings) : Panel
{
    /// <summary>都準備好之後停一下再開打，看得到別人也選好了。</summary>
    private const float Beat = .7f;

    private CouchPilot[] _pilots = [];
    private Side[] _sides = [];
    private readonly ArenaMap?[] _own = [.. Enumerable.Range(0, ArenaStore.Slots).Select(slot => ArenaStore.Load(slot) is { } d && ArenaCheck.Run(d).Count == 0 ? d.Build() : null)];
    private readonly HBoxContainer _body = Ui.Row();
    private readonly Label _title = Ui.Centered("", 36, Palette.Cinnabar), _mode = Ui.Text("", 24, Palette.Cinnabar), _rules = Ui.Centered("", 24, Palette.InkSoft),
        _twistNote = Ui.Centered("", 24, Palette.Cinnabar), _wiring = Ui.Centered("", 24, Palette.Jade);
    private Button _mapButton = null!, _twistButton = null!, _lengthButton = null!, _botButton = null!;
    private ArenaDraft? _today;
    private LobbyMenu.ArenaPicker? _picker;
    private TwistMenu? _twistMenu;
    private float _wait;
    private int _pads = -1;

    private bool Covering => _picker != null || _twistMenu != null;

    public event Action? StartRequested, BackRequested, RosterChanged;

    public CouchMenu() : this(new()) { }

    public static int Players(Settings s) => s.Couch switch
    {
        CouchMode.Duel => CouchPilot.Crew,
        CouchMode.Melee => Math.Max(s.PlayerCount, CouchPilot.Crew),
        CouchMode.Trail => Trail.Players,
        // 兩個人時各帶一名電腦，一對一就和單挑一樣了
        CouchMode.Rivals => Math.Max(s.PlayerCount + s.PlayerCount % 2, 4),
        // 兩隊一樣多人
        _ => Math.Max(s.PlayerCount / 2, CouchPilot.Crew) * 2,
    };

    /// <summary>每個人在哪一隊：同隊打電腦時前一半是自己人；分兩隊時單數與雙數各一隊，一個鍵盤的左右兩邊剛好是對手。</summary>
    public static int[]? Sides(CouchMode mode, int players) => mode switch
    {
        CouchMode.Allies => Teams.Halves(players),
        CouchMode.Rivals => Teams.Alternate(players),
        _ => null,
    };

    /// <summary>換玩法的順序。</summary>
    private static readonly CouchMode[] Modes = [CouchMode.Duel, CouchMode.Melee, CouchMode.Rivals, CouchMode.Allies, CouchMode.Trail];

    public override void _Ready()
    {
        // 空的或還沒通過檢查的自訂場地不能開打，退回隨機
        if (ArenaStore.Slot(settings.Map) is { } slot && _own[slot] == null || settings.Map >= Maps.All.Count) settings.Map = -1;
        if (FreshArena.Today() is { IsCompletedSuccessfully: true, Result: { } draft }) _today = draft;
        // 名家裝是這台電腦的主人練成的，只有 1P 穿
        Palette.Assign([.. Enumerable.Repeat(Teams.None, CouchPilot.Most)], suits: [Career.Suits(settings)]);
        VBoxContainer box = Ui.Screen(this);
        // 兩人同機加上特別玩法說明列時，稍微收斂上下留白才不會貼齊 720 邊緣
        ((PanelContainer)box.GetParent()).AddThemeStyleboxOverride("panel", Ui.Skin("plate", 24, 14));
        box.AddThemeConstantOverride("separation", 6);
        box.AddChild(_title);
        box.AddChild(_body);
        HBoxContainer mode = Ui.Row(_mode, _rules);
        box.AddChild(mode);
        // 固定一行高，切換特別玩法時下方列與整張紙牌不會跳動
        _twistNote.CustomMinimumSize = new(0, 24);
        box.AddChild(_twistNote);
        box.AddChild(_wiring);
        _mapButton = NoFocus("", OpenPicker, 160);
        _twistButton = NoFocus("", OpenTwist, 196);
        _lengthButton = NoFocus("", NextLength, 116);
        _botButton = NoFocus("", NextBot, 156);
        Button back = NoFocus("返回（Esc）", Leave, 156);
        HBoxContainer controls = Ui.Row(_mapButton, _twistButton, _lengthButton, _botButton, back);
        controls.AddThemeConstantOverride("separation", 10);
        box.AddChild(controls);
        CouchPilot.DropMissing();
        Seat(false);
    }

    /// <summary>方向鍵與空白鍵是選職業用的，這一頁的按鈕都不拿焦點。</summary>
    private static Button NoFocus(string text, Action pressed, int width)
    {
        Button b = Ui.Small(text, pressed);
        b.FocusMode = FocusModeEnum.None;
        b.CustomMinimumSize = new(width, 0);
        foreach (string state in (string[])["normal", "hover", "pressed"])
            b.AddThemeStyleboxOverride(state, Ui.Skin(state == "normal" ? "quiet" : $"quiet_{state}", 14, 8));
        return b;
    }

    private Profession Job(int seat) => seat == 0 ? settings.Profession : settings.Guests[seat - 1];

    /// <summary>依人數重排；有人進出時大家重新準備。</summary>
    private void Seat(bool changed)
    {
        if (changed) RosterChanged?.Invoke();
        int crew = CouchPilot.Crew;
        foreach (Side old in _sides) old.QueueFree();
        _pilots = [.. Enumerable.Range(0, crew).Select(i => new CouchPilot(i))];
        _sides = [.. Enumerable.Range(0, crew).Select(i => new Side(i, Job(i), crew switch { 2 => 540, 3 => 348, _ => 250 }))];
        foreach (Side side in _sides) _body.AddChild(side);
        _body.AddThemeConstantOverride("separation", crew == 2 ? 28 : 12);
        _title.Text = $"{CouchPilot.People(crew)}同機";
        Describe();
    }

    public override void _Process(double delta)
    {
        if (_today == null && FreshArena.Today() is { IsCompletedSuccessfully: true, Result: { } draft })
        {
            _today = draft;
            if (settings.Map == ArenaStore.Daily) Describe();
        }
        // 選場地或選玩法視窗開著時停掉選職業與準備，也不倒數開局
        if (Covering) { _wait = 0; return; }
        if (CouchPilot.DropMissing()) Seat(true);
        int pads = CouchPilot.Pads().Count;
        if (pads != _pads) { _pads = pads; Describe(); }
        for (int i = 0; i < _sides.Length; i++)
        {
            Buttons tapped = _pilots[i].Tapped();
            Side side = _sides[i];
            side.Show(_pilots[i]);
            if (tapped.HasFlag(Buttons.Jump))
            {
                side.Ready = !side.Ready;
                Audio.Instance?.Play(side.Ready ? Audio.Sound.Ready : Audio.Sound.Move);
            }
            if (side.Ready) continue;
            int step = (tapped.HasFlag(Buttons.Right) ? 1 : 0) - (tapped.HasFlag(Buttons.Left) ? 1 : 0);
            if (step != 0)
            {
                side.Choose((Profession)(((int)side.Job + step + Professions.All.Count) % Professions.All.Count));
                if (i == 0) settings.Profession = side.Job; else settings.Guests[i - 1] = side.Job;
                Audio.Instance?.Play(Audio.Sound.Move);
            }
            if (tapped.HasFlag(Buttons.Down))
            {
                settings.Couch = Modes[(Array.IndexOf(Modes, settings.Couch) + 1) % Modes.Length];
                Audio.Instance?.Play(Audio.Sound.Move);
                Describe();
            }
            if (settings.Couch == CouchMode.Trail) continue;
            if (tapped.HasFlag(Buttons.Up)) { Audio.Instance?.Play(Audio.Sound.Move); OpenPicker(); return; }
            if (tapped.HasFlag(Buttons.Bomb)) NextLength();
            if (tapped.HasFlag(Buttons.Skill) && settings.Couch != CouchMode.Duel) NextBot();
        }
        _wiring.Text = Wiring();
        _wait = _sides.All(s => s.Ready) ? _wait + (float)delta : 0;
        if (_wait < Beat) return;
        SetProcess(false);
        if (settings.Couch != CouchMode.Trail && settings.Map is ArenaStore.Fresh or ArenaStore.Daily) _wiring.Text = "正在排場地，馬上就好……";
        settings.Save();
        StartRequested?.Invoke();
    }

    private string MapName()
    {
        if (settings.Map == ArenaStore.Daily) return _today is { } d ? $"今日「{d.Name}」" : "今日場地";
        if (settings.Map == ArenaStore.Fresh) return "全新場地";
        if (ArenaStore.Slot(settings.Map) is { } slot && _own[slot] is { } own) return own.Name != "" ? own.Name : ArenaEditor.NameOf(slot);
        return settings.Map >= 0 && settings.Map < Maps.All.Count ? Maps.All[settings.Map].Name : "隨機";
    }

    private string About(int map) => MapCard.Misfit(Maps.All[map], Players(settings), "隨機") is not "" and var misfit ? misfit : MapCard.Blurb(map);

    private void PickMap(int map)
    {
        settings.Map = map;
        Audio.Instance?.Play(Audio.Sound.Move);
        Describe();
    }

    private void OpenPicker()
    {
        if (Covering || settings.Couch == CouchMode.Trail) return;
        _wait = 0;
        int skipped = Maps.All.Count(m => settings.Skipped.Contains(m.Name));
        string randomAbout = skipped > 0
            ? skipped < Maps.All.Count ? $"每一局隨機挑一張場地，跳過 {skipped} 張" : "每一局隨機挑一張場地；全都不抽，只好照挑"
            : "每一局隨機挑一張場地";
        LobbyMenu.ArenaPicker.Entry[] entries =
        [
            new("隨機", "?", null, randomAbout, Palette.Ink, settings.Map == -1, () => PickMap(-1)),
            new("今日場地", "今", _today?.Build(), _today is { } d ? $"今日場地「{d.Name}」，每天一張，大家拿到的都一樣" : "每天一張，大家拿到的都一樣", Palette.Ink, settings.Map == ArenaStore.Daily, () => PickMap(ArenaStore.Daily)),
            new("全新場地", "新", null, "每一局都現排一張沒人玩過的場地", Palette.Ink, settings.Map == ArenaStore.Fresh, () => PickMap(ArenaStore.Fresh)),
            .. Enumerable.Range(0, ArenaStore.Slots).Where(slot => _own[slot] != null).Select(slot =>
            {
                ArenaMap own = _own[slot]!;
                int mapId = ArenaStore.MapOf(slot);
                return new LobbyMenu.ArenaPicker.Entry(own.Name != "" ? own.Name : ArenaEditor.NameOf(slot), "", own, MapCard.Gimmicks(own), Palette.Jade, settings.Map == mapId, () => PickMap(mapId));
            }),
            .. Enumerable.Range(0, Maps.All.Count).Select(i => new LobbyMenu.ArenaPicker.Entry(Maps.All[i].Name, "", Maps.All[i], About(i), Palette.Ink, settings.Map == i, () => PickMap(i), settings.Skipped.Contains(Maps.All[i].Name))),
        ];
        _picker = new(entries);
        _picker.Closed += () =>
        {
            _picker = null;
            _wait = 0;
            // 剛關掉視窗時手把 A / B 或鍵盤可能還按著，不能算成選職業或準備
            foreach (CouchPilot p in _pilots) p.Forget();
        };
        AddChild(_picker);
    }

    /// <summary>手把 Back 沒有被自訂給其他動作時，用來開啟選玩法視窗。</summary>
    private static bool BackFree => PlayerInput.Pad.ActionFor((int)JoyButton.Back) < 0;

    private void OpenTwist()
    {
        if (Covering || settings.Couch == CouchMode.Trail || settings.Map == ArenaStore.Daily) return;
        _wait = 0;
        _twistMenu = new(settings.Twist, PickTwist) { BackCloses = true };
        _twistMenu.Closed += () =>
        {
            _twistMenu = null;
            _wait = 0;
            // 剛關掉視窗時手把 A / B 或鍵盤可能還按著，不能算成選職業或準備
            foreach (CouchPilot p in _pilots) p.Forget();
        };
        AddChild(_twistMenu);
    }

    private void PickTwist(Twist chosen)
    {
        _wait = 0;
        if (chosen == settings.Twist) return;
        settings.Twist = chosen;
        // 換了特別玩法就取消所有人的準備，免得在 0.7 秒倒數中突然換掉規則
        foreach (Side side in _sides) side.Ready = false;
        Audio.Instance?.Play(Audio.Sound.Move);
        Describe();
    }

    private void NextLength()
    {
        if (Covering || settings.Couch == CouchMode.Trail) return;
        settings.MatchSeconds = RoomSettings.NextLength(settings.MatchSeconds);
        Audio.Instance?.Play(Audio.Sound.Move);
        Describe();
    }

    private void NextBot()
    {
        if (Covering || settings.Couch is CouchMode.Duel or CouchMode.Trail) return;
        settings.BotLevel = (BotLevel)(((int)settings.BotLevel + 1) % BotTuning.All.Count);
        Audio.Instance?.Play(Audio.Sound.Move);
        Describe();
    }

    private static string Wiring()
    {
        int crew = CouchPilot.Crew;
        string more = crew == CouchPilot.Most ? "" : $"　手把按 Start 就加入當 {crew + 1}P";
        string others = crew == 2 ? "2P " : "其他人";
        return CouchPilot.Sharing ? crew == 2 && CouchPilot.Pads().Count == 0 ? "1P、2P 用鍵盤的左右兩邊　接上手把最多四人" : $"1P、2P 用鍵盤的左右兩邊{more}"
            : CouchPilot.PadOf(0) < 0 ? $"1P 用鍵盤，{others}用手把{more}" : $"1P 用鍵盤或另一支手把，{others}用手把{more}";
    }

    /// <summary>哪幾個人一隊，剩下的位子由電腦補。</summary>
    private static string RivalText(int crew, int players)
    {
        string Side(int first) => string.Join("", Enumerable.Range(1, crew).Where(i => i % 2 == first % 2).Select(i => $"{i}P"));
        return $"{Side(1)} 對 {Side(2)}{(players > crew ? $"（{players / 2} 對 {players / 2}，電腦補位）" : "")}";
    }

    private void Describe()
    {
        bool trail = settings.Couch == CouchMode.Trail, daily = settings.Map == ArenaStore.Daily;
        // 今日場地固定一般玩法，但保留玩家原本選的 settings.Twist 不清掉
        Twist shown = daily ? Twist.None : settings.Twist;
        foreach (Side side in _sides) side.Drawn = !trail && shown == Twist.Lots;
        _mapButton.Visible = _twistButton.Visible = _lengthButton.Visible = !trail;
        _botButton.Visible = !trail && settings.Couch != CouchMode.Duel;
        _mapButton.Text = $"場地：{MapName()}";
        _twistButton.Disabled = daily;
        _twistButton.Text = $"特別玩法：{Twists.All[(int)shown].Name}";
        Color twistColor = shown != Twist.None ? Palette.Cinnabar : Palette.Ink;
        foreach (string state in (string[])["font_color", "font_hover_color", "font_pressed_color"])
            _twistButton.AddThemeColorOverride(state, twistColor);
        _lengthButton.Text = Ui.LengthText(settings.MatchSeconds);
        _botButton.Text = $"電腦：{BotTuning.All[(int)settings.BotLevel].Name}";
        if (trail)
        {
            var run = new Trail(true);
            _mode.Text = $"一起闖關　第 {run.Passed + 1} 關「{run.Map.Name}」";
            _rules.Text = $"{BotTuning.All[(int)run.Now.Level].Name}電腦，一人進{Trail.Goal(run.Now.Need)}就過關　剩 {run.Incense} 炷香";
            _twistNote.Text = "";
            return;
        }
        int players = Players(settings);
        _mode.Text = settings.Couch switch { CouchMode.Duel => players == 2 ? "兩人單挑" : $"只有{CouchPilot.People(players)}，沒有電腦", CouchMode.Melee => $"{players} 人混戰", CouchMode.Rivals => RivalText(CouchPilot.Crew, players), _ => $"同隊打電腦（{players / 2} 對 {players / 2}）" };
        string twistKey = BackFree && CouchPilot.Pads().Count > 0 ? "Enter／Back" : "Enter";
        string twistHint = daily ? "" : $"　{twistKey} 選特別玩法";
        _rules.Text = (settings.Couch == CouchMode.Duel ? "按「拋」換場地　「放」換時間" : "按「拋」換場地　「放」換時間　「技能」換電腦") + twistHint;
        if (daily && settings.Twist != Twist.None)
        {
            _twistNote.Text = "今日場地一律用一般玩法（原本選的特別玩法會保留）";
            _twistNote.LabelSettings.FontColor = Palette.InkSoft;
        }
        else if (shown != Twist.None)
        {
            var (name, how) = Twists.All[(int)shown];
            _twistNote.Text = $"特別玩法「{name}」：{how}";
            _twistNote.LabelSettings.FontColor = Palette.Cinnabar;
        }
        else
        {
            _twistNote.Text = "";
        }
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (Covering) return;
        if (e is InputEventJoypadButton { ButtonIndex: JoyButton.Start } start)
        {
            GetViewport().SetInputAsHandled();
            if (!start.Pressed || !CouchPilot.Toggle(start.Device)) return;
            Audio.Instance?.Play(Audio.Sound.Ready);
            Seat(true);
            return;
        }
        // 有人邀請時 Back 是加入鍵，讓給邀請卡
        if (e is InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.Back } back && !back.IsEcho() && BackFree && !(FriendWatch.Offering && PlayerInput.IsJoin(e)))
        {
            GetViewport().SetInputAsHandled();
            OpenTwist();
            return;
        }
        // Enter 不可被玩家自訂給任何動作，也不會與分鍵盤衝突，給沒有滑鼠或手把的玩家開選玩法視窗
        if (e is InputEventKey { Pressed: true, PhysicalKeycode: Key.Enter or Key.KpEnter } enter && !enter.IsEcho() && !enter.CtrlPressed && !enter.AltPressed && !enter.MetaPressed)
        {
            GetViewport().SetInputAsHandled();
            OpenTwist();
            return;
        }
        // 手把的 B 在這裡是技能鍵，不能當成返回
        if (!e.IsActionPressed(PlayerInput.Menu)) return;
        GetViewport().SetInputAsHandled();
        Leave();
    }

    private void Leave()
    {
        if (Covering) return;
        settings.Save();
        BackRequested?.Invoke();
    }

    /// <summary>一個人的那一半：會動的半身像、職業說明與自己的鍵。</summary>
    /// <param name="wide">三個人以上時比較窄，省掉長的說明。</param>
    private partial class Side(int seat, Profession job, int wide) : PanelContainer
    {
        private readonly Label _name = Ui.Centered("", 36, Palette.Ink), _skill = Ui.Centered("", 24, Palette.Cinnabar), _about = Ui.Centered("", 24, Palette.InkSoft),
            _keys = Ui.Centered("", 24, Palette.Ink), _state = Ui.Centered("", 36, Palette.InkSoft);
        private TextureRect _portrait = null!;
        private AtlasTexture _frames = null!;
        private float _since = 1;
        private bool _ready, _drawn;

        public Side() : this(0, default, 0) { }

        private bool Narrow => wide < 540;

        public Profession Job { get; private set; } = job;

        public new bool Ready
        {
            get => _ready;
            set => (_ready, _since) = (value, value ? 0 : _since);
        }

        /// <summary>玩法是「抽籤上陣」，這裡選的不算：人像變淡，說明也跟著改。</summary>
        public bool Drawn
        {
            set
            {
                if (_drawn == value) return;
                _drawn = value;
                // 還沒排好就設定時，排好後自己會寫
                if (IsNodeReady()) Describe();
            }
        }

        public override void _Ready()
        {
            AddThemeStyleboxOverride("panel", Ui.Skin("inset", 18, 6));
            var box = new VBoxContainer { CustomMinimumSize = new(wide, 0) };
            AddChild(box);
            box.AddThemeConstantOverride("separation", 2);
            box.AddChild(Ui.Centered($"{seat + 1}P", 36, Palette.Players[seat]));
            _portrait = Ui.Picture(Art.Portrait(Job, seat), 3);
            HBoxContainer middle = Ui.Row(Ui.Text("◀", 36, Palette.InkSoft), _portrait, Ui.Text("▶", 36, Palette.InkSoft));
            middle.AddThemeConstantOverride("separation", Narrow ? 8 : 36);
            box.AddChild(middle);
            // 說明長短不同，固定兩行高，換職業時版面才不會跳動
            (_about.AutowrapMode, _about.CustomMinimumSize) = (TextServer.AutowrapMode.Arbitrary, new(wide, 52));
            _about.Visible = !Narrow;
            foreach (Control c in (Control[])[_name, _skill, _about, _keys, _state]) box.AddChild(c);
            Choose(Job);
        }

        public void Choose(Profession job)
        {
            Job = job;
            _portrait.Texture = _frames = Art.Portrait(job, seat);
            _since = 0;
            Describe();
        }

        private void Describe()
        {
            ProfessionInfo info = Job.Info();
            _portrait.Modulate = new(1, 1, 1, _drawn ? .35f : 1);
            _name.Text = _drawn ? "抽籤上陣" : info.Name;
            _skill.Text = _drawn ? "開打時才抽職業" : $"{info.Skill}　冷卻 {info.CooldownTicks / MatchConfig.TickRate} 秒";
            _about.Text = _drawn ? "這裡選的這一局不算，換回別種玩法再用" : info.Summary.Replace("；", "；\n");
        }

        public void Show(CouchPilot pilot)
        {
            string Key(Buttons b) => pilot.NameOf(b);
            _keys.Text = Narrow ? $"{Key(Buttons.Left)} {Key(Buttons.Right)} 換職業\n{Key(Buttons.Down)} 換玩法\n{Key(Buttons.Bomb)} 放　{Key(PlayerInput.Throw)} 拋　{Key(Buttons.Skill)} 技能" : $"{Key(Buttons.Left)} {Key(Buttons.Right)} 換職業　{Key(Buttons.Down)} 換玩法\n放爆竹 {Key(Buttons.Bomb)}　拋出 {Key(PlayerInput.Throw)}　技能 {Key(Buttons.Skill)}";
            _state.Text = Ready ? "準備好了！" : Narrow ? $"{Key(Buttons.Jump)} 準備" : $"按 {Key(Buttons.Jump)}（跳）準備";
            _state.LabelSettings.FontColor = Ready ? Palette.Jade : Palette.InkSoft;
        }

        public override void _Process(double delta) => Art.AnimatePortrait(_frames, _since += (float)delta, job: Job, suit: Palette.Suited(seat, Job));
    }
}
