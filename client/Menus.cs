using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>主選單與連線大廳。</summary>
public partial class MainMenu(Settings settings, string? notice) : Panel
{
    public event Action? SoloRequested, OnlineRequested, MatchmakingRequested;

    public MainMenu() : this(new(), null) { }

    public override void _Ready()
    {
        Ui.Backdrop(this);
        Button solo = Ui.Dress(Ui.Button("單機對戰", () => Go(SoloRequested)), Ui.Look.Main);
        Button count = null!;
        count = Ui.Small("", () =>
        {
            (settings.PlayerCount, settings.Teamed) = RoomSettings.NextFill(settings.PlayerCount, settings.Teamed);
            count.Text = CountText();
        });
        count.Text = CountText();
        var card = new MapCard();
        Button map = null!;
        string MapText() => settings.Map < 0 ? "場地：隨機" : $"場地：{Maps.All[settings.Map].Name}";
        map = Ui.Small("", () =>
        {
            settings.Map = settings.Map + 1 < Maps.All.Count ? settings.Map + 1 : -1;
            map.Text = MapText();
            card.Show(settings.Map);
        });
        map.Text = MapText();
        card.Show(settings.Map);
        Button level = null!;
        string LevelText() => $"電腦：{BotTuning.All[(int)settings.BotLevel].Name}";
        level = Ui.Small("", () =>
        {
            settings.BotLevel = (BotLevel)(((int)settings.BotLevel + 1) % BotTuning.All.Count);
            level.Text = LevelText();
        });
        level.Text = LevelText();
        Button length = null!;
        length = Ui.Small("", () =>
        {
            settings.MatchSeconds = RoomSettings.NextLength(settings.MatchSeconds);
            length.Text = Ui.LengthText(settings.MatchSeconds);
        });
        length.Text = Ui.LengthText(settings.MatchSeconds);

        // 左邊是標題與主要行動，右邊紙牌放出戰前的選擇
        var left = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        left.AddThemeConstantOverride("separation", 14);
        left.AddChild(Ui.Picture(Ui.Image("title")));
        left.AddChild(_slogan = Slogan("沒有死亡，只有誰的運氣更好"));
        const string goal = "時間到時，氣運最多的人贏";
        Label about = _about = Slogan(goal);
        about.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        left.AddChild(about);
        if (notice != null)
        {
            Label warning = Ui.Centered(notice, 24, Palette.Cinnabar);
            warning.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            left.AddChild(Ui.Plate(warning));
        }
        left.AddChild(new Control { CustomMinimumSize = new(0, 6) });
        Button online = Ui.Button("連線對戰", () => Go(OnlineRequested));
        foreach (var (b, text) in ((Button, string)[])
        [
            (solo, goal), (Ui.Button("線上配對", () => Go(MatchmakingRequested)), "自動找對手，或用房號約朋友"),
            (online, "自己開房，或加入朋友的房間"), (Ui.Small("離開遊戲", () => GetTree().Quit()), goal),
        ])
        {
            // 選到或指到時才說明，不必多占一行
            b.FocusEntered += () => about.Text = text;
            b.MouseEntered += () => about.Text = text;
            b.CustomMinimumSize = new(320, 0);
            b.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
            left.AddChild(b);
        }

        var right = new VBoxContainer();
        right.AddThemeConstantOverride("separation", 12);
        right.AddChild(Ui.Text("選擇職業", 24, Palette.Cinnabar));
        var picker = new ProfessionPicker(settings);
        right.AddChild(picker);
        right.AddChild(Ui.Text("單機設定", 24, Palette.Cinnabar));
        right.AddChild(Ui.Row(count, length, level, map));
        right.AddChild(card);
        right.AddChild(Ui.Text("聲音、畫面與操作", 24, Palette.Cinnabar));
        right.AddChild(Ui.OptionsRow(this, settings));
        // 時間與場地的字數會變，留好最長的寬度才不會每按一次就推擠版面
        foreach (var (b, width) in ((Button, int)[])[(count, 158), (length, 190), (level, 160), (map, 172)]) b.CustomMinimumSize = new(width, 0);

        var center = new CenterContainer();
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        HBoxContainer page = Ui.Row(left, Ui.Plate(right, "plate", 24));
        page.AddThemeConstantOverride("separation", 48);
        center.AddChild(page);
        AddChild(center);
        // 版本不同不能連線，要讓朋友對得起來
        Label version = Ui.Text($"版本 {Updater.Version}", 24, Palette.InkSoft, Palette.Paper);
        version.Position = new(16, 8);
        AddChild(version);
        // 往右先到職業與單機設定，否則會直接跳到最底下的音量
        solo.FocusNeighborRight = solo.GetPathTo(picker.Selected);
        online.FocusNeighborRight = online.GetPathTo(count);
        solo.GrabFocus();
    }

