using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>兩個人用同一台電腦時怎麼打：只有兩個人、加入電腦混戰、兩人同隊打電腦，或一起闖關。</summary>
public enum CouchMode { Duel, Melee, Allies, Trail }

/// <summary>
/// 兩人同機的準備頁：左右各站一個人，用自己對局時的鍵選職業，兩個人都按跳就開始。
/// 這裡不用一般的焦點，兩個人才能同時選；順便也先試過自己的鍵。
/// </summary>
public partial class CouchMenu(Settings settings) : Panel
{
    /// <summary>兩人都準備好之後停一下再開打，看得到對方也選好了。</summary>
    private const float Beat = .7f;

    private readonly CouchPilot[] _pilots = [new(0), new(1)];
    private readonly Side[] _sides = new Side[2];
    private readonly Label _mode = Ui.Text("", 24, Palette.Cinnabar), _rules = Ui.Centered("", 24, Palette.InkSoft), _wiring = Ui.Centered("", 24, Palette.Jade);
    private float _wait;

    public event Action? StartRequested, BackRequested;

    public CouchMenu() : this(new()) { }

    public static int Players(Settings s) => s.Couch switch
    {
        CouchMode.Duel => 2,
        CouchMode.Melee => s.PlayerCount,
        CouchMode.Trail => Trail.Players,
        // 兩隊一樣多人
        _ => s.PlayerCount / 2 * 2,
    };

    public override void _Ready()
    {
        Palette.Assign([Teams.None, Teams.None]);
        VBoxContainer box = Ui.Screen(this);
        box.AddThemeConstantOverride("separation", 10);
        box.AddChild(Ui.Centered("兩人同機", 36, Palette.Cinnabar));
        HBoxContainer body = Ui.Row(_sides[0] = new(0, settings.Profession), _sides[1] = new(1, settings.Partner));
        body.AddThemeConstantOverride("separation", 28);
        box.AddChild(body);
        HBoxContainer mode = Ui.Row(_mode, _rules);
        box.AddChild(mode);
        box.AddChild(_wiring);
        Button back = Ui.Small("返回（Esc）", Leave);
        // 方向鍵與空白鍵是選職業用的，不能同時按到按鈕
        back.FocusMode = FocusModeEnum.None;
        box.AddChild(Ui.Row(back));
        Describe();
    }

    public override void _Process(double delta)
    {
        for (int i = 0; i < 2; i++)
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
                if (i == 0) settings.Profession = side.Job; else settings.Partner = side.Job;
                Audio.Instance?.Play(Audio.Sound.Move);
            }
            if (!tapped.HasFlag(Buttons.Down)) continue;
            settings.Couch = (CouchMode)(((int)settings.Couch + 1) % Enum.GetValues<CouchMode>().Length);
            Audio.Instance?.Play(Audio.Sound.Move);
            Describe();
        }
        _wiring.Text = CouchPilot.Sharing ? "沒有接手把，鍵盤分成左右兩邊；接上手把就會給 2P 用" : CouchPilot.PadOf(0) < 0 ? "1P 用鍵盤，2P 用手把" : "1P 用鍵盤或第二支手把，2P 用第一支手把";
        _wait = _sides.All(s => s.Ready) ? _wait + (float)delta : 0;
        if (_wait < Beat) return;
        SetProcess(false);
        if (settings.Couch != CouchMode.Trail && settings.Map is ArenaStore.Fresh or ArenaStore.Daily) _wiring.Text = "正在排場地，馬上就好……";
        settings.Save();
        StartRequested?.Invoke();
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
        _mode.Text = settings.Couch switch { CouchMode.Duel => "兩人單挑", CouchMode.Melee => $"{players} 人混戰", _ => $"同隊打電腦（{players / 2} 對 {players / 2}）" };
        string bots = settings.Couch == CouchMode.Duel ? "" : $"　電腦：{BotTuning.All[(int)settings.BotLevel].Name}";
        _rules.Text = $"{Ui.LengthText(settings.MatchSeconds)}{bots}　場地、時間等在上一頁改";
    }

    public override void _UnhandledInput(InputEvent e)
    {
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
    private partial class Side(int seat, Profession job) : PanelContainer
    {
        private readonly Label _name = Ui.Centered("", 36, Palette.Ink), _skill = Ui.Centered("", 24, Palette.Cinnabar), _about = Ui.Centered("", 24, Palette.InkSoft),
            _keys = Ui.Centered("", 24, Palette.Ink), _state = Ui.Centered("", 36, Palette.InkSoft);
        private TextureRect _portrait = null!;
        private AtlasTexture _frames = null!;
        private float _since = 1;
        private bool _ready;

        public Side() : this(0, default) { }

        public Profession Job { get; private set; } = job;

        public new bool Ready
        {
            get => _ready;
            set => (_ready, _since) = (value, value ? 0 : _since);
        }

        public override void _Ready()
        {
            AddThemeStyleboxOverride("panel", Ui.Skin("inset", 18, 10));
            var box = new VBoxContainer { CustomMinimumSize = new(540, 0) };
            AddChild(box);
            box.AddThemeConstantOverride("separation", 4);
            box.AddChild(Ui.Centered($"{seat + 1}P", 36, Palette.Players[seat]));
            _portrait = Ui.Picture(Art.Portrait(Job, seat), 3);
            HBoxContainer middle = Ui.Row(Ui.Text("◀", 36, Palette.InkSoft), _portrait, Ui.Text("▶", 36, Palette.InkSoft));
            middle.AddThemeConstantOverride("separation", 36);
            box.AddChild(middle);
            // 說明長短不同，固定兩行高，換職業時版面才不會跳動
            (_about.AutowrapMode, _about.CustomMinimumSize) = (TextServer.AutowrapMode.Arbitrary, new(540, 60));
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
            _keys.Text = $"{Key(Buttons.Left)} {Key(Buttons.Right)} 換職業　{Key(Buttons.Down)} 換玩法\n放爆竹 {Key(Buttons.Bomb)}　拋出 {Key(PlayerInput.Throw)}　技能 {Key(Buttons.Skill)}";
            _state.Text = Ready ? "準備好了！" : $"按 {Key(Buttons.Jump)}（跳）準備";
            _state.LabelSettings.FontColor = Ready ? Palette.Jade : Palette.InkSoft;
        }

        public override void _Process(double delta) => Art.AnimatePortrait(_frames, _since += (float)delta);
    }
}
