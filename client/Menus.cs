using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>連線對戰：同一個網路的房間會自動列出，也可以手動輸入位址。</summary>
public partial class OnlineMenu(Settings settings, string? notice, Succession? heirs = null) : Panel
{
    private readonly LanBrowser _browser = new();
    private readonly (Button Button, LanBeacon Beacon, string Address)[] _slots = new (Button, LanBeacon, string)[LanRoomList.MaxRooms];
    private VBoxContainer _alone = null!;
    private Label _aloneHint = null!;
    private Label _search = null!;

    public event Action? HostRequested, TakeOverRequested, JoinRequested, BackRequested;
    public event Action<string, int>? LanRoomPicked;
    /// <summary>回到剛才沒打完的那一局。</summary>
    public event Action<ResumeFile>? ResumeRequested;

    public OnlineMenu() : this(new(), null) { }

    public override void _Ready()
    {
        AddChild(_browser);
        VBoxContainer box = Ui.Screen(this);
        Button? take = null;
        // 房主不在了就沒有對局可以回去
        ResumeFile? unfinished = heirs == null && ResumeFile.Load() is { Direct: true } seat ? seat : null;
        // 多一行通知時剛好放得進 720
        box.AddThemeConstantOverride("separation", 10);
        box.AddChild(Ui.Centered("連線對戰", 48, Palette.Cinnabar));
        if (heirs != null)
        {
            // 排在後面的人先等前面的接手，免得兩個人同時開房把大家拆成兩間
            _takeAt = heirs.Turn * TurnSeconds;
            string words = heirs.Turn == 0 ? $"{notice}。由你接手，或等別人接手就會自動跟過去" : $"{notice}。{heirs.First} 接手後就會自動跟過去";
            Label say = Ui.Text(words, 24, Palette.Cinnabar);
            (say.AutowrapMode, say.CustomMinimumSize) = (TextServer.AutowrapMode.Arbitrary, new(880, 0));
            box.AddChild(Ui.Row(say, take = _take = Ui.Small("接手開房", () => Go(TakeOverRequested))));
            Waiting(0);
        }
        else if (unfinished != null) box.AddChild(Ui.Row(Ui.Text(notice ?? "剛才的對局可能還沒打完，現在由電腦代打", 24, Palette.Cinnabar), take = Ui.Small("回到對局", () => ResumeRequested?.Invoke(unfinished))));
        else if (notice != null) box.AddChild(Ui.Centered(notice, 24, Palette.Cinnabar));

        LineEdit name = Ui.Field(settings.PlayerName, Wire.MaxNameLength, t => settings.PlayerName = Wire.CleanName(t));
        Button host = Ui.Dress(Ui.Button("開房間", () => Go(HostRequested)), Ui.Look.Main);
        Button internet = null!;
        internet = Ui.Small(InternetText(), () => { settings.OpenToInternet = !settings.OpenToInternet; internet.Text = InternetText(); });
        VBoxContainer open = Half("自己開房", 300);
        Label about = Ui.Text("同一個網路的朋友會直接看到你的房間；在外面的朋友要先打開下面這項", 24, Palette.InkSoft);
        (about.AutowrapMode, about.CustomMinimumSize) = (TextServer.AutowrapMode.Arbitrary, new(300, 0));
        // 手機切到別的程式時整個遊戲會停下來，連同這間房；太久沒回來，朋友會斷線
        Label stay = Ui.Text(Handheld.Is ? "切出遊戲時朋友會停住" : "", 24, Palette.InkSoft);
        (stay.AutowrapMode, stay.CustomMinimumSize) = (TextServer.AutowrapMode.Arbitrary, new(300, 0));
        stay.SizeFlagsVertical = SizeFlags.ExpandFill;
        foreach (Control c in (Control[])[Ui.Text("你的名字", 24, Palette.Ink), name, about, internet, stay, host]) open.AddChild(c);

        VBoxContainer join = Half("加入朋友", 620);
        join.AddChild(_search = Ui.Text("", 24, Palette.InkSoft));
        // 留好四間房的高度，找到房間時版面不會跳動；上面多了接手或回到對局那一排時少留一間，才放得進一頁
        var list = new VBoxContainer { CustomMinimumSize = new(0, take != null ? 3 * 56 + 2 * 4 : 4 * 56 + 3 * 4) };
        list.AddThemeConstantOverride("separation", 4);
        join.AddChild(Ui.Plate(list, "inset", 10));
        // 還沒有房間時由自己的角色等著，久了他會休息
        var figure = new Figure(settings, 3) { SizeFlagsHorizontal = SizeFlags.ShrinkCenter };
        _alone = new() { Alignment = BoxContainer.AlignmentMode.Center, SizeFlagsVertical = SizeFlags.ExpandFill };
        _alone.AddChild(figure);
        _alone.AddChild(_aloneHint = Ui.Centered("朋友開了房間就會出現在這裡", 24, Palette.InkSoft));
        list.AddChild(_alone);
        for (int i = 0; i < _slots.Length; i++)
        {
            int slot = i;
            _slots[i].Button = Ui.Small("", () => { settings.Save(); LanRoomPicked?.Invoke(_slots[slot].Address, _slots[slot].Beacon.Port); });
            _slots[i].Button.Visible = false;
            list.AddChild(_slots[i].Button);
        }
        LineEdit address = Ui.Field(settings.Address, 64, t => settings.Address = t.Trim());
        address.PlaceholderText = "朋友給你的位址";
        address.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        LineEdit room = Ui.Field(settings.Room, Wire.MaxRoomLength, t => settings.Room = Wire.CleanRoom(t));
        room.PlaceholderText = "房號可不填";
        room.CustomMinimumSize = new(160, 0);
        Button enter = Ui.Button("加入", () => Go(JoinRequested));
        enter.CustomMinimumSize = new(140, 0);
        join.AddChild(Ui.Text("看不到房間時，也可以輸入位址", 24, Palette.InkSoft));
        join.AddChild(Ui.Row(address, room, enter));

        HBoxContainer body = Ui.Row(open, new VSeparator(), join);
        body.AddThemeConstantOverride("separation", 28);
        box.AddChild(body);
        box.AddChild(Ui.Row(Ui.Small("返回", () => Go(BackRequested))));
        (take ?? host).GrabFocus();
    }

    /// <summary>左右兩半各自的直排，最上面是小標。</summary>
    private static VBoxContainer Half(string title, int width)
    {
        var half = new VBoxContainer { CustomMinimumSize = new(width, 0) };
        half.AddThemeConstantOverride("separation", 10);
        half.AddChild(Ui.Text(title, 24, Palette.Cinnabar));
        return half;
    }

    private string InternetText() => $"外網朋友加入：{(settings.OpenToInternet ? "開" : "關")}";

    /// <summary>每往後排一位，多等幾秒才能自己接手。</summary>
    private const float TurnSeconds = 4;
    private float _takeAt, _waited;
    private Button? _take;

    private void Waiting(double delta)
    {
        if (_take == null) return;
        _waited += (float)delta;
        int left = Mathf.CeilToInt(_takeAt - _waited);
        _take.Disabled = left > 0;
        _take.Text = left > 0 ? $"接手開房（{left}）" : "接手開房";
    }