    private Label _slogan = null!, _about = null!;
    private Button? _update;

    /// <summary>在標題下放一個更新按鈕，取代那裡的標語。</summary>
    /// <param name="why">為什麼沒有自動更新；空白就不說明。</param>
    public void ShowUpdate(string text, string why, Action pressed)
    {
        ClearUpdate();
        _update = Ui.Small(text, pressed);
        (_update.CustomMinimumSize, _update.SizeFlagsHorizontal) = (new(320, 0), SizeFlags.ShrinkCenter);
        _update.FocusEntered += Explain;
        _update.MouseEntered += Explain;
        _slogan.AddSibling(_update);
        _slogan.Visible = false;
        // 多了按鈕和一行說明，排緊一點才放得進 720
        ((VBoxContainer)_slogan.GetParent()).AddThemeConstantOverride("separation", 8);
        if (why != "") Explain();
        void Explain() => _about.Text = why == "" ? "下載後會自動重新開啟" : why;
    }

    public void ClearUpdate()
    {
        _update?.QueueFree();
        _update = null;
        _slogan.Visible = true;
        ((VBoxContainer)_slogan.GetParent()).AddThemeConstantOverride("separation", 14);
    }

    private void Go(Action? action)
    {
        settings.Save();
        action?.Invoke();
    }

    private static Label Slogan(string text)
    {
        Label label = Ui.Text(text, 24, Palette.Ink, Palette.Paper);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        return label;
    }

    private string CountText() => Ui.CountText(settings.PlayerCount, settings.Teamed);
}

/// <summary>連線對戰：同一個網路的房間會自動列出，也可以手動輸入位址。</summary>
public partial class OnlineMenu(Settings settings, string? notice) : Panel
{
    private readonly LanBrowser _browser = new();
    private readonly (Button Button, LanBeacon Beacon, string Address)[] _slots = new (Button, LanBeacon, string)[LanRoomList.MaxRooms];
    private Label _search = null!;

    public event Action? HostRequested, JoinRequested, BackRequested;
    public event Action<string, int>? LanRoomPicked;

    public OnlineMenu() : this(new(), null) { }

    public override void _Ready()
    {
        AddChild(_browser);
        VBoxContainer box = Ui.Screen(this);
        // 四間房加一行通知時剛好放得進 720
        box.AddThemeConstantOverride("separation", 10);
        box.AddChild(Ui.Centered("連線對戰", 48, Palette.Cinnabar));
        if (notice != null) box.AddChild(Ui.Centered(notice, 24, Palette.Cinnabar));

        LineEdit name = Ui.Field(settings.PlayerName, Wire.MaxNameLength, t => settings.PlayerName = Wire.CleanName(t));
        Button host = Ui.Dress(Ui.Button("開房間", () => Go(HostRequested)), Ui.Look.Main);
        Button internet = null!;
        internet = Ui.Small(InternetText(), () => { settings.OpenToInternet = !settings.OpenToInternet; internet.Text = InternetText(); });
        internet.CustomMinimumSize = new(230, 0);
        box.AddChild(Ui.Row(Ui.Text("名字", 24, Palette.Ink), name, host, internet));

        box.AddChild(_search = Ui.Centered("", 24, Palette.InkSoft));
        var list = new VBoxContainer();
        list.AddThemeConstantOverride("separation", 4);
        box.AddChild(list);
        for (int i = 0; i < _slots.Length; i++)
        {
            int slot = i;
            _slots[i].Button = Ui.Small("", () => { settings.Save(); LanRoomPicked?.Invoke(_slots[slot].Address, _slots[slot].Beacon.Port); });
            _slots[i].Button.CustomMinimumSize = new(600, 0);
            _slots[i].Button.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
            _slots[i].Button.Visible = false;
            list.AddChild(_slots[i].Button);
        }

        LineEdit address = Ui.Field(settings.Address, 64, t => settings.Address = t.Trim());
        address.PlaceholderText = "朋友給你的位址";
        LineEdit room = Ui.Field(settings.Room, Wire.MaxRoomLength, t => settings.Room = Wire.CleanRoom(t));
        room.PlaceholderText = "可不填";
        room.CustomMinimumSize = new(130, 0);
        box.AddChild(Ui.Row(Ui.Text("位址", 24, Palette.Ink), address, Ui.Text("房號", 24, Palette.Ink), room, Ui.Button("加入", () => Go(JoinRequested))));
        box.AddChild(Ui.Row(Ui.Small("返回", () => Go(BackRequested))));
        host.GrabFocus();
    }

