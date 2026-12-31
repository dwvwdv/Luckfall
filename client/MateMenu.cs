using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>大廳裡 2P、3P、4P 的那一頁：用同一台電腦一起進房的人選職業、換隊。手把按 Start 加入或退出，準備跟著 1P。</summary>
public sealed partial class MateMenu(NetSession session, Settings settings) : Panel
{
    private readonly Label _title = Ui.Centered("", 48, Palette.Cinnabar), _keys = Ui.Centered("", 24, Palette.Jade);
    private readonly HBoxContainer _body = Ui.Row();
    private Side[] _sides = [];
    private Action? _close;

    public MateMenu() : this(new(), new()) { }

    public override void _Ready()
    {
        ZIndex = 20;
        _close = Ui.Cover(this);
        VBoxContainer box = Ui.Screen(this, .6f);
        foreach (Control c in (Control[])[_title, _body, _keys, Ui.Row(Ui.Small("返回", Close))]) box.AddChild(c);
        Seat();
    }

    /// <summary>依人數重排。</summary>
    private void Seat()
    {
        int count = session.Guests.Count;
        foreach (Side old in _sides) old.QueueFree();
        _sides = [.. Enumerable.Range(0, count).Select(i => new Side(session, settings, i, count switch { 1 => 620, 2 => 420, _ => 340 }))];
        foreach (Side side in _sides) _body.AddChild(side);
        _body.AddThemeConstantOverride("separation", 16);
        (_title.Text, _title.Visible) = ($"{CouchPilot.People(count + 1)}同機", count > 1);
        _sides[^1].Focus();
    }

    public override void _Process(double delta)
    {
        int count = session.Guests.Count;
        if (count == 0) { Close(); return; }
        if (count != _sides.Length) Seat();
        string Keys(int seat, string who)
        {
            var p = new CouchPilot(seat);
            return $"{who}　{p.NameOf(Buttons.Left)} {p.NameOf(Buttons.Right)} 走　{p.NameOf(Buttons.Jump)} 跳　{p.NameOf(Buttons.Bomb)} 放　{p.NameOf(PlayerInput.Throw)} 拋　{p.NameOf(Buttons.Skill)} 技能";
        }
        string pads = string.Join("、", Enumerable.Range(3, count - 1).Select(i => $"{i}P"));
        string more = !Room ? "" : CouchPilot.Pads().Count == 0 ? "接上手把最多四個人" : $"手把按 Start 就加入當 {count + 2}P";
        _keys.Text = string.Join("\n", ((string[])[Keys(0, "1P"), Keys(1, CouchPilot.Sharing || count == 1 ? "2P" : $"2P、{pads}"), CouchPilot.Sharing && count > 1 ? Keys(2, pads) : "", more]).Where(t => t != ""));
    }

    /// <summary>還坐得下一個人。</summary>
    private bool Room => session.Guests.Count < Mates.Most && session.Client.Lobby is { } l && l.Seats.Length < MatchSim.MaxPlayers;

    /// <summary>這支手把加入，已經加入的就退出。</summary>
    private void Toggle(int pad)
    {
        int joined = Array.IndexOf(CouchPilot.Roster(), pad);
        if (joined >= 0) session.Leave(joined + 1);
        // 有人回來時手把沒接上，先把手把給他，不另外加人
        else if (CouchPilot.Roster().Length < session.Guests.Count - 1) CouchPilot.Toggle(pad);
        else if (Room && CouchPilot.Toggle(pad)) session.Bring(settings.Guests[session.Guests.Count]);
        else return;
        Audio.Instance?.Play(Audio.Sound.Ready);
    }

