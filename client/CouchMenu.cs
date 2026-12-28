using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>幾個人用同一台電腦時怎麼打：只有自己人、加入電腦混戰、同隊打電腦，或一起闖關。</summary>
public enum CouchMode { Duel, Melee, Allies, Trail }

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
    private readonly HBoxContainer _body = Ui.Row();
    private readonly Label _title = Ui.Centered("", 36, Palette.Cinnabar), _mode = Ui.Text("", 24, Palette.Cinnabar), _rules = Ui.Centered("", 24, Palette.InkSoft), _wiring = Ui.Centered("", 24, Palette.Jade);
    private float _wait;

    public event Action? StartRequested, BackRequested;

    public CouchMenu() : this(new()) { }

    public static int Players(Settings s) => s.Couch switch
    {
        CouchMode.Duel => CouchPilot.Crew,
        CouchMode.Melee => Math.Max(s.PlayerCount, CouchPilot.Crew),
        CouchMode.Trail => Trail.Players,
        // 兩隊一樣多人
        _ => Math.Max(s.PlayerCount / 2, CouchPilot.Crew) * 2,
    };

    public override void _Ready()
    {
        Palette.Assign([.. Enumerable.Repeat(Teams.None, CouchPilot.Most)]);
        VBoxContainer box = Ui.Screen(this);
        box.AddThemeConstantOverride("separation", 10);
        box.AddChild(_title);
        box.AddChild(_body);
        HBoxContainer mode = Ui.Row(_mode, _rules);
        box.AddChild(mode);
        box.AddChild(_wiring);
        Button back = Ui.Small("返回（Esc）", Leave);
        // 方向鍵與空白鍵是選職業用的，不能同時按到按鈕
        back.FocusMode = FocusModeEnum.None;
        box.AddChild(Ui.Row(back));
        CouchPilot.DropMissing();
        Seat();
    }

    private Profession Job(int seat) => seat == 0 ? settings.Profession : settings.Guests[seat - 1];

    /// <summary>依人數重排；有人進出時大家重新準備。</summary>
    private void Seat()
    {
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
        if (CouchPilot.DropMissing()) Seat();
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
            if (!tapped.HasFlag(Buttons.Down)) continue;
            settings.Couch = (CouchMode)(((int)settings.Couch + 1) % Enum.GetValues<CouchMode>().Length);
            Audio.Instance?.Play(Audio.Sound.Move);
            Describe();
        }
        _wiring.Text = Wiring();
        _wait = _sides.All(s => s.Ready) ? _wait + (float)delta : 0;
        if (_wait < Beat) return;
        SetProcess(false);
        if (settings.Couch != CouchMode.Trail && settings.Map is ArenaStore.Fresh or ArenaStore.Daily) _wiring.Text = "正在排場地，馬上就好……";
        settings.Save();
        StartRequested?.Invoke();
    }

    private static string Wiring()
    {
        int crew = CouchPilot.Crew;
        string more = crew == CouchPilot.Most ? "" : $"　手把按 Start 就加入當 {crew + 1}P";
        string others = crew == 2 ? "2P " : "其他人";
        return CouchPilot.Sharing ? crew == 2 && CouchPilot.Pads().Count == 0 ? "1P、2P 用鍵盤的左右兩邊　接上手把最多四人" : $"1P、2P 用鍵盤的左右兩邊{more}"
            : CouchPilot.PadOf(0) < 0 ? $"1P 用鍵盤，{others}用手把{more}" : $"1P 用鍵盤或另一支手把，{others}用手把{more}";
    }

    private void Describe()
    {
        if (settings.Couch == CouchMode.Trail)
        {
            var trail = new Trail(true);
            _mode.Text = $"一起闖關　第 {trail.Passed + 1} 關「{trail.Map.Name}」";
            _rules.Text = $"{BotTuning.All[(int)trail.Now.Level].Name}電腦，一人進{Trail.Goal(trail.Now.Need)}就過關　剩 {trail.Incense} 炷香";
            return;
        }
        int players = Players(settings);
        _mode.Text = settings.Couch switch { CouchMode.Duel => players == 2 ? "兩人單挑" : $"只有{CouchPilot.People(players)}，沒有電腦", CouchMode.Melee => $"{players} 人混戰", _ => $"同隊打電腦（{players / 2} 對 {players / 2}）" };
        string bots = settings.Couch == CouchMode.Duel ? "" : $"　電腦：{BotTuning.All[(int)settings.BotLevel].Name}";
        _rules.Text = $"{Ui.LengthText(settings.MatchSeconds)}{bots}　場地、時間等在上一頁改";
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventJoypadButton { ButtonIndex: JoyButton.Start } start)
        {
            GetViewport().SetInputAsHandled();
            if (!start.Pressed || !CouchPilot.Toggle(start.Device)) return;
            Audio.Instance?.Play(Audio.Sound.Ready);
            Seat();
            return;
        }
        // 手把的 B 在這裡是技能鍵，不能當成返回
        if (!e.IsActionPressed(PlayerInput.Menu)) return;
        GetViewport().SetInputAsHandled();
        Leave();
    }

    private void Leave()
    {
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
        private bool _ready;

        public Side() : this(0, default, 0) { }

        private bool Narrow => wide < 540;

        public Profession Job { get; private set; } = job;

        public new bool Ready
        {
            get => _ready;
            set => (_ready, _since) = (value, value ? 0 : _since);
        }

        public override void _Ready()
        {
            AddThemeStyleboxOverride("panel", Ui.Skin("inset", 18, 10));
            var box = new VBoxContainer { CustomMinimumSize = new(wide, 0) };
            AddChild(box);
            box.AddThemeConstantOverride("separation", 4);
            box.AddChild(Ui.Centered($"{seat + 1}P", 36, Palette.Players[seat]));
            _portrait = Ui.Picture(Art.Portrait(Job, seat), 3);
            HBoxContainer middle = Ui.Row(Ui.Text("◀", 36, Palette.InkSoft), _portrait, Ui.Text("▶", 36, Palette.InkSoft));
            middle.AddThemeConstantOverride("separation", Narrow ? 8 : 36);
            box.AddChild(middle);
            // 說明長短不同，固定兩行高，換職業時版面才不會跳動
            (_about.AutowrapMode, _about.CustomMinimumSize) = (TextServer.AutowrapMode.Arbitrary, new(wide, 60));
            _about.Visible = !Narrow;
            foreach (Control c in (Control[])[_name, _skill, _about, _keys, _state]) box.AddChild(c);
            Choose(Job);
        }

        public void Choose(Profession job)
        {
            ProfessionInfo info = (Job = job).Info();
            _portrait.Texture = _frames = Art.Portrait(job, seat);
            _since = 0;
            _name.Text = info.Name;
            _skill.Text = $"{info.Skill}　冷卻 {info.CooldownTicks / MatchConfig.TickRate} 秒";
            _about.Text = info.Summary.Replace("；", "；\n");
        }

        public void Show(CouchPilot pilot)
        {
            string Key(Buttons b) => pilot.NameOf(b);
            _keys.Text = Narrow ? $"{Key(Buttons.Left)} {Key(Buttons.Right)} 換職業\n{Key(Buttons.Down)} 換玩法\n{Key(Buttons.Bomb)} 放　{Key(PlayerInput.Throw)} 拋　{Key(Buttons.Skill)} 技能" : $"{Key(Buttons.Left)} {Key(Buttons.Right)} 換職業　{Key(Buttons.Down)} 換玩法\n放爆竹 {Key(Buttons.Bomb)}　拋出 {Key(PlayerInput.Throw)}　技能 {Key(Buttons.Skill)}";
            _state.Text = Ready ? "準備好了！" : Narrow ? $"{Key(Buttons.Jump)} 準備" : $"按 {Key(Buttons.Jump)}（跳）準備";
            _state.LabelSettings.FontColor = Ready ? Palette.Jade : Palette.InkSoft;
        }

        public override void _Process(double delta) => Art.AnimatePortrait(_frames, _since += (float)delta, job: Job);
    }
}