    private string InternetText() => $"外網朋友加入：{(settings.OpenToInternet ? "開" : "關")}";

    public override void _Process(double delta)
    {
        var rooms = _browser.Rooms.ToArray();
        _search.Text = !_browser.Listening ? "無法搜尋同一個網路的房間，請手動輸入位址"
            : rooms.Length == 0 ? "正在尋找同一個網路的房間……" : "同一個網路的房間";
        for (int i = 0; i < _slots.Length; i++)
        {
            Button b = _slots[i].Button;
            b.Visible = i < rooms.Length;
            if (!b.Visible) continue;
            (_slots[i].Beacon, _slots[i].Address) = rooms[i];
            LanBeacon r = rooms[i].Beacon;
            b.Text = $"{r.Host} 的房間　{r.Humans}/{MatchSim.MaxPlayers} 人　{(!r.CanJoin ? "已滿" : r.Playing ? "對局中，可接手電腦" : "等待中")}";
            b.Disabled = !r.CanJoin;
        }
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!e.IsActionPressed(PlayerInput.Menu)) return;
        GetViewport().SetInputAsHandled();
        Go(BackRequested);
    }

    private void Go(Action? action)
    {
        settings.Save();
        action?.Invoke();
    }
}

public partial class LobbyMenu(NetSession session, Settings settings, Func<string> hint, Func<string, Control>? invite = null) : Panel
{
    /// <summary>聊天疊在座位表下半；人多時那裡坐滿了，改疊在職業說明上，才看得到誰準備好了。</summary>
    public Rect2 ChatArea => (Lobby?.Seats.Length > RoomyTable ? _picker : (Control)_table).GetGlobalRect();
    private const int RoomyTable = 4;
    private ProfessionPicker _picker = null!;
    private PanelContainer _table = null!;
    private Label _status = null!, _place = null!, _tip = null!;
    /// <summary>這一局的場地，不是房主的人也看得到。</summary>
    private readonly MapCard.Thumb _thumb = new();
    private Seat[] _seats = [];
    private Button _ready = null!, _map = null!, _fill = null!, _level = null!, _length = null!, _side = null!;

    public event Action? LeaveRequested, ChatRequested;

    public LobbyMenu() : this(new(), new(), () => "") { }