    public override void _Process(double delta)
    {
        Waiting(delta);
        var rooms = _browser.Rooms.ToArray();
        if (heirs?.Find(rooms) is { } next)
        {
            LanRoomPicked?.Invoke(next.Address, next.Beacon.Port);
            return;
        }
        _search.Text = !_browser.Listening ? "無法搜尋同一個網路的房間，請手動輸入位址"
            : rooms.Length > 0 ? "同一個網路的房間"
            : _browser.Foreign is not { } foreign ? "正在尋找同一個網路的房間……"
            : foreign > Wire.Version ? "附近有房間，但對方的版本比較新，請更新遊戲" : "附近有房間，但對方是舊版，請對方更新遊戲";
        _alone.Visible = rooms.Length == 0;
        // 搜尋不了或附近的房間版本不同時，上面已經說了原因，下面不能再說朋友的房間會出現
        _aloneHint.Visible = _browser.Listening && _browser.Foreign == null;
        for (int i = 0; i < _slots.Length; i++)
        {
            Button b = _slots[i].Button;
            b.Visible = i < rooms.Length;
            if (!b.Visible) continue;
            (_slots[i].Beacon, _slots[i].Address) = rooms[i];
            LanBeacon r = rooms[i].Beacon;
            b.Text = $"{r.Host} 的房間　{r.Humans}/{MatchSim.MaxPlayers} 人　{(!r.CanJoin ? "已滿" : r.Playing ? "對局中，可以加入" : "等待中")}";
            b.Disabled = !r.CanJoin;
        }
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

public partial class LobbyMenu(NetSession session, Settings settings, Func<string> hint, Func<string, InvitePanel>? invite = null) : Panel
{
    /// <summary>聊天疊在座位表下半；人多時那裡坐滿了，改疊在職業說明上，才看得到誰準備好了。</summary>
    public Rect2 ChatArea => !_card.Visible ? _yard.ChatArea : (Lobby?.Seats.Length > RoomyTable ? _picker : (Control)_table).GetGlobalRect();
    private const int RoomyTable = 4;

    /// <summary>說話的人頭像跳一下，人多時才找得到是誰。</summary>
    public void Say(ChatLine line)
    {
        _seats.FirstOrDefault(s => s.Visible && s.Who == line.Name)?.Hop();
        _yard.Say(line);
    }
    private ProfessionPicker _picker = null!;
    private PanelContainer _table = null!;
    private Label _status = null!, _place = null!, _tip = null!;
    /// <summary>這一局的場地，不是房主的人也看得到。</summary>
    private readonly MapCard.Thumb _thumb = new();
    private Seat[] _seats = [];
    private Label _vacant = null!;
    private VBoxContainer _teamTools = null!;
    private Button _ready = null!, _map = null!, _fill = null!, _level = null!, _length = null!, _side = null!, _open = null!, _deal = null!, _redeal = null!, _twist = null!, _series = null!, _rest = null!, _mate = null!;

    public event Action? LeaveRequested, ChatRequested;
    /// <summary>我在大廳等的時候有人進來。</summary>
    public event Action? SomeoneCame;
    /// <summary>其他人都準備好了，只差我。</summary>
    public event Action? JustMe;
    private bool _justMe;
    private int _people = int.MaxValue, _readied = int.MaxValue;
    private float _time;

    private ulong _stirred;

    public LobbyMenu() : this(new(), new(), () => "") { }

    /// <summary>只差房主沒準備時，太久沒動靜就會先開局；人還在的話，動一下滑鼠或按鍵就繼續等。</summary>
    public override void _Input(InputEvent e)
    {
        if (!_justMe || Lobby is not { IsHost: true } || e is InputEventJoypadMotion { AxisValue: > -.5f and < .5f } || Time.GetTicksMsec() - _stirred < 3000) return;
        _stirred = Time.GetTicksMsec();
        session.Client.Stir();
    }

    /// <summary>房間設定那張紙；收起來時看得到底下的等待室。</summary>
    private Control _card = null!;
    private YardView _yard = null!;
    /// <summary>在等待室時的上下兩排：房間狀態，和準備、設定、聊天、離開。</summary>
    private Control _bar = null!;
    private Label _yardStatus = null!;
    private Button _yardReady = null!;
    /// <summary>打開後才加進來的視窗，例如選玩法、先練習。</summary>
    private HashSet<Node> _base = [];
    private bool Covered => GetChildren().Any(c => !_base.Contains(c));

    public override void _Ready()
    {
        VBoxContainer box = Ui.Screen(this);
        _card = (Control)box.GetParent().GetParent();
        AddChild(_yard = new YardView(session)
        {
            // 紅毯和按鈕一樣：場地準備中不能準備，1P 的也要記得是自己按的
            CanReady = () => !_ready.Disabled,
            Readied = (who, ready) =>
            {
                if (who == session) (_agreed, _undone, _wanted) = (_agreed && ready, false, (ready, Time.GetTicksMsec()));
                who.Client.SetReady(ready);
            },
        });
        MoveChild(_yard, _card.GetIndex());
        // 滿 8 人、位址又折成兩行時剛好放得下
        box.AddThemeConstantOverride("separation", 8);
        var title = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        title.AddThemeConstantOverride("separation", 0);
        // 設定那一排已經滿了，不是每次都用得到的放在標題旁邊；比標題矮，出現時整頁不會變高
        _rest = Ui.Small("", () => { if (Lobby is { } l) session.Client.Rest(!l.Seats[l.LocalSeat].Rest); });
        // 重新連線會換掉 session.Client，要按下時才拿
        _deal = Ui.Small("重新分隊", () => session.Client.DealSides());
        _redeal = Setting("每局換隊友", s => s with { Redeal = !s.Redeal });
        _mate = Ui.Small("", OpenMate);
        foreach (Button b in (Button[])[_rest, _mate, _deal, _redeal])
        {
            (b.CustomMinimumSize, b.Visible, b.SizeFlagsVertical) = (new(124, 0), false, SizeFlags.ShrinkCenter);
            foreach (string state in (string[])["normal", "hover", "pressed"]) b.AddThemeStyleboxOverride(state, Ui.Skin(state == "normal" ? "quiet" : $"quiet_{state}", 16, 7));
        }
        Button yard = Ui.Small("回等待室", () => ShowCard(false));
        (yard.CustomMinimumSize, yard.SizeFlagsVertical) = (new(124, 0), SizeFlags.ShrinkCenter);
        foreach (string state in (string[])["normal", "hover", "pressed"]) yard.AddThemeStyleboxOverride(state, Ui.Skin(state == "normal" ? "quiet" : $"quiet_{state}", 16, 7));
        // 分隊的兩顆疊成一欄：橫排時分隊房主的標題列會比畫面寬
        _teamTools = new VBoxContainer { SizeFlagsVertical = SizeFlags.ShrinkCenter, Visible = false };
        _teamTools.AddThemeConstantOverride("separation", 2);
        foreach (Button b in (Button[])[_deal, _redeal])
        {
            b.AddThemeFontSizeOverride("font_size", 20);
            foreach (string state in (string[])["normal", "hover", "pressed", "disabled"]) b.AddThemeStyleboxOverride(state, state == "disabled" ? new StyleBoxEmpty() : Ui.Skin(state == "normal" ? "quiet" : $"quiet_{state}", 16, 3));
            _teamTools.AddChild(b);
        }
        HBoxContainer heading = Ui.Row(Ui.Text("大廳", 48, Palette.Cinnabar), yard, _rest, _mate, _teamTools);
        (heading.Alignment, heading.SizeFlagsHorizontal) = (BoxContainer.AlignmentMode.Begin, SizeFlags.Fill);
        heading.AddThemeConstantOverride("separation", 16);
        title.AddChild(heading);
        foreach (Label l in (Label[])[_status = Ui.Text("連線中……", 24, Palette.Ink), _place = Ui.Text("", 24, Palette.InkSoft)]) title.AddChild(l);
        // 設定那一排已經滿了，玩法和系列賽放在標題右邊
        _twist = Setting("玩法", null);
        _twist.Pressed += () =>
        {
            if (Lobby is { } l && !IsInstanceValid(_twistMenu)) AddChild(_twistMenu = new(l.Settings.Twist, twist => { if (Lobby is { } then) Decide(Current(then) with { Twist = twist }, then); }));
        };
        _series = Setting("系列賽", s => s with { Series = RoomSettings.NextSeries(s.Series) });
        var rules = new VBoxContainer { SizeFlagsVertical = SizeFlags.ShrinkBegin };
        // 緊貼著排才和左邊的場地圖差不多高
        rules.AddThemeConstantOverride("separation", 2);
        foreach (Button b in (Button[])[_twist, _series])
        {
            b.CustomMinimumSize = new(232, 0);
            rules.AddChild(b);
        }
        HBoxContainer top = Ui.Row(_thumb, title, rules);
        top.AddThemeConstantOverride("separation", 20);
        box.AddChild(top);
        // 座位直排在職業牌旁邊，滿 8 人也不會把整頁撐高
        var seats = new VBoxContainer { CustomMinimumSize = new(430, 0) };
        seats.AddThemeConstantOverride("separation", 0);
        _seats = [.. Enumerable.Range(0, MatchSim.MaxPlayers).Select(_ => new Seat(name => { session.Client.Evict(name); _ready.GrabFocus(); }) { Visible = false })];
        foreach (Seat seat in _seats) seats.AddChild(seat);
        // 只有自己一個人時，讓人知道這塊空白是等朋友的
        // 連線中還不知道房裡有誰，先不說
        _vacant = Ui.Centered("朋友加入後會出現在這裡", 24, Palette.InkSoft);
        _vacant.Visible = false;
        (_vacant.VerticalAlignment, _vacant.SizeFlagsVertical) = (VerticalAlignment.Center, SizeFlags.ExpandFill);
        seats.AddChild(_vacant);
        _picker = new(settings);
        _picker.Dressed += () => session.Dress(settings);
        _picker.Picked += p => { if (session.Client.State == NetState.Lobby) session.Client.Pick(p); };
        HBoxContainer middle = Ui.Row(_table = Ui.Plate(seats, "inset", 12), _picker);
        middle.AddThemeConstantOverride("separation", 28);
        box.AddChild(middle);
        _map = Setting("場地", null);
        _map.Pressed += OpenArenaPicker;
        _level = Setting("電腦", s =>
        {
            RoomSettings next = s.NextBots();
            // 公開房一定有電腦，跳過「不加入」
            if (!next.Bots && Lobby is { FillLocked: true }) return next.NextBots();
            settings.RoomBots = next.Bots;
            settings.Save();
            return next;
        });
        _length = Setting("時間", s => s with { MatchSeconds = RoomSettings.NextLength(s.MatchSeconds) });
        _fill = Setting("人數", s =>
        {
            // 沒有電腦時有幾人就打幾人，只剩分不分隊可選
            if (!s.Bots) return s with { Teamed = !s.Teamed, FillTo = s.FillTo + s.FillTo % 2 };
            var (players, teamed) = RoomSettings.NextFill(s.FillTo, s.Teamed);
            return s with { FillTo = players, Teamed = teamed };
        });
        _side = Ui.Small("", () => { if (Lobby is { } l) session.Client.PickSide(Teams.Other(l.Seats[l.LocalSeat].Team)); });
        _side.CustomMinimumSize = new(150, 0);
        _side.Visible = false;
        _open = Setting("", s => s with { Open = !s.Open });
        box.AddChild(Ui.Row(_map, _fill, _side, _level, _length, _open));
        // 電腦有好幾個區網位址時這行很長，讓它換行而不是撐寬紙牌
        _tip = Ui.Centered("", 24, Palette.InkSoft);
        (_tip.AutowrapMode, _tip.CustomMinimumSize) = (TextServer.AutowrapMode.WordSmart, new(1000, 0));
        box.AddChild(_tip);
        _ready = Ui.Dress(Ui.Button("準備", () =>
        {
            if (Lobby is not { } l) return;
            bool ready = !l.Seats[l.LocalSeat].Ready;
            (_agreed, _undone, _wanted) = (_agreed && ready, false, (ready, Time.GetTicksMsec()));
            session.Client.SetReady(ready);
        }), Ui.Look.Main);
        _practice = Ui.Button("先練習", () => AddChild(_playing = new(_arena.Map ?? Maps.All[Lobby!.MapIndex], Lobby!.Settings.Twist, settings, News)));
        HBoxContainer actions = Ui.Row(_ready, _practice, Ui.Button(PlayerInput.UsingTouch ? "聊天" : "聊天（Enter）", () => ChatRequested?.Invoke()), Ui.Button("離開", () => LeaveRequested?.Invoke()));
        if (invite != null)
        {
            actions.AddChild(Ui.Button("邀請好友", () => 
            {
                if (Lobby is not { } l) return;
                InvitePanel panel = invite(l.Room);
                panel.Full = () => Lobby is { Seats.Length: >= MatchSim.MaxPlayers };
                AddChild(panel);
            }));
            actions.MoveChild(actions.GetChild(-1), 2);
        }
        box.AddChild(actions);
        AddChild(_bar = YardBar());
        _base = [.. GetChildren()];
        ShowCard(false);
    }

    /// <summary>等待室上下的字與按鈕。按鈕只給滑鼠與觸控按：方向鍵與手把在這裡是走路用的，房間設定用選單鍵打開。</summary>
    private Control YardBar()
    {
        var bar = new Control { MouseFilter = MouseFilterEnum.Ignore };
        bar.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _yardStatus = Ui.Text("", 24, Palette.Paper, Palette.Ink);
        (_yardStatus.HorizontalAlignment, _yardStatus.AutowrapMode) = (HorizontalAlignment.Center, TextServer.AutowrapMode.WordSmart);
        var top = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        top.SetAnchorsAndOffsetsPreset(LayoutPreset.TopWide);
        (top.OffsetLeft, top.OffsetRight, top.OffsetTop) = (24, -24, 14);
        top.AddChild(_yardStatus);
        bar.AddChild(top);
        _yardReady = Ui.Dress(Ui.Button("準備", () => { if (!_ready.Disabled) _ready.EmitSignal(BaseButton.SignalName.Pressed); }), Ui.Look.Main);
        HBoxContainer row = Ui.Row(_yardReady, Ui.Button(PlayerInput.UsingTouch ? "房間設定" : $"房間設定（{(PlayerInput.UsingPad ? "Start" : "Esc")}）", () => ShowCard(true)),
            Ui.Button(PlayerInput.UsingTouch ? "聊天" : "聊天（Enter）", () => ChatRequested?.Invoke()), Ui.Button("離開", () => LeaveRequested?.Invoke()));
        foreach (Button b in row.GetChildren().OfType<Button>()) b.FocusMode = FocusModeEnum.None;
        // 觸控時下面是圓盤與跳，按鈕接在狀態下面，狀態折成兩行也不會疊在一起
        if (_yard.Touch)
        {
            top.AddChild(row);
            return bar;
        }
        row.SetAnchorsAndOffsetsPreset(LayoutPreset.CenterBottom);
        row.GrowHorizontal = GrowDirection.Both;
        row.OffsetTop = row.OffsetBottom = -16;
        row.GrowVertical = GrowDirection.Begin;
        bar.AddChild(row);
        return bar;
    }

    /// <summary>打開或收起房間設定；收起來就回到等待室走動。</summary>
    private void ShowCard(bool show)
    {
        _card.Visible = show;
        _bar.Visible = !show;
        _yard.Modulate = show ? new(.7f, .7f, .7f) : Colors.White;
        FocusBehaviorRecursive = show ? FocusBehaviorRecursiveEnum.Inherited : FocusBehaviorRecursiveEnum.Disabled;
        if (show) _ready.GrabFocus();
        else GetViewport()?.GuiReleaseFocus();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (PlayerInput.Typing || Covered) return;
        if (!_card.Visible && e.IsActionPressed(PlayerInput.Menu)) ShowCard(true);
        else if (_card.Visible && PlayerInput.IsBack(e)) ShowCard(false);
        else return;
        GetViewport().SetInputAsHandled();
    }

    private Button _practice = null!;
    private Practice? _playing;

    /// <summary>練習時看不到大廳，底下那行寫著朋友來了沒。</summary>
    private string News()
    {
        string back = PlayerInput.UsingTouch ? "上方暫停鈕回大廳" : PlayerInput.UsingPad ? "Start 回大廳" : "Esc 回大廳";
        if (Lobby is not { } l) return $"練習中　連線中……　{back}";
        // 先觀戰的人不必等
        int others = l.Seats.Where((s, i) => i != l.LocalSeat && !s.Rest).Count(), ready = l.Seats.Where((s, i) => i != l.LocalSeat && s.Ready).Count();
        string state = l.Seats.Length == 1 ? "還沒有人來" : ready == others ? "大家都準備好了，就等你" : $"大廳有 {l.Seats.Length} 人，{ready} 人準備好了";
        return $"練習中　{state}　{back}";
    }

    /// <summary>伺服器記著我準備好了；以及不是我按的卻被取消，要再按一次。</summary>
    private bool _agreed, _undone;
    /// <summary>自己剛按了準備或取消，伺服器還沒照著改。這段時間看到的舊狀態不算，不然自己取消也會說成有人改了設定。</summary>
    private (bool Ready, ulong At)? _wanted;

    /// <summary>伺服器同一間房兩秒內只收一次自己做的場地，多等一點才不會被忽略。</summary>
    private const double ArenaWait = 2.3;
    /// <summary>自己做的場地裡可以開打的那幾張。</summary>
    private readonly (string Code, ArenaMap Map)[] _own = [.. Enumerable.Range(0, ArenaStore.Slots).Select(ArenaStore.Load).OfType<ArenaDraft>().Where(d => ArenaCheck.Run(d).Count == 0).Select(d => (d.ToCode(), d.Build()))];
    private double _sinceArena = ArenaWait;
    private string _asked = "", _pendingArena = "";
    /// <summary>房裡正在用的自訂場地，代碼變了才重做。</summary>
    private (string Code, ArenaMap? Map) _arena = ("", null);

    /// <summary>今日場地；在背景排，還沒排好時是空的。</summary>
    private (string Code, ArenaMap? Map) _today = ("", null);
    private Task<ArenaDraft>? _todayMade;

    /// <summary>想換成新排的場地，還沒排好。</summary>
    private bool _wantFresh;
    private ArenaPicker? _arenaPicker;
    /// <summary>視窗打開時列了全新與自訂場地。</summary>
    private bool _pickerEvicts;
    private TwistMenu? _twistMenu;

    /// <summary>開起縮圖選場地視窗，一次挑好再送給伺服器，避免中途反覆取消大家的準備。</summary>
    private void OpenArenaPicker()
    {
        if (Lobby is not { IsHost: true, MapLocked: false } l || IsInstanceValid(_arenaPicker)) return;
        bool fresh = l.Arena != "" && l.Arena == session.FreshArena;
        _pickerEvicts = l.CanEvict;
        ArenaPicker.Entry[] entries =
        [
            new("輪替", "?", null, "每局自動輪替場地，結算時可投票選下一張", Palette.Ink,
                l.Arena == "" && l.Settings.MapIndex == null && !_wantFresh && _pendingArena == "", () => ChooseBuiltIn(null)),
            .. l.CanEvict ? (ArenaPicker.Entry[])[
                new("全新", "新", null, "每局現排一張全新的場地，朋友不必先下載", Palette.Ink, fresh && _pendingArena == "" || _wantFresh, ChooseFresh),
                .. _today.Map is { } today ? (ArenaPicker.Entry[])[
                    new("今日場地", "今", today, $"「{today.Name}」，每天一張。{MapCard.Gimmicks(today)}", Palette.Ink, Using(_today.Code), () => ChooseCustom(_today.Code)),
                ] : [],
                .. _own.Select(o => new ArenaPicker.Entry(o.Map.Name, "", o.Map, MapCard.Gimmicks(o.Map), Palette.Jade, Using(o.Code), () => ChooseCustom(o.Code))),
            ] : [],
            .. Enumerable.Range(0, Maps.All.Count).Select(i => new ArenaPicker.Entry(Maps.All[i].Name, "", Maps.All[i], MapCard.Blurb(i), Palette.Ink,
                l.Arena == "" && l.Settings.MapIndex == i && !_wantFresh && _pendingArena == "", () => ChooseBuiltIn(i))),
        ];
        AddChild(_arenaPicker = new(entries));

        bool Using(string code) => _pendingArena == code || (_pendingArena == "" && !_wantFresh && l.Arena == code);
    }

    private void ChooseBuiltIn(int? target)
    {
        if (Lobby is not { IsHost: true, MapLocked: false } l) return;
        bool hadPending = _wantFresh || _pendingArena != "" || (_asked != "" && _sinceArena < ArenaWait);
        (_wantFresh, _pendingArena, _asked) = (false, "", "");
        if (target != l.Settings.MapIndex)
            session.Client.SetRoom(Current(l) with { MapIndex = target });
        // 目標和原本的 MapIndex 相同時，SetRoom 會被伺服器略過；改送空代碼清掉自訂場地
        else if (l.CanEvict && (l.Arena != "" || hadPending))
            session.Client.SetArena("");
    }

    private void ChooseFresh()
    {
        if (Lobby is not { IsHost: true, MapLocked: false, CanEvict: true } l) return;
        // 已經在用全新場地、也沒有別的還沒送出時，再選一次只是保留原本那張，和其他卡片一樣；不然手把開視窗按確認就換掉，大家的準備也被取消
        bool preparing = _pendingArena != "" || (_sinceArena < ArenaWait && _asked != l.Arena);
        if (!preparing && l.Arena != "" && l.Arena == session.FreshArena) return;
        (_wantFresh, _pendingArena) = (true, "");
    }

    private void ChooseCustom(string code)
    {
        if (Lobby is not { IsHost: true, MapLocked: false, CanEvict: true } l) return;
        bool preparing = _wantFresh || _pendingArena != "" || (_sinceArena < ArenaWait && _asked != l.Arena);
        if (!preparing && l.Arena == code) return;
        _wantFresh = false;
        if (_sinceArena >= ArenaWait) { _pendingArena = ""; Ask(code); }
        else _pendingArena = code;
    }

    private void CloseArenaPicker()
    {
        if (IsInstanceValid(_arenaPicker)) _arenaPicker!.Close();
        _arenaPicker = null;
    }

    private MateMenu? _mateMenu;

    /// <summary>用同一台電腦的 2P 也進房；已經在房裡就打開他們那一頁。</summary>
    private void OpenMate()
    {
        if (Lobby == null || IsInstanceValid(_mateMenu)) return;
        if (session.Guests.Count == 0)
        {
            CouchPilot.Seat(2);
            session.Bring(settings.Guests[0]);
        }
        AddChild(_mateMenu = new(session, settings));
    }

    private void CloseTwistMenu()
    {
        if (IsInstanceValid(_twistMenu)) _twistMenu!.Close();
        _twistMenu = null;
    }

    private void Ask(string code)
    {
        (_asked, _sinceArena) = (code, 0);
        session.Client.SetArena(code);
    }

    private LobbyInfo? Lobby => session.Client.State == NetState.Lobby ? session.Client.Lobby : null;

    /// <summary>改這間房的設定；自己開的房記下來，下次開房沿用。</summary>
    private void Decide(RoomSettings wanted, LobbyInfo lobby)
    {
        session.Client.SetRoom(wanted);
        if (lobby.FillLocked || lobby.LengthLocked) return;
        settings.RoomRules = wanted;
        settings.Save();
    }

    /// <summary>剛開好房、還沒有別人時，把上次選的設定套上去，不必每次重選。</summary>
    private void Recall(LobbyInfo lobby)
    {
        if (session.Settled) return;
        session.Settled = true;
        if (session.Inherited is { } old && lobby.IsHost)
        {
            session.Client.SetRoom(old.Settings with { Open = false });
            if (old.Arena != "") session.Client.SetArena(old.Arena);
            return;
        }
        if (settings.RoomRules is not { } r || !lobby.IsHost || lobby.Seats.Length > 1 || lobby.FillLocked || lobby.LengthLocked) return;
        _recalled = (lobby.Settings with { BotLevel = r.BotLevel, MatchSeconds = r.MatchSeconds, FillTo = r.FillTo, Teamed = r.Teamed, Bots = r.Bots, Series = r.Series }, Time.GetTicksMsec());
        session.Client.SetRoom(_recalled.Value.Settings);
    }

    /// <summary>剛套上、伺服器還沒回報的上次設定，和送出的時間。</summary>
    private (RoomSettings Settings, ulong At)? _recalled;
    private const ulong RecallWaitMsec = 3000;

    /// <summary>
    /// 按設定鈕時從哪一組設定改起。剛開房套上上次的設定、伺服器還沒回報前就按，要從套上的那組改，
    /// 不然會從預設值改起，連帶把記著的設定也蓋掉。
    /// </summary>
    private RoomSettings Current(LobbyInfo l)
    {
        if (_recalled is { } r && (l.Settings == r.Settings || Time.GetTicksMsec() - r.At > RecallWaitMsec)) _recalled = null;
        return _recalled?.Settings ?? l.Settings;
    }

    /// <summary>每按一次換下一個值的設定按鈕。顯示的永遠是伺服器回報的設定。</summary>
    private Button Setting(string label, Func<RoomSettings, RoomSettings>? next)
    {
        Button b = Ui.Small(label, () => { if (next != null && Lobby is { } l) Decide(next(Current(l)), l); });
        // 分隊時一排有六個，用預設寬度會超出畫面
        b.CustomMinimumSize = new(150, 0);
        b.Disabled = true;
        // 不能改的人還是要看得清楚這間房怎麼打，所以是一般文字，不是灰掉的按鈕
        b.AddThemeStyleboxOverride("disabled", new StyleBoxEmpty());
        b.AddThemeColorOverride("font_disabled_color", Palette.InkSoft);
        return b;
    }

    public override void _Process(double delta)
    {
        // 外網位址要等路由器回應才知道
        string tally = Lobby switch
        {
            null => "",
            { Settings.Series: 0 } l => Ui.Tally(l.Seats.Select(s => (s.Name, s.Wins))),
            { Series: null or { Rounds: 0 } } l => $"連打 {l.Settings.Series} 局，累計氣運最高的真人是總冠軍{(l.Settings.Teamed ? "；分隊時累計整隊的" : "")}",
            var l => Ui.Standings(l.Series, l.Seats[l.LocalSeat].Name),
        };
        _tip.Text = string.Join("\n", ((string[])[tally, _undone ? "剛才改了設定，請再按一次「準備」" : session.GuestTrouble != "" ? session.GuestTrouble : hint()]).Where(t => t != ""));
        _tip.Visible = _tip.Text != "";
        LobbyInfo? lobby = Lobby;
        int people = lobby?.Seats.Length ?? int.MaxValue;
        if (people > _people && lobby != null)
        {
            SomeoneCame?.Invoke();
            if (IsInstanceValid(_playing)) _playing!.Shout($"{lobby.Seats[^1].Name} 來了");
        }
        // 聽得出有人進來、離開或準備好了，不必一直盯著座位表
        int readied = lobby?.Seats.Where((s, i) => i != lobby.LocalSeat && s.Ready).Count() ?? int.MaxValue;
        if (lobby != null && (people > _people ? Audio.Sound.Natural : people < _people && _people != int.MaxValue ? Audio.Sound.Place : readied > _readied ? Audio.Sound.Ready : (Audio.Sound?)null) is { } news)
            Audio.Instance?.Play(news);
        (_people, _readied) = (people, readied);
        _ready.Disabled = _practice.Disabled = lobby == null;
        _yard.Walking = !_card.Visible && !Covered;
        if (lobby == null)
        {
            CloseArenaPicker();
            CloseTwistMenu();
            if (IsInstanceValid(_mateMenu)) _mateMenu!.Close();
            // 還沒送出的場地留著，重連回來仍是房主就照送；送過的以重連後房間的狀態為準
            _asked = "";
            // 重連回來的位子本來就沒準備，不是誰改了設定
            (_agreed, _undone, _wanted) = (false, false, null);
            _status.Text = session.Reconnecting ? session.RetryingInFull
                : session.Waiting ? "已經進房，大家正在看結算，馬上就能一起玩" : "連線中……";
            _map.Disabled = _fill.Disabled = _level.Disabled = _length.Disabled = _open.Disabled = _twist.Disabled = _series.Disabled = _rest.Disabled = _mate.Disabled = _deal.Disabled = _redeal.Disabled = true;
            Mirror();
            return;
        }
        if (!lobby.IsHost) CloseTwistMenu();
        if (!lobby.IsHost || lobby.MapLocked)
        {
            CloseArenaPicker();
            (_wantFresh, _pendingArena, _asked) = (false, "", "");
        }
        else if (!lobby.CanEvict)
        {
            // 視窗裡的全新與自訂場地這時選了也送不出去，收起來免得按了沒反應
            if (_wantFresh || _pendingArena != "" || IsInstanceValid(_arenaPicker) && _pickerEvicts) CloseArenaPicker();
            (_wantFresh, _pendingArena, _asked) = (false, "", "");
        }
        // 改設定會取消所有人的準備，所以以伺服器的狀態為準
        bool ready = lobby.Seats[lobby.LocalSeat].Ready;
        LobbySeat[] playing = [.. lobby.Seats.Where(s => !s.Rest)];
        bool resting = lobby.Seats[lobby.LocalSeat].Rest;
        _rest.Visible = !lobby.FillLocked;
        _rest.Disabled = _mate.Disabled = _deal.Disabled = false;
        // 手機的螢幕上放不下兩個人的操作鈕
        _mate.Visible = !lobby.FillLocked && !Handheld.Is && (session.Guests.Count > 0 || lobby.Seats.Length < MatchSim.MaxPlayers);
        _mate.Text = session.Guests.Count switch { 0 => "加入 2P", > 1 and var more => $"同機 {more + 1} 人", _ => lobby.Seats[lobby.LocalSeat].Team != Teams.None && lobby.Seats.Length >= Teams.DealFrom ? "2P" : $"2P：{settings.Guests[0].Info().Name}" }; // 分隊的按鈕也出現時放不下職業
        _rest.Text = resting ? "改回下場" : "先觀戰";
        // 送出後一兩秒都沒照改，多半是被擋下了，照伺服器的算
        if (_wanted is { } want && want.Ready != ready && Time.GetTicksMsec() - want.At < 2000) { }
        else
        {
            _wanted = null;
            _undone = !ready && !resting && (_undone || _agreed);
            _agreed = ready;
        }
        Recall(lobby);
        // 剛打完一局練成名家、開局或重連時換了裝扮，伺服器還記著舊的樣子；回到大廳補送一次，下一局大家才看得到
        session.KeepDressed(lobby.Seats[lobby.LocalSeat], settings);
        RoomSettings room = lobby.Settings;
        _sinceArena += delta;
        bool fresh = lobby.Arena != "" && lobby.Arena == session.FreshArena;
        if (_sinceArena >= ArenaWait)
        {
            if (_wantFresh && FreshArena.TryTake() is { } draft)
            {
                _wantFresh = false;
                Ask(session.FreshArena = draft.ToCode());
            }
            else if (_pendingArena != "")
            {
                string next = _pendingArena;
                _pendingArena = "";
                Ask(next);
            }
        }
        if (_arena.Code != lobby.Arena) _arena = (lobby.Arena, ArenaDraft.FromCode(lobby.Arena)?.Build());
        // 過了午夜就換成新的一張，不然還在大廳的人會把昨天的當成今日場地
        if (FreshArena.Today() is { IsCompletedSuccessfully: true, Result: { } daily } made && made != _todayMade) (_today, _todayMade) = ((daily.ToCode(), daily.Build()), made);
        bool today = _today.Map != null && lobby.Arena == _today.Code;
        // 場地送到時會取消所有人的準備，這時按了也是白按
        bool preparing = _wantFresh || _pendingArena != "" || _sinceArena < ArenaWait && _asked != lobby.Arena;
        _ready.Disabled = preparing;
        _ready.Text = preparing ? "場地準備中" : ready ? "取消準備" : "準備";
        _map.Text = preparing ? "場地：準備中"
            : $"場地：{(fresh ? "全新" : today ? "今日場地" : _arena.Map != null ? _arena.Map.Name : room.MapIndex is { } m ? Maps.All[m].Name : "輪替")}";
        _level.Text = room.Bots ? $"電腦：{BotTuning.All[(int)room.BotLevel].Name}" : "電腦：不加入";
        _length.Text = Ui.LengthText(room.MatchSeconds);
        _twist.Text = $"玩法：{Twists.All[(int)room.Twist].Name}";
        _picker.Drawn = room.Twist == Twist.Lots;
        // 配對房的規則是固定的，不必提
        _twist.Visible = _series.Visible = !lobby.FillLocked;
        _twist.Disabled = _series.Disabled = !lobby.IsHost;
        _series.Text = room.Series == 0 ? "系列賽：不開" : $"系列賽：{room.Series} 局";
        _level.Disabled = _open.Disabled = !lobby.IsHost;
        _open.Visible = lobby.CanOpen;
        _open.Text = room.Open ? "路人：可加入" : "路人：不可加入";
        _map.Disabled = !lobby.IsHost || lobby.MapLocked;
        _length.Disabled = !lobby.IsHost || lobby.LengthLocked;
        _fill.Text = room.Bots ? Ui.CountText(room.FillTo, room.Teamed) : room.Teamed ? "模式：分隊" : "模式：個人戰";
        int team = lobby.Seats[lobby.LocalSeat].Team;
        _side.Visible = team != Teams.None;
        if (_side.Visible) _side.Text = $"換到{Teams.Names[Teams.Other(team)]}";
        _deal.Visible = lobby.IsHost && team != Teams.None && playing.Length >= Teams.DealFrom;
        // 不是房主的人只在打開時才需要知道
        _redeal.Visible = !lobby.FillLocked && team != Teams.None && playing.Length >= Teams.DealFrom && (lobby.IsHost || room.Redeal);
        _redeal.Text = room.Redeal ? "每局換隊友：開" : "每局換隊友：關";
        _redeal.Disabled = !lobby.IsHost;
        _teamTools.Visible = _deal.Visible || _redeal.Visible;
        // 開打後的位置：先觀戰的人不下場，排在最後
        int[] lineup = [.. Enumerable.Range(0, lobby.Seats.Length).OrderBy(i => lobby.Seats[i].Rest)];
        // 練習中的顏色由那一局決定
        if (!IsInstanceValid(_playing)) Palette.Assign([.. lineup.Select(i => lobby.Seats[i].Team)], [.. lineup.Select(i => lobby.Seats[i].Dye)], lineup.Select(i => lobby.Seats[i].Suits));
        // 兩隊人數不同時，電腦會補到一樣多
        int total = !room.Bots ? 0 : Math.Max(room.Teamed ? Teams.Total([.. playing.Select(s => s.Team)], room.FillTo) : room.FillTo, playing.Length);
        _fill.Disabled = !lobby.IsHost || lobby.FillLocked;
        bool alone = !room.Bots && (room.Teamed ? playing.Select(s => s.Team).Distinct().Count() : playing.Length) < 2;
        bool justMe = !alone && !ready && !resting && !preparing && readied > 0 && readied == playing.Length - 1 - session.Guests.Count;
        if (justMe && !_justMe) JustMe?.Invoke();
        _justMe = justMe;
        // 緩緩一明一暗，別人在等的時候才看得到
        _time += (float)delta;
        _ready.SelfModulate = Colors.White.Lerp(new(1.35f, 1.35f, 1.35f), justMe ? .5f - .5f * Mathf.Cos(_time * 5) : 0);
        _yardReady.SelfModulate = _ready.SelfModulate;
        string start = justMe ? lobby.SecondsLeft > 0 ? $"就等你按「準備」，否則 {lobby.SecondsLeft} 秒後開局" : "大家都準備好了，就等你按「準備」" : playing.Length == 0 ? "大家都先觀戰，要有人下場才能開始" : alone ? lobby.Seats.Length > 1 && playing.Length < 2 ? "至少要兩個人下場才能開始" : room.Teamed && playing.Length > 1 ? "兩隊都要有人才能開始" : "等朋友加入，至少要兩個人"
            : lobby.SecondsLeft > 0 ? $"全員準備後開始，否則 {lobby.SecondsLeft} 秒後開局"
            : lobby.LengthLocked || lobby.Seats[lobby.HostSeat].Rest ? "有人準備後開始倒數"
            : lobby.IsHost ? "人到齊後按「準備」開始" : playing.Length > 1 && readied + (ready ? 1 : 0) == playing.Length - 1 ? "等房主準備，他太久沒動靜就先開始" : "等房主準備後開始";
        bool uneven = !room.Bots && room.Teamed && !alone && playing.Count(s => s.Team == Teams.Red) * 2 != playing.Length;
        _status.Text = $"房號 {lobby.Room}，{start}{(playing.Length < total ? $"，電腦補 {total - playing.Length} 人" : uneven ? "，兩隊人數不同就比平均氣運" : "，沒有電腦")}";
        ArenaMap map = _arena.Map ?? Maps.All[lobby.MapIndex];
        string misfit = lobby.Settings.MapIndex != null && !lobby.MapLocked ? MapCard.Misfit(map, Math.Max(total, playing.Length), lobby.IsHost ? "輪替" : null) : "";
        _place.Text = $"{(today ? "今日場地" : "場地")}「{map.Name}」：{(today ? $"每天一張，{MapCard.Gimmicks(map)}" : _arena.Map != null ? $"房主準備的，{MapCard.Gimmicks(_arena.Map)}" : misfit != "" ? misfit : MapCard.Blurb(lobby.MapIndex))}";
        _thumb.Show(map);
        // 坐在旁邊的人在他們自己那一頁離開
        string[] beside = [.. session.Guests.Select(g => g.Client.Lobby is { } his ? his.Seats[his.LocalSeat].Name : "")];
        Control? focus = GetViewport().GuiGetFocusOwner();
        // 分隊時同隊的排在一起，紅隊在上；平常照進房順序
        int[] order = [.. Enumerable.Range(0, lobby.Seats.Length).OrderBy(i => lobby.Seats[i].Team)];
        for (int row = 0; row < _seats.Length; row++)
        {
            _seats[row].Visible = row < order.Length;
            if (row < order.Length && order[row] is var i) _seats[row].Show(lobby.Seats[i], Array.IndexOf(lineup, i), i == lobby.HostSeat, i == lobby.LocalSeat, lobby.IsHost && lobby.CanEvict && i != lobby.LocalSeat && !beside.Contains(lobby.Seats[i].Name));
        }
        _vacant.Visible = lobby.Seats.Length == 1;
        _vacant.Text = !lobby.CanOpen ? "朋友加入後會出現在這裡"
            : room.Open ? "線上的人都看得到這間房，\n有人加入會出現在這裡"
            : "朋友加入後會出現在這裡。\n想多找幾個人，把「路人」改成可加入";
        // 不能改的設定只是文字，手把不該停在上面
        foreach (Button b in (Button[])[_map, _fill, _level, _length, _open, _redeal, _twist, _series])
        {
            if (b.Disabled && b.HasFocus()) _ready.GrabFocus();
            b.FocusMode = b.Disabled ? FocusModeEnum.None : FocusModeEnum.All;
        }
        // 焦點所在的請離按鈕跟著座位消失，或選場地視窗自動關閉時，手把不能沒有落點
        if (focus is { } f && IsAncestorOf(f) && !f.IsVisibleInTree()
            || FocusBehaviorRecursive != FocusBehaviorRecursiveEnum.Disabled && GetViewport().GuiGetFocusOwner() == null)
            _ready.GrabFocus();
        Mirror();
    }

    /// <summary>等待室的狀態與準備鈕跟著紙上的走；在等待室裡多一個準備的方法。</summary>
    private void Mirror()
    {
        string status = _status.Text.Replace("按「準備」", "站上紅毯或按「準備」");
        _yardStatus.Text = _undone ? $"{status}\n剛才改了設定，要準備請再站一次紅毯或按「準備」" : status;
        (_yardReady.Text, _yardReady.Disabled) = (_ready.Text, _ready.Disabled);
    }

    /// <summary>座位的一列：頭像、名字、準備狀態，房主另有請離按鈕。</summary>
    private partial class Seat(Action<string> evict) : HBoxContainer
    {
        private readonly AtlasTexture _head = Art.Head(Profession.Commoner);
        private readonly Label _name = Ui.Text("", 24, Palette.Ink), _title = Ui.Text("", 24, Palette.Gold.Darkened(.4f)), _state = Ui.Text("", 24, Palette.Ink);
        private readonly TextureRect _badge = Flourish.Picture("");
        private const int Gap = 6;
        private readonly TextureRect _pal = PalView.Picture(1, 2);
        private Button _evict = null!;
        /// <summary>按過一次，再按才真的請離，免得手滑。</summary>
        private bool _armed;
        private bool _mine;
        private int _team;
        private TextureRect _face = null!;
        public string Who => _name.Text;

        public void Hop() => Ui.Hop(_face);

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
            AddThemeConstantOverride("separation", Gap);
            _title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            _badge.SizeFlagsVertical = _pal.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            _face = Ui.Picture(_head, 2);
            // 頭像放在一個不排版的框裡：整列每一幀都可能重排，直接放在列裡的話，說話時跳起來的位置會馬上被拉回去
            var face = new Control { CustomMinimumSize = _face.GetCombinedMinimumSize(), MouseFilter = MouseFilterEnum.Ignore, SizeFlagsVertical = SizeFlags.ShrinkCenter };
            face.AddChild(_face);
            foreach (Control c in (Control[])[face, _name, _badge, _pal, _title, _state, _evict]) AddChild(c);
        }

        public override void _Draw()
        {
            // 整列鋪上隊伍的淡色，左緣一條深色，兩隊一眼就分開
            if (_team != Teams.None)
            {
                DrawRect(new(-6, 0, Size.X + 12, Size.Y), new Color(Palette.Team(_team), .12f));
                DrawRect(new(-6, 0, 4, Size.Y), Palette.Team(_team));
            }
            if (_mine) DrawRect(new(-6, 0, Size.X + 12, Size.Y), new Color(Palette.Gold, .4f));
        }

        public void Show(LobbySeat s, int index, bool host, bool mine, bool canEvict)
        {
            if (_mine != mine || _team != s.Team) { (_mine, _team) = (mine, s.Team); QueueRedraw(); }
            // 前面有人離開時整列會換成別人，不能沿用剛才的確認
            if (_armed && _name.Text != s.Name) Arm(false);
            _evict.Visible = canEvict;
            _name.LabelSettings.FontColor = s.Team == Teams.None ? Palette.Ink : Palette.Team(s.Team);
            // 開打後的顏色照座位順序
            _head.Atlas = Art.Sheet(s.Profession, index);
            (_name.Text, _state.Text) = (s.Name, (host ? "房主・" : "") + (s.Rest ? "觀戰" : s.Ready ? "已準備" : "等待中"));
            _state.LabelSettings.FontColor = s.Ready ? Palette.Jade : Palette.InkSoft;
            // 名字長、又有「請離」時放不下就不寫，整列不能變寬
            string title = Titles.Worn[s.Title];
            _badge.Visible = Flourish.Of(title) != null;
            if (Flourish.Of(title) is { } frame) ((AtlasTexture)_badge.Texture).Region = Flourish.Region(frame);
            PalView.Swap(_pal, s.Pal);
            _wanted = title;
            Fit();
        }

        /// <summary>想戴的稱號，寬度一變就重量一次。</summary>
        private string _wanted = "";

        /// <summary>剛顯示出來的那一列還沒排版，寬度是 0，排好後要再量，不然稱號要等房間有別的變化才出現。</summary>
        public override void _Notification(int what)
        {
            if (what == (int)NotificationResized) Fit();
        }

        private void Fit()
        {
            if (!IsNodeReady()) return;
            // 稱號先當作沒寫來量。字一改整列就會重排，說話時頭像跳起來的位置會被拉回去，所以沒變就不要重設
            float used = GetChildren().OfType<Control>().Where(c => c.Visible).Sum(c => (c == _title ? 0 : c.GetCombinedMinimumSize().X) + Gap) - Gap;
            string shown = used + _title.GetThemeDefaultFont().GetStringSize(_wanted, fontSize: 24).X <= Size.X ? _wanted : "";
            if (_title.Text != shown) _title.Text = shown;
        }
    }

    /// <summary>大廳看縮圖選場地：滿額 25 張（輪替、全新、六張自訂、十七張內建）四列放得進 720p。</summary>
    public partial class ArenaPicker(ArenaPicker.Entry[] entries) : Panel
    {
        public readonly record struct Entry(string Name, string Mark, ArenaMap? Map, string About, Color Color, bool Active, Action Pick, bool Skipped = false);

        private const int Columns = 7;
        private Action? _close;
        private bool _closed;
        private Label _about = null!;

        public event Action? Closed;

        public ArenaPicker() : this([]) { }

        public override void _Ready()
        {
            ZIndex = 20;
            _close = Ui.Cover(this);
            VBoxContainer box = Ui.Screen(this, .6f);
            box.AddThemeConstantOverride("separation", 8);
            box.AddChild(Ui.Centered("選擇場地", 32, Palette.Cinnabar));

            var grid = new GridContainer { Columns = Columns };
            grid.AddThemeConstantOverride("h_separation", 10);
            grid.AddThemeConstantOverride("v_separation", 6);
            box.AddChild(grid);

            _about = Ui.Text("", 24, Palette.InkSoft);
            (_about.SizeFlagsHorizontal, _about.TextOverrunBehavior) = (SizeFlags.ExpandFill, TextServer.OverrunBehavior.TrimEllipsis);
            Button back = Ui.Small("返回", Close);
            back.CustomMinimumSize = new(132, 0);
            HBoxContainer foot = Ui.Row(back, _about);
            (foot.Alignment, foot.SizeFlagsHorizontal) = (BoxContainer.AlignmentMode.Begin, SizeFlags.ExpandFill);
            box.AddChild(foot);

            Button[] buttons = new Button[entries.Length];
            for (int i = 0; i < entries.Length; i++)
            {
                Entry entry = entries[i];
                var card = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
                card.AddThemeConstantOverride("separation", 4);
                var thumb = new MapCard.Thumb(2, 26) { Mark = entry.Mark, Skipped = entry.Skipped };
                thumb.Show(entry.Map);
                card.AddChild(thumb);
                Label label = Ui.Centered(entry.Name, 24, entry.Active ? Palette.Cinnabar : entry.Color);
                (label.CustomMinimumSize, label.TextOverrunBehavior) = (new(124, 0), TextServer.OverrunBehavior.TrimEllipsis);
                card.AddChild(label);
                PanelContainer plate = Ui.Plate(card, "inset", 8);
                if (entry.Active) plate.SelfModulate = new(1.04f, 1.0f, .86f);
                Button cover = Ui.Cover(plate, () => { Close(); entry.Pick(); });
                void Describe() => _about.Text = $"{entry.Name}：{entry.About}";
                cover.FocusEntered += Describe;
                cover.MouseEntered += () => { if (!PlayerInput.UsingTouch) Describe(); };
                grid.AddChild(plate);
                buttons[i] = cover;
            }

            if (buttons.Length == 0) { back.GrabFocus(); return; }
            for (int i = 0; i < buttons.Length; i++)
            {
                Button b = buttons[i];
                b.FocusNeighborLeft = b.GetPathTo(buttons[(i - 1 + buttons.Length) % buttons.Length]);
                b.FocusNeighborRight = b.GetPathTo(buttons[(i + 1) % buttons.Length]);
                b.FocusNeighborTop = b.GetPathTo(i >= Columns ? buttons[i - Columns] : back);
                b.FocusNeighborBottom = b.GetPathTo(i + Columns < buttons.Length ? buttons[i + Columns] : back);
            }
            back.FocusNeighborTop = back.GetPathTo(buttons[(buttons.Length - 1) / Columns * Columns]);
            back.FocusNeighborBottom = back.GetPathTo(buttons[0]);
            int initial = Array.FindIndex(entries, e => e.Active);
            if (initial < 0) initial = 0;
            _about.Text = $"{entries[initial].Name}：{entries[initial].About}";
            buttons[initial].GrabFocus();
        }

        public void Close()
        {
            if (_closed) return;
            _closed = true;
            _close?.Invoke();
            Closed?.Invoke();
        }

        public override void _UnhandledInput(InputEvent e)
        {
            if (!PlayerInput.IsBack(e)) return;
            GetViewport().SetInputAsHandled();
            Close();
        }
    }
}