    public void Close()
    {
        _close?.Invoke();
        _close = null;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventJoypadButton { ButtonIndex: JoyButton.Start } start)
        {
            GetViewport().SetInputAsHandled();
            if (start.Pressed) Toggle(start.Device);
            return;
        }
        if (!PlayerInput.IsBack(e)) return;
        GetViewport().SetInputAsHandled();
        Close();
    }

    /// <summary>一個人的那一格。</summary>
    /// <param name="at">0 是 2P。</param>
    /// <param name="wide">兩個人以上時比較窄，省掉長的說明。</param>
    private sealed partial class Side(NetSession session, Settings settings, int at, int wide) : PanelContainer
    {
        private readonly Label _name = Ui.Centered("", 36, Palette.Ink), _skill = Ui.Centered("", 24, Palette.Cinnabar), _about = Ui.Centered("", 24, Palette.InkSoft);
        private TextureRect _portrait = null!;
        private Button _side = null!, _next = null!;
        private float _since = 1;
        /// <summary>上次送出的職業與送出後過了多久。</summary>
        private Profession? _asked;
        private float _picked;

        public Side() : this(new(), new(), 0, 0) { }

        private Profession Job
        {
            get => settings.Guests[at];
            set => settings.Guests[at] = value;
        }

        /// <summary>他的連線；剛離開、這一格還沒收掉時是 null。</summary>
        private NetClient? Client => at < session.Guests.Count ? session.Guests[at].Client : null;
        private LobbySeat? Seat => Client is { State: NetState.Lobby, Lobby: { } l } ? l.Seats[l.LocalSeat] : null;

        public void Focus() => _next.GrabFocus();

        public override void _Ready()
        {
            AddThemeStyleboxOverride("panel", Ui.Skin("inset", 18, 6));
            var box = new VBoxContainer { CustomMinimumSize = new(wide, 0) };
            box.AddThemeConstantOverride("separation", 8);
            AddChild(box);
            box.AddChild(Ui.Centered($"{at + 2}P", 36, Palette.Cinnabar));
            _portrait = Ui.Picture(Art.Portrait(Job, at + 1), 3);
            Button last = Ui.Small("◀", () => Turn(-1));
            _next = Ui.Small("▶", () => Turn(1));
            foreach (Button b in (Button[])[last, _next]) (b.CustomMinimumSize, b.SizeFlagsVertical) = (new(72, 0), SizeFlags.ShrinkCenter);
            HBoxContainer middle = Ui.Row(last, _portrait, _next);
            middle.AddThemeConstantOverride("separation", wide < 620 ? 12 : 36);
            box.AddChild(middle);
            // 說明長短不同，固定兩行高，換職業時版面才不會跳動
            (_about.AutowrapMode, _about.CustomMinimumSize, _about.Visible) = (TextServer.AutowrapMode.Arbitrary, new(wide, 60), wide >= 620);
            foreach (Label l in (Label[])[_name, _skill, _about]) box.AddChild(l);
            _side = Ui.Small("", () => { if (Seat is { } s) Client!.PickSide(Teams.Other(s.Team)); });
            Button leave = Ui.Small($"{at + 2}P 離開", () => { if (Client != null) session.Leave(at); });
            // 三個人時一格很窄，分隊的「換到哪隊」出現後兩顆並排會撐寬整個視窗
            foreach (Button b in (Button[])[_side, leave]) (b.CustomMinimumSize, b.SizeFlagsHorizontal) = (new(Math.Min(220, (wide - 16) / 2), 0), SizeFlags.ExpandFill);
            box.AddChild(Ui.Row(_side, leave));
            Describe();
            _Process(0);
        }

        private void Turn(int step)
        {
            Job = (Profession)(((int)Job + step + Professions.All.Count) % Professions.All.Count);
            settings.Save();
            Describe();
            _since = 0;
            Audio.Instance?.Play(Audio.Sound.Move);
        }

        private void Describe()
        {
            ProfessionInfo info = Job.Info();
            _portrait.Texture = Art.Portrait(Job, at + 1);
            (_name.Text, _about.Text) = (info.Name, info.Summary.Replace("；", "；\n"));
            _skill.Text = $"{info.Skill}　冷卻 {info.CooldownTicks / MatchConfig.TickRate} 秒";
        }

        public override void _Process(double delta)
        {
            if (Client == null) return;
            Art.AnimatePortrait((AtlasTexture)_portrait.Texture, _since += (float)delta, job: Job);
            // 連線還沒好時先選也沒關係，進房後再送。大廳回來要一點時間，這段期間不必每格都送
            _picked += (float)delta;
            if (Seat is { } s && s.Profession != Job && (_asked != Job || _picked > 1))
            {
                Client.Pick(Job);
                (_asked, _picked) = (Job, 0);
            }
            int team = Seat?.Team ?? Teams.None;
            _side.Visible = team != Teams.None;
            if (_side.Visible) _side.Text = $"換到{Teams.Names[Teams.Other(team)]}";
        }
    }
}