    public override void _Ready()
    {
        VBoxContainer box = Ui.Screen(this);
        // 滿 8 人、位址又折成兩行時剛好放得下
        box.AddThemeConstantOverride("separation", 8);
        var title = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        title.AddThemeConstantOverride("separation", 0);
        foreach (Label l in (Label[])[Ui.Text("大廳", 48, Palette.Cinnabar), _status = Ui.Text("連線中……", 24, Palette.Ink), _place = Ui.Text("", 24, Palette.InkSoft)]) title.AddChild(l);
        HBoxContainer top = Ui.Row(_thumb, title);
        top.AddThemeConstantOverride("separation", 20);
        box.AddChild(top);
        // 座位直排在職業牌旁邊，滿 8 人也不會把整頁撐高
        var seats = new VBoxContainer { CustomMinimumSize = new(430, 0) };
        seats.AddThemeConstantOverride("separation", 0);
        _seats = [.. Enumerable.Range(0, MatchSim.MaxPlayers).Select(_ => new Seat(name => { session.Client.Evict(name); _ready.GrabFocus(); }) { Visible = false })];
        foreach (Seat seat in _seats) seats.AddChild(seat);
        _picker = new(settings);
        _picker.Picked += p => { if (session.Client.State == NetState.Lobby) session.Client.Pick(p); };
        HBoxContainer middle = Ui.Row(_table = Ui.Plate(seats, "inset", 12), _picker);
        middle.AddThemeConstantOverride("separation", 28);
        box.AddChild(middle);
        _map = Setting("場地", s => s with { MapIndex = s.MapIndex is not { } m ? 0 : m + 1 < Maps.All.Count ? m + 1 : null });
        _level = Setting("電腦", s => s with { BotLevel = (BotLevel)(((int)s.BotLevel + 1) % BotTuning.All.Count) });
        _length = Setting("時間", s => s with { MatchSeconds = RoomSettings.NextLength(s.MatchSeconds) });
        _fill = Setting("人數", s => { var (players, teamed) = RoomSettings.NextFill(s.FillTo, s.Teamed); return s with { FillTo = players, Teamed = teamed }; });
        _side = Ui.Small("", () => { if (Lobby is { } l) session.Client.PickSide(Teams.Other(l.Seats[l.LocalSeat].Team)); });
        _side.Visible = false;
        box.AddChild(Ui.Row(_map, _fill, _side, _level, _length));
        // 電腦有好幾個區網位址時這行很長，讓它換行而不是撐寬紙牌
        _tip = Ui.Centered("", 24, Palette.InkSoft);
        (_tip.AutowrapMode, _tip.CustomMinimumSize) = (TextServer.AutowrapMode.WordSmart, new(1000, 0));
        box.AddChild(_tip);
        _ready = Ui.Dress(Ui.Button("準備", () => { if (Lobby is { } l) session.Client.SetReady(!l.Seats[l.LocalSeat].Ready); }), Ui.Look.Main);
        HBoxContainer actions = Ui.Row(_ready, Ui.Button("聊天（Enter）", () => ChatRequested?.Invoke()), Ui.Button("離開", () => LeaveRequested?.Invoke()));
        if (invite != null)
        {
            actions.AddChild(Ui.Button("邀請好友", () => { if (Lobby is { } l) AddChild(invite(l.Room)); }));
            actions.MoveChild(actions.GetChild(-1), 1);
        }
        box.AddChild(actions);
        _ready.GrabFocus();
    }

    private LobbyInfo? Lobby => session.Client.State == NetState.Lobby ? session.Client.Lobby : null;

    /// <summary>每按一次換下一個值的設定按鈕。顯示的永遠是伺服器回報的設定。</summary>
    private Button Setting(string label, Func<RoomSettings, RoomSettings> next)
    {
        Button b = Ui.Small(label, () => { if (Lobby is { } l) session.Client.SetRoom(next(l.Settings)); });
        b.Disabled = true;
        // 不能改的人還是要看得清楚這間房怎麼打，所以是一般文字，不是灰掉的按鈕
        b.AddThemeStyleboxOverride("disabled", new StyleBoxEmpty());
        b.AddThemeColorOverride("font_disabled_color", Palette.InkSoft);
        return b;
    }

    public override void _Process(double delta)
    {
        // 外網位址要等路由器回應才知道
        _tip.Text = hint();
        _tip.Visible = _tip.Text != "";
        LobbyInfo? lobby = Lobby;
        _ready.Disabled = lobby == null;
        if (lobby == null)
        {
            _status.Text = session.Reconnecting ? $"和伺服器失去連線，重新連線中（{session.Attempt}）……" : "連線中……";
            _map.Disabled = _fill.Disabled = _level.Disabled = _length.Disabled = true;
            return;
        }
        // 改設定會取消所有人的準備，所以以伺服器的狀態為準
        _ready.Text = lobby.Seats[lobby.LocalSeat].Ready ? "取消準備" : "準備";
        RoomSettings room = lobby.Settings;
        _map.Text = $"場地：{(room.MapIndex is { } m ? Maps.All[m].Name : "輪替")}";
        _level.Text = $"電腦：{BotTuning.All[(int)room.BotLevel].Name}";
        _length.Text = Ui.LengthText(room.MatchSeconds);
        _level.Disabled = !lobby.IsHost;
        _map.Disabled = !lobby.IsHost || lobby.MapLocked;
        _length.Disabled = !lobby.IsHost || lobby.LengthLocked;
        _fill.Text = Ui.CountText(room.FillTo, room.Teamed);
        int team = lobby.Seats[lobby.LocalSeat].Team;
        _side.Visible = team != Teams.None;
        if (_side.Visible) _side.Text = $"換到{Teams.Names[Teams.Other(team)]}";
        Palette.Assign([.. lobby.Seats.Select(s => s.Team)]);
        // 兩隊人數不同時，電腦會補到一樣多
        int total = Math.Max(room.Teamed ? Teams.Total([.. lobby.Seats.Select(s => s.Team)], room.FillTo) : room.FillTo, lobby.Seats.Length);
        _fill.Disabled = !lobby.IsHost || lobby.FillLocked;
        string start = lobby.SecondsLeft > 0 ? $"全員準備後開始，否則 {lobby.SecondsLeft} 秒後開局"
            : lobby.LengthLocked ? "有人準備後開始倒數"
            : lobby.IsHost ? "人到齊後按「準備」開始" : "等房主準備後開始";
        _status.Text = $"房號 {lobby.Room}，{start}{(lobby.Seats.Length < total ? $"，電腦補 {total - lobby.Seats.Length} 人" : "，沒有電腦")}";
        ArenaMap map = Maps.All[lobby.MapIndex];
        _place.Text = $"場地「{map.Name}」：{MapCard.Blurb(lobby.MapIndex)}";
        _thumb.Show(map);
        Control? focus = GetViewport().GuiGetFocusOwner();
        for (int i = 0; i < _seats.Length; i++)
        {
            _seats[i].Visible = i < lobby.Seats.Length;
            if (_seats[i].Visible) _seats[i].Show(lobby.Seats[i], i, i == lobby.HostSeat, i == lobby.LocalSeat, lobby.IsHost && lobby.CanEvict && i != lobby.LocalSeat);
        }
        // 焦點所在的請離按鈕跟著座位消失時，手把不能沒有落點
        if (focus is { } f && IsAncestorOf(f) && !f.IsVisibleInTree()) _ready.GrabFocus();
    }

    /// <summary>座位的一列：頭像、名字、準備狀態，房主另有請離按鈕。</summary>
    private partial class Seat(Action<string> evict) : HBoxContainer
    {
        private readonly AtlasTexture _head = Art.Head(Profession.Commoner);
        private readonly Label _name = Ui.Text("", 24, Palette.Ink), _state = Ui.Text("", 24, Palette.Ink);
        private Button _evict = null!;
        /// <summary>按過一次，再按才真的請離，免得手滑。</summary>
        private bool _armed;
        private bool _mine;

        public Seat() : this(_ => { }) { }

        private void Arm(bool armed)
        {
            _armed = armed;
            _evict.Text = armed ? "確定？" : "請離";
        }

        public override void _Ready()
        {
            _evict = Ui.Small("", () =>
            {
                bool sure = _armed;
                Arm(!sure);
                if (sure) evict(_name.Text);
            });
            // 比一列的頭像矮，滿 8 人時整頁高度不變；寬度固定，換字才不會推擠
            // 平常只有字，指到才出現底色；每列都加框會上下黏成一片
            var bare = new StyleBoxEmpty { ContentMarginLeft = 8, ContentMarginRight = 8 };
            _evict.AddThemeStyleboxOverride("normal", bare);
            foreach (string state in (string[])["hover", "pressed"]) _evict.AddThemeStyleboxOverride(state, Ui.Skin($"quiet_{state}", 8, 0));
            foreach (string color in (string[])["font_color", "font_hover_color", "font_pressed_color"]) _evict.AddThemeColorOverride(color, Palette.Cinnabar);
            _evict.CustomMinimumSize = new(92, 0);
            _evict.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            _evict.FocusExited += () => Arm(false);
            Arm(false);
            AddThemeConstantOverride("separation", 10);
            _name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            foreach (Control c in (Control[])[Ui.Picture(_head, 2), _name, _state, _evict]) AddChild(c);
        }

        public override void _Draw()
        {
            if (_mine) DrawRect(new(-6, 0, Size.X + 12, Size.Y), new Color(Palette.Gold, .4f));
        }

        public void Show(LobbySeat s, int index, bool host, bool mine, bool canEvict)
        {
            if (_mine != mine) { _mine = mine; QueueRedraw(); }
            // 前面有人離開時整列會換成別人，不能沿用剛才的確認
            if (_armed && _name.Text != s.Name) Arm(false);
            _evict.Visible = canEvict;
            _name.LabelSettings.FontColor = s.Team == Teams.None ? Palette.Ink : Palette.Team(s.Team);
            // 開打後的顏色照座位順序
            _head.Atlas = Art.Sheet(s.Profession, index);
            (_name.Text, _state.Text) = (s.Name, (host ? "房主・" : "") + (s.Ready ? "已準備" : "等待中"));
            _state.LabelSettings.FontColor = s.Ready ? Palette.Jade : Palette.InkSoft;
        }
    }
}
