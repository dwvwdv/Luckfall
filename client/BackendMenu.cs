using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>線上配對：登入後端、改名、找對手、好友與同房，以及戰績、排行榜與信箱帳號。</summary>
public partial class BackendMenu(Settings settings, AccountFile account, string? notice, bool autoStart = false, string? rejoin = null, (string Room, string Url)? invite = null, (string Code, string Url)? friend = null) : Panel
{
    /// <summary>等這麼久還沒湊到人，就進公開房由電腦補位。</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);
    /// <summary>好友名單一列的高度，含列距。</summary>
    public const int FriendRow = 62;
    private readonly CancellationTokenSource _closed = new();
    private BackendClient? _backend;
    private CancellationTokenSource? _search;
    private double _searchTime;
    private bool _busy;
    private VBoxContainer _box = null!;
    private Label _status = null!;
    /// <summary>目前頁面要的好友名單更新；換頁就清掉。</summary>
    private Action<FriendList>? _watch;
    /// <summary>已經從剪貼簿填過一次的好友代碼，或自己剛複製的。</summary>
    private static string _seenCode = "";
    /// <summary>這一頁怎麼處理剪貼簿裡的邀請；換頁就清掉。</summary>
    private Action? _paste;
    /// <summary>選單鍵要去的地方：上一頁，沒有上一頁就離開。</summary>
    private Action _up = () => { };
    private const string LostText = "和伺服器斷線了，正在重試……";
    private int _misses;
    private (Label Line, string Text, Color Color)? _beforeLost;
    private double _untilPoll;
    /// <summary>除了自己以外還有幾人在線上；還不知道時為 null。</summary>
    private int? _others;
    private int _searching;
    private string _rooms = "";
    /// <summary>連不上現在這台的原因；連上時是 null。</summary>
    private string? _offline;
    /// <summary>還沒看過的伺服器公告。</summary>
    private string? _news;
    private bool _polling;
    /// <summary>還沒連上任何一台時，剪貼簿裡的邀請要去哪裡。</summary>
    private (string Room, string Url)? _invited;
    /// <summary>從主頁按了「加好友」，還沒到好友頁填好；連不上時留著，可以再按一次。</summary>
    private (string Code, string Url)? _befriend;

    public event Action<BackendClient, Handoff>? Matched;
    public event Action<BackendClient, ResumeFile>? ResumeRequested;
    public event Action? BackRequested, DirectRequested;
    /// <summary>收到新的邀請。</summary>
    public event Action? Called;
    /// <summary>要重看某一場，附上那一場的編號，看完回到同一頁。</summary>
    /// <summary>要重看某一場；最後一項是從哪位好友的頁面點進來的，看完要回到那裡。</summary>
    public event Action<MatchTape, string, string?>? RewatchRequested;
    /// <summary>連上後直接打開這一場的結果。</summary>
    public string? Reopen { private get; init; }
    /// <summary>那一場是從這位好友的頁面打開的，回到他的頁面。</summary>
    public string? ReopenFriend { private get; init; }

    public BackendMenu() : this(new(), new(), null) { }

    public override void _Ready()
    {
        _box = Ui.Screen(this);
        _box.AddThemeConstantOverride("separation", 12);
        // 連不上時留著，可以再按一次
        _invited = invite;
        if (friend is { } f)
        {
            _befriend = f;
            account.MoveTo(f.Url);
            Connect(ShowFriends);
            return;
        }
        if (Reopen is { } id && ReopenFriend is { } fid)
        {
            Connect(() => Run("讀取中……", async () =>
            {
                Friend[] friends = (await _backend!.Friends(cancel: _closed.Token)).Friends;
                FriendRecord[] records = [];
                try { records = await _backend.FriendRecords(_closed.Token); }
                catch (BackendException) { }
                // 看完錄影時已經不是好友了，就回到名單
                if (friends.FirstOrDefault(f => f.Id == fid && f.State == "friend") is { } f) await FriendPage(f, records.FirstOrDefault(r => r.Id == fid), id);
                else await LoadFriends();
            }));
            return;
        }
        if (Reopen is { } match)
        {
            Connect(() => { if (_backend!.Profile!.History.FirstOrDefault(m => m.MatchId == match) is { } m) ShowMatch(m); else ShowHistory(); });
            return;
        }
        if (invite is not { } i) { Connect(); return; }
        settings.Room = i.Room;
        JoinAt(i.Url);
    }

    public override void _ExitTree()
    {
        _closed.Cancel();
        _search?.Cancel();
    }

    // ---- 頁面 ----

    /// <summary>清空頁面並放上標題與狀態列。</summary>
    private void Page(string title, string status = "", bool warn = false)
    {
        // 等回覆時玩家可能已經離開；由 Run 接住，不再動已經拿掉的畫面
        _closed.Token.ThrowIfCancellationRequested();
        (_watch, _up, _paste) = (null, Back, null);
        foreach (Node child in _box.GetChildren()) { _box.RemoveChild(child); child.QueueFree(); }
        _box.AddChild(Ui.Centered(title, 48, Palette.Cinnabar));
        _box.AddChild(_status = Ui.Centered("", 24, Palette.InkSoft));
        Say(status, warn);
    }

    /// <summary>剪貼簿裡有沒有還沒提過的邀請。</summary>
    private static string? NewClip()
    {
        string? text = InviteClip.Look(old: true);
        if (text != null) InviteClip.See(text);
        return text;
    }

    public override void _Notification(int what)
    {
        // 切出去複製了邀請再切回來
        if (what != NotificationWMWindowFocusIn) return;
        LookAtClip();
        // 安卓只讓正在前面的程式讀剪貼簿，剛切回來的瞬間可能還讀不到，稍後再看一次；看過的不會重複提
        if (Handheld.Is) GetTree().CreateTimer(.6).Timeout += LookAtClip;
    }

    private void LookAtClip()
    {
        // 玩家已經點進欄位在打字：這時貼上會蓋掉打的字，搶走焦點還會把鍵盤收掉
        if (GodotObject.IsInstanceValid(this) && IsInsideTree() && GetViewport().GuiGetFocusOwner() is LineEdit { } typing && typing.IsEditing()) return;
        if (!_busy && !_closed.IsCancellationRequested) _paste?.Invoke();
    }

    /// <summary>進房。等回覆時已經離開這一頁的話就算了，不把人拉回去。</summary>
    private void Enter(BackendClient backend, Handoff found)
    {
        if (!_closed.IsCancellationRequested) Matched?.Invoke(backend, found);
    }

    /// <summary>「返回」按鈕；選單鍵也會回到同一頁，而不是整個離開線上配對。</summary>
    private Button Return(Action to, Func<string, Action, Button>? make = null)
    {
        _up = to;
        return (make ?? Small)("返回", to);
    }

    private void Say(string text, bool warn = false)
    {
        if (_closed.IsCancellationRequested) return;
        _status.Text = text;
        _status.LabelSettings.FontColor = warn ? Palette.Cinnabar : Palette.InkSoft;
    }

    private void Add(params Control[] row) => _box.AddChild(Ui.Row(row));

    private void ShowOffline(string reason)
    {
        _offline = reason;
        bool none = account.Unconfigured;
        Page(none ? "線上配對目前沒有開放" : "線上配對", none ? "想和朋友一起玩，可以在「連線對戰」開房間，或加入朋友的房間" : $"{Short(account.Url)}：{reason}", !none);
        Button direct = Ui.Button("連線對戰", () => DirectRequested?.Invoke());
        // 沒放上去的按鈕不會跟著頁面清掉，用得到才做
        // 從主頁按了加好友卻連不上的，重試連上後也直接到好友頁
        Button? retry = none ? null : Ui.Button("重試", () => { if (_befriend is { } b) { friend = b; Connect(ShowFriends); } else Connect(); });
        Button servers = Ui.Button(none ? "填伺服器網址" : "換伺服器", ShowServers);
        Button main = Ui.Dress(retry ?? direct, Ui.Look.Main);
        Add(retry == null ? [direct, servers, Ui.Button("返回", Back)] : [retry, servers, direct, Ui.Button("返回", Back)]);
        // 剛裝好遊戲的人拿著邀請進來，按一下就到朋友的房間
        Button come = Ui.Dress(Ui.Button("", () =>
        {
            if (_invited is { } i) { settings.Room = i.Room; JoinAt(i.Url); }
            else if (_befriend is { } b && !_busy) { friend = b; account.MoveTo(b.Url); Connect(ShowFriends); }
        }), Ui.Look.Main);
        come.Visible = false;
        Add(come);
        _paste = () =>
        {
            // 切回遊戲時會再看一次；沒有新的邀請就別把焦點從玩家正在按的鈕上搶走
            bool focus = !come.Visible;
            if (NewClip() is { } clip && RoomInvite.Parse(clip) is { } i && AccountFile.Clean(i.Server) is { } url)
            {
                (_invited, focus) = ((i.Room, url), true);
                Say($"剪貼簿裡有朋友的邀請，在 {Short(url)}");
            }
            // 去過了但連不上的邀請只留按鈕，上面那行要說為什麼連不上
            if (_invited is { } invited) (come.Text, come.Visible) = ($"加入房號 {invited.Room}", true);
            else if (_befriend is { } b) (come.Text, come.Visible) = ($"加好友 {b.Code}", true);
            else return;
            if (focus) come.GrabFocus();
        };
        main.GrabFocus();
        _paste();
    }

    /// <summary>選一台用過的，或填網址連到新的。</summary>
    private void ShowServers()
    {
        string[] servers = [.. account.Servers];
        Page("選擇伺服器", _offline == null && _backend!.Server.Notice is { Length: > 0 } notice ? $"公告：{notice}" : "每台伺服器的帳號、好友與戰績分開，換回來時原本的帳號還在");
        Button back = Return(() => { if (_offline is { } reason) ShowOffline(reason); else ShowHome(); }, Ui.Button);
        Control first = back;
        if (servers.Length > 0)
        {
            var rows = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            rows.AddThemeConstantOverride("separation", 2);
            var scroll = new ScrollContainer { CustomMinimumSize = new(1000, FriendRow * Math.Min(servers.Length, 5) - 2), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
            scroll.AddChild(rows);
            foreach (string url in servers) rows.AddChild(Row(url));
            _box.AddChild(Ui.Row(Ui.Plate(scroll, "inset", 8)));
        }

        string typed = "";
        LineEdit field = Ui.Field("", RoomInvite.MaxLength, t => typed = t);
        field.VirtualKeyboardType = LineEdit.VirtualKeyboardTypeEnum.Url;
        field.PlaceholderText = "play.example.com";
        field.CustomMinimumSize = new(420, 0);
        field.TextSubmitted += _ => GoTyped();
        Add(Ui.Text("新的伺服器", 24, Palette.Ink), field, Small("連線", GoTyped));
        Add(back);
        (servers.Length > 0 ? first : TypeFirst(field, back)).GrabFocus();

        void GoTyped()
        {
            if (RoomInvite.Parse(typed) is { } invite && AccountFile.Clean(invite.Server) is { } theirs)
            {
                settings.Room = invite.Room;
                JoinAt(theirs);
            }
            else if (AccountFile.Clean(typed) is { } url) Go(url);
            else Say("看不懂，填網域就可以，例如 play.example.com，或貼上朋友的邀請", true);
        }

        void Go(string url)
        {
            if (_busy) return;
            account.MoveTo(url);
            Connect();
        }

        PanelContainer Row(string url)
        {
            bool now = url == account.Url;
            string note = now ? _offline == null ? "使用中" : "連不上" : AccountFile.IsExposed(url) ? "沒有加密" : "";
            Label state = Cell(note, 236, now && _offline == null ? Palette.Jade : Palette.Cinnabar);
            if (!now) Probe(url, state); else if (_offline == null) Time(_backend!, state);
            List<Control> cells = [Cell(account.NameOf(url) is { Length: > 0 } name ? name : "還沒取名字", 230, account.NameOf(url) == "" ? Palette.InkSoft : null), Cell(AccountFile.Show(url), 290, Palette.InkSoft), state, new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill }];
            if (account.CanForget(url))
            {
                bool sure = false;
                cells.Add(Small("移除", () =>
                {
                    if (!sure) { sure = true; Say("那台的帳號沒綁信箱的話，移除後就登不回去。確定的話再按一次", true); return; }
                    account.Forget(url);
                    ShowServers();
                }));
            }
            if (now && _offline == null) cells.Add(Small(Handheld.GiveLabel("複製網址"), () => { Handheld.Give(AccountFile.Show(url)); Say("網址已複製，朋友貼到「新的伺服器」就能連過來"); }));
            // 正在用的那台不必再選；連不上時可以再試
            if (!now || _offline != null)
            {
                Button use = Ui.Dress(Small(now ? "重試" : "使用", () => Go(url)), Ui.Look.Dark);
                cells.Add(use);
                if (now) first = use;
            }
            return Line(now, [.. cells]);
        }
    }

    /// <summary>在後面補上來回要多久，選伺服器時才比得出哪台順；量不到就不寫。</summary>
    private async void Time(BackendClient server, Label state)
    {
        try
        {
            int ms = await server.Ping(_closed.Token);
            if (IsInstanceValid(state)) state.Text += $"　{ms} ms";
        }
        catch (Exception e) when (e is BackendException or OperationCanceledException) { }
    }

    /// <summary>先看別台現在能不能玩，不必換過去才知道。各自用那台自己的帳號問，沒有帳號的不會因此建立。</summary>
    private async void Probe(string url, Label state)
    {
        string text;
        int others = 0;
        BackendClient? other = null;
        try
        {
            if (account.DeviceAt(url) is not { } device) return;
            other = new(url);
            if (!await other.Resume(device, _closed.Token)) return;
            text = !other.Profile!.Outdated ? "" : other.Profile.ServerVersion > Wire.Version ? "遊戲要更新" : "伺服器是舊版";
            others = other.Profile.Others;
        }
        catch (BackendException) { text = "連不上"; }
        catch (OperationCanceledException) { return; }
        if (!IsInstanceValid(state)) return;
        if (text != "") { (state.Text, state.LabelSettings.FontColor) = (text, Palette.Cinnabar); return; }
        if (state.Text == "") (state.Text, state.LabelSettings.FontColor) = others > 0 ? ($"{others} 人在線", Palette.Jade) : ("可以連線", Palette.InkSoft);
        Time(other!, state);
    }

    /// <summary>放得進按鈕與一行訊息的伺服器名稱。</summary>
    private string Short(string url) => account.NameOf(url) is { Length: > 0 } given ? given : AccountFile.Show(url) is { Length: > 24 } name ? name[..23] + "…" : AccountFile.Show(url);

    private void ShowHome(string? message = null)
    {
        Profile me = _backend!.Profile!;
        Elsewhere.Sync(_backend, _closed.Token);
        PlayerStats s = me.Stats;
        // 座位屬於當時那台伺服器，換到別台就先不提
        ResumeFile? unfinished = ResumeFile.Load() is { Direct: false } seat && (seat.Home == "" || seat.Home == account.Url) ? seat : null;
        if (unfinished != null) message ??= "剛才的對局可能還沒打完，現在由電腦代打";
        if (me.Outdated) message ??= me.Mismatch;
        if (message == null && me.Email == "" && account.ShouldRemind(s.Matches)) message = $"已經打了 {s.Matches} 場，帳號還只存在這台裝置。到「帳號」綁定信箱，換裝置才找得回來";
        string Summary() => _rooms == "none" ? "這台伺服器的遊戲主機沒有在線上，可能正在更新，恢復前進不了房" : _rooms == "full" ? "房間都開滿了，現在只能加入別人的房間" : _searching > 0 ? $"有 {_searching} 人正在找對手，按「開始配對」就能一起打" : Crowd() + (s.Matches == 0 ? "還沒有真人對局的戰績" : $"真人對局 {s.Matches} 場　奪運 {s.Wins} 次　最高氣運 {s.BestLuck}");
        string summary = Summary();
        // 只說一次，之後在「選擇伺服器」看得到
        string? news = message == null ? _news : null;
        if (news != null) _news = null;
        Page("線上配對", message ?? (news == null ? summary : $"公告：{news}"), message != null);

        string typed = me.Name;
        LineEdit name = Ui.Field(me.Name, Wire.MaxNameLength, t => typed = t);
        Add(Ui.Text("名字", 24, Palette.Ink), name, Small("改名", () => Run("改名中……", async () =>
        {
            await _backend.Rename(typed, _closed.Token);
            settings.PlayerName = _backend.Profile!.Name;
            settings.Save();
            ShowHome();
        })), Small($"伺服器：{Short(account.Url)}", ShowServers));

        _box.AddChild(new ProfessionPicker(settings));
        Button start = Ui.Dress(Ui.Button("開始配對", StartSearch), Ui.Look.Main);

        var (room, enter) = RoomEntry();
        // 有人開放路人加入時才出現
        Button open = Ui.Dress(Small("", ShowOpen), Ui.Look.Dark);
        open.Visible = false;
        Add(start, Ui.Text("房號", 24, Palette.Ink), room, enter, open);
        Button friends = Small("好友", ShowFriends);
        List<Control> more = [Small("排行榜", () => ShowBoard("week_wins")), Small("戰績", () => ShowHistory()), friends, Small("帳號", () => ShowAccount()), Small("返回", Back)];
        Button? resume = unfinished == null ? null : Small("回到對局", () => ResumeRequested?.Invoke(_backend, unfinished));
        if (resume != null) more.Insert(0, resume);
        // 朋友邀請或在大廳等人時才出現，不必先進「好友」頁
        Friend? caller = null;
        Button come = Ui.Dress(Small("", () =>
        {
            if (caller is not { } f) return;
            Run("進房中……", async () => Enter(_backend, f.Room != "" ? await _backend.AcceptInvite(f.Id, _closed.Token) : await _backend.JoinFriend(f.Id, _closed.Token)));
        }), Ui.Look.Dark);
        come.Visible = false;
        more.Insert(0, come);
        Add([.. more]);
        (resume ?? start).GrabFocus();
        string pasted = "";
        _paste = () =>
        {
            // 切回遊戲時也會跑：上面有要緊的訊息（對局沒打完、版本不合）或自己打了房號時不蓋掉
            if (message != null || room.Text != "" && room.Text != pasted || NewClip() is not { } clip) return;
            room.Text = pasted = clip;
            room.EmitSignal(LineEdit.SignalName.TextChanged, clip);
            pasted = room.Text;
            Say("剪貼簿裡有朋友的邀請，" + _status.Text);
            enter.GrabFocus();
        };
        _paste();
        string told = "";
        HashSet<string> lonely = [];
        bool first = true;
        Watch(list =>
        {
            // 只在還顯示戰績時更新人數，不蓋掉別的訊息
            if (_status.Text == summary && !_busy) Say(summary = Summary());
            int news = list.Friends.Count(f => f.Room != "" || f.State == "asking");
            friends.Text = news == 0 ? "好友" : $"好友（{news}）";
            int rooms = list.Open?.Length ?? 0;
            open.Text = $"開放的房間（{rooms}）";
            if (rooms == 0 && open.HasFocus()) start.GrabFocus();
            open.Visible = rooms > 0;
            caller = list.Friends.FirstOrDefault(f => f.Room != "") ?? list.Friends.FirstOrDefault(f => f.Waiting && f.Open);
            come.Text = $"加入 {caller?.Name}";
            if (caller == null && come.HasFocus()) start.GrabFocus();
            come.Visible = caller != null;
            bool waiting = first;
            first = false;
            if (_status.Text == summary && !_busy && !list.Friends.Any(f => f.Room != "") && list.Friends.FirstOrDefault(f => f.Waiting && f.Open && !lonely.Contains(f.Id)) is { } waiter)
            {
                lonely.Add(waiter.Id);
                Say($"{waiter.Name} 在大廳等人，按「加入」就能進房");
            }
            // 同一個邀請只說一次，免得一直蓋掉其他訊息
            if (list.Friends.FirstOrDefault(f => f.Room != "") is not { } host || told == host.Id + host.Room || _busy) return;
            told = host.Id + host.Room;
            // 進不了房間之類的訊息要讓人看得到；早就在等的邀請，好友按鈕上的數字會說
            if (waiting && message != null) return;
            Called?.Invoke();
            Say($"{host.Name} 邀請你到房號 {host.Room}，按「加入」就能進房");
        });
    }

    /// <summary>房號欄與按鈕。留空就替玩家取一個房號開房，不必先想好。</summary>
    private (LineEdit Room, Button Enter) RoomEntry()
    {
        LineEdit room = null!;
        Button enter = null!;
        // 貼上的邀請在別台伺服器時，按「進房」才換過去
        string? elsewhere = null;
        enter = Small("", () =>
        {
            if (elsewhere != null) { JoinAt(elsewhere); return; }
            if (settings.Room == "") room.Text = settings.Room = NewRoom();
            Label();
            EnterRoom();
        });
        void Label() => enter.Text = settings.Room == "" ? "開新房" : "進房";
        room = Ui.Field(settings.Room, RoomInvite.MaxLength, t =>
        {
            elsewhere = null;
            if (RoomInvite.Parse(t) is { } invite)
            {
                t = invite.Room;
                if (AccountFile.Clean(invite.Server) is { } url && url != account.Url) elsewhere = url;
                Say(elsewhere == null ? $"按「進房」就到房號 {t}" : $"朋友在另一台伺服器 {Short(elsewhere)}，按「進房」就會換過去");
            }
            settings.Room = Wire.CleanRoom(t);
            // 欄位要貼得下整行邀請，平常打字仍只收房號的長度
            if (room.Text.Length > Wire.MaxRoomLength) { room.Text = settings.Room; room.CaretColumn = room.Text.Length; }
            Label();
        });
        room.PlaceholderText = "朋友的房號";
        room.CustomMinimumSize = new(170, 0);
        room.TextSubmitted += _ => enter.EmitSignal(BaseButton.SignalName.Pressed);
        Label();
        return (room, enter);
    }

    private void EnterRoom() => EnterRoom(settings.Room);

    private void EnterRoom(string room)
    {
        settings.Save();
        Run("進房中……", async () => Enter(_backend!, await _backend!.Play(room, _closed.Token)));
    }

    /// <summary>換到朋友的伺服器，登入後直接進 settings.Room。</summary>
    private void JoinAt(string url)
    {
        if (_busy) return;
        account.MoveTo(url);
        Connect(EnterRoom);
    }

    /// <summary>四個字的房號，不用容易唸錯的 0、1、I、O。</summary>
    private static string NewRoom() => new(Random.Shared.GetItems("23456789ABCDEFGHJKLMNPQRSTUVWXYZ".AsSpan(), 4));

    /// <summary>房主設成「路人：可加入」的房間，挑一間進去。</summary>
    private void ShowOpen() => Run("讀取中……", async () =>
    {
        OpenRoom[] shown = Read(await _backend!.Friends(cancel: _closed.Token));
        Page("開放的房間");
        // 名單變多變少時，底下的按鈕不要跟著動
        var frame = new Control { CustomMinimumSize = new(900, FriendRow * 5 + 20) };
        _box.AddChild(frame);
        Button back = Return(() => ShowHome());
        Add(back);
        Fill();
        ((frame.FindChild("join0", true, false) as Control) ?? back).GrabFocus();
        Watch(list =>
        {
            if (Read(list) is var now && now.SequenceEqual(shown)) return;
            string? focused = GetViewport().GuiGetFocusOwner() is { } f && frame.IsAncestorOf(f) ? f.Name : null;
            shown = now;
            Fill();
            if (focused != null) ((frame.FindChild(focused, true, false) as Control) ?? back).GrabFocus();
        });

        // 換成分鐘，才不會每次更新都重畫，打斷正在按的人
        static OpenRoom[] Read(FriendList list) => [.. (list.Open ?? []).Select(r => r with { Left = (r.Left + 59) / 60 })];

        void Fill()
        {
            foreach (Node child in frame.GetChildren()) { frame.RemoveChild(child); child.QueueFree(); }
            Say(shown.Length == 0 ? "現在沒有開放的房間" : "房主歡迎大家加入，挑一間進去");
            if (shown.Length == 0) return;
            Control list = List(shown.Select((r, i) =>
            {
                Button join = Ui.Dress(Small("加入", () => Run("進房中……", async () => Enter(_backend, await _backend.Join(r, _closed.Token)))), Ui.Look.Dark);
                join.Name = $"join{i}";
                string state = r.Waiting ? "在大廳等人" : r.Left > 0 ? $"對局中，剩 {r.Left} 分鐘" : "對局中";
                return Line(false, Cell($"{r.Name} 的房間", 330), Cell($"{r.Players} 人", 76, null, true), Cell(state, 260, r.Waiting ? Palette.Jade : Palette.InkSoft), join);
            }));
            frame.AddChild(list);
            list.SetAnchorsAndOffsetsPreset(LayoutPreset.CenterTop, LayoutPresetMode.Minsize);
        }
    });

    private void ShowFriends() => Run("讀取中……", LoadFriends);

    /// <summary>上次重畫好友名單的時間，用來看朋友約的時間是不是在這之後過了。</summary>
    private long _planChecked;

    private static string PlanLabel(long mine) => mine > 0 ? $"你 {PlanText(mine)} 會來" : "約時間";

    private async Task LoadFriends()
    {
        FriendList now = await _backend!.Friends(cancel: _closed.Token);
        Acquaintance[] met = [];
        // 只是方便加好友，讀不到也不影響名單
        try { met = await _backend.RecentPlayers(cancel: _closed.Token); }
        catch (BackendException) { }
        FriendRecord[] records = [];
        try { records = await _backend.FriendRecords(_closed.Token); }
        catch (BackendException) { }
        Page("好友");
        var rows = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        rows.AddThemeConstantOverride("separation", 2);
        var scroll = new ScrollContainer { CustomMinimumSize = new(960, FriendRow * 5 - 2), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
        scroll.AddChild(rows);
        var (room, enter) = RoomEntry();
        Button back = Return(() => ShowHome());
        Friend[] shown = [];
        // 自己約的時間也會在別台裝置改掉或過期，跟著名單更新
        long mine = now.Plan;
        Button plan = Small(PlanLabel(mine), () => ShowPlan(mine, shown));

        string code = "";
        LineEdit add = null!;
        add = Ui.Field("", RoomInvite.MaxLength, t =>
        {
            if (FriendCode.Parse(t) is { } line) { Take(line); return; }
            code = t.Trim().ToUpperInvariant();
            // 欄位要貼得下整行，平常打字仍只收代碼的長度
            if (code.Length <= FriendCode.Length) return;
            add.Text = code = code[..FriendCode.Length];
            add.CaretColumn = code.Length;
        });
        // 別台伺服器的代碼在這裡是別人，不填進去，免得一按就送給陌生人
        bool Take((string Code, string Server) line)
        {
            bool here = AccountFile.Clean(line.Server) == account.Url;
            add.Text = code = here ? line.Code : "";
            add.CaretColumn = code.Length;
            Say(here ? "已填好朋友的代碼，按「加好友」就送出" : $"朋友在另一台伺服器 {Short(AccountFile.Clean(line.Server) ?? line.Server)}，要先換過去才加得到", !here);
            return here;
        }
        add.PlaceholderText = "朋友的代碼";
        add.CustomMinimumSize = new(190, 0);
        Add(Ui.Text("你的代碼", 24, Palette.InkSoft), Ui.Text(now.Code, 32, Palette.Cinnabar),
            Small(Handheld.GiveLabel("複製"), () =>
            {
                string text = FriendCode.Text(_seenCode = now.Code, AccountFile.Show(account.Url), _backend.PageUrl);
                InviteClip.Finish(text);
                Handheld.Give(text);
                Say("代碼已複製，傳給朋友就能加你");
            }),
            add, Small("加好友", () =>
            {
                if (code == "") { Say("先填朋友的代碼", true); return; }
                if (code == now.Code) { Say("這是你自己的代碼，要填朋友的", true); return; }
                Do("送出中……", async () =>
                {
                    Asked asked = await _backend.AddFriend(code, _closed.Token);
                    // 剪貼簿裡就是這個代碼的話，送出了就不必在主頁再問
                    if (DisplayServer.HasFeature(DisplayServer.Feature.Clipboard) && DisplayServer.ClipboardGet() is var clip && FriendCode.Parse(clip) is { } copied && copied.Code == code) InviteClip.Finish(clip);
                    add.Clear();
                    code = "";
                    return asked.Text;
                });
            }));
        _box.AddChild(Ui.Row(Ui.Plate(scroll, "inset", 8)));
        Add(Ui.Text("房號", 24, Palette.Ink), room, enter, plan, back);
        Fill(now);
        Control? invited = now.Friends.FirstOrDefault(f => f.Room != "") is { } inviter ? rows.FindChild("yes" + inviter.Id, true, false) as Control : null;
        (invited ?? (now.Friends.Length == 0 ? TypeFirst(add, back) : back)).GrabFocus();
        Watch(Fill);
        // 在主頁按了「加好友」進來的
        if (friend is { } wanted)
        {
            (friend, _befriend) = (null, null);
            _seenCode = wanted.Code;
            if (wanted.Code == now.Code) { Say("這是你自己的代碼，要填朋友的", true); return; }
            if (Take(wanted)) add.GetParent().GetChild<Button>(-1).GrabFocus();
        }
        // 複製了朋友傳來的代碼再打開這一頁，就先填好；同一個只填一次。有人邀請進房時，游標與說明留給邀請
        else if (invited == null && DisplayServer.HasFeature(DisplayServer.Feature.Clipboard) && FriendCode.Parse(DisplayServer.ClipboardGet()) is { } copied && copied.Code != _seenCode && copied.Code != now.Code)
        {
            _seenCode = copied.Code;
            InviteClip.See(DisplayServer.ClipboardGet());
            if (Take(copied)) add.GetParent().GetChild<Button>(-1).GrabFocus();
        }

        void Fill(FriendList list)
        {
            // 沒有變化就不重畫，才不會打斷正在操作的人；朋友約的時間過了，「我也來」也要拿掉
            long clock = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            bool passed = list.Friends.Any(f => f.Plan > _planChecked && f.Plan <= clock);
            _planChecked = clock;
            if (rows.GetChildCount() > 0 && list.Friends.SequenceEqual(shown) && list.Plan == mine && !passed) return;
            (shown, mine) = (list.Friends, list.Plan);
            plan.Text = PlanLabel(mine);
            string? focused = GetViewport().GuiGetFocusOwner() is { } f && rows.IsAncestorOf(f) ? f.Name : null;
            foreach (Node child in rows.GetChildren()) { rows.RemoveChild(child); child.QueueFree(); }
            Acquaintance[] strangers = [.. met.Where(m => !shown.Any(f => f.Id == m.Id))];
            if (shown.Length == 0) rows.AddChild(Ui.Centered("還沒有好友。把你的代碼傳給朋友，或填上朋友的代碼", 24, Palette.InkSoft));
            foreach (Friend friend in Sorted(shown)) rows.AddChild(Row(friend));
            foreach (Acquaintance a in strangers) rows.AddChild(Met(a));
            if (focused != null) ((rows.FindChild(focused, true, false) as Control) ?? back).GrabFocus();
        }

        PanelContainer Row(Friend f)
        {
            (string text, Color color) = (f.State, f.Place) switch
            {
                _ when f.Room != "" => ($"邀請你到房號 {f.Room}", Palette.Cinnabar),
                ("asking", _) => ("想加你好友", Palette.Cinnabar),
                ("asked", _) => ("等對方答應", Palette.InkSoft),
                ("friend", "offline") when f.Plan > 0 && f.Plan == mine => ($"約好 {PlanText(f.Plan)}", Palette.Jade),
                _ => Whereabouts(f),
            };
            List<Control> cells = [Cell(f.Name, 226), Cell(text, 250, color)];
            if (f.Room != "") cells.Add(Act("加入", "yes", () => Run("進房中……", async () => Enter(_backend, await _backend.AcceptInvite(f.Id, _closed.Token)))));
            else if (f.State == "asking") cells.Add(Act("答應", "yes", () => Do("處理中……", async () => { await _backend.AcceptFriend(f.Id, _closed.Token); return $"和 {f.Name} 成為好友"; })));
            else if (f.Open) cells.Add(Act("加入", "yes", () => Run("進房中……", async () => Enter(_backend, await _backend.JoinFriend(f.Id, _closed.Token)))));
            else if (InvitePanel.CanInvite(f)) cells.Add(Act("邀請進房", "yes", () => Invite(f)));
            // 他約好了時間，按一下就約同一個時間，不必自己去選
            else if (f.Place == "offline" && f.Plan > DateTimeOffset.UtcNow.ToUnixTimeSeconds() && f.Plan != mine)
                cells.Add(Act("我也來", "yes", () =>
                {
                    // 頁面開著時時間可能已經過了
                    if (f.Plan <= DateTimeOffset.UtcNow.ToUnixTimeSeconds()) { Say($"{f.Name} 約的 {PlanText(f.Plan)} 已經過了", true); return; }
                    long before = mine;
                    Run("處理中……", async () =>
                    {
                        await _backend.Plan(DateTimeOffset.FromUnixTimeSeconds(f.Plan), _closed.Token);
                        await LoadFriends();
                        Say(before > 0 ? $"原本約的 {PlanText(before)} 改成和 {f.Name} 一樣的 {PlanText(f.Plan)}" : $"和 {f.Name} 約好 {PlanText(f.Plan)}，時間到了遊戲開著就會提醒");
                    });
                }));
            FriendRecord? past = records.FirstOrDefault(r => r.Id == f.Id);
            cells.Add(f.State == "friend" ? Act("戰績", "no", () => ShowFriend(f, past))
                : Act(f.State == "asking" ? "拒絕" : "收回", "no", () => Do("處理中……", async () => { await _backend.RemoveFriend(f.Id, _closed.Token); return ""; })));
            if (past != null) cells.Insert(2, Cell(past.Matches > 0 ? $"同場 {past.Matches}　領先 {past.Ahead}" : $"一起打過 {past.Played} 局", 220, Palette.InkSoft));
            var gap = new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            cells.Insert(cells.Count - (cells[^2] is Button ? 2 : 1), gap);
            return Line(f.Room != "" || f.State == "asking", [.. cells]);

            Button Act(string label, string kind, Action pressed)
            {
                Button b = Small(label, pressed);
                b.Name = kind + f.Id;
                // 要做的事用深色，其他留在淺色，一眼分得出來
                if (kind == "yes") Ui.Dress(b, Ui.Look.Dark);
                return b;
            }
        }

        PanelContainer Met(Acquaintance a)
        {
            Button ask = Small("加好友", () => Do("送出中……", async () => (await _backend.AddRecent(a.Id, _closed.Token)).Text));
            ask.Name = "met" + a.Id;
            return Line(false, Cell(a.Name, 226), Cell("最近同場過", 250, Palette.InkSoft), new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill }, ask);
        }

        void Invite(Friend f)
        {
            // 沒約好房號就臨時取一個，朋友按加入就會到，不必自己輸入
            if (settings.Room == "") { settings.Room = NewRoom(); room.Text = settings.Room; enter.Text = "進房"; }
            string where = settings.Room;
            Do("邀請中……", async () => { await _backend.InviteFriend(f.Id, where, cancel: _closed.Token); enter.GrabFocus(); return $"已邀請 {f.Name} 到房號 {where}，按「進房」等對方"; });
        }

        // 做完就重讀名單，不必等下一次更新
        void Do(string doing, Func<Task<string>> action) => Run(doing, async () =>
        {
            string done = await action();
            Fill(await _backend.Friends(cancel: _closed.Token));
            Say(done);
        });
    }

    /// <summary>朋友不一定同時在線上，先說好幾點會來，好友名單就看得到。</summary>
    /// <param name="mine">自己約好的時間，沒有約是 0。</param>
    /// <param name="day">0 是接下來的十二個小時，1 是明天，最遠六天後。</param>
    private void ShowPlan(long mine, Friend[] friends, int day = 0)
    {
        Page("幾點會來？", _backend!.Server.Discord ? "好友會在名單和主選單看到，這台伺服器的 Discord 頻道也會說一聲" : "好友會在名單和主選單看到。過了半小時就自動取消");
        // 今天是接下來的十二個小時；之後的日子從早上八點列到晚上十一點，早上也約得到
        DateTime next = day == 0 ? DateTime.Now.Date.AddHours(DateTime.Now.Hour + 1) : DateTime.Now.Date.AddDays(day).AddHours(8);
        int count = day == 0 ? 12 : 16;
        Button[] days = [.. Enumerable.Range(0, 7).Select(d => Small(d == 0 ? "今天" : DayText(DateTime.Now.Date.AddDays(d)), () => ShowPlan(mine, friends, d)))];
        // 正在看的那天用深底標出來
        Ui.Dress(days[day], Ui.Look.Dark);
        // 還在線上的好友約了下次的時間，名單上看不到，在這裡可以約同一個
        Button[] theirs = [.. friends.Where(f => f.State == "friend" && f.Place != "offline" && f.Plan > DateTimeOffset.UtcNow.ToUnixTimeSeconds() && f.Plan != mine).GroupBy(f => f.Plan).OrderBy(g => g.Key).Take(2)
            .Select(g => Small($"{g.First().Name}{(g.Count() > 1 ? $" 等 {g.Count()} 人" : "")}　{PlanText(g.Key)}", () => Set(DateTimeOffset.FromUnixTimeSeconds(g.Key))))];
        if (theirs.Length > 0) Add([Ui.Text("和好友約同一個時間", 24, Palette.InkSoft), .. theirs]);
        Add(days);
        Button[] hours = [.. Enumerable.Range(0, count).Select(i => new DateTimeOffset(next.AddHours(i))).Select(at => Small(day == 0 ? PlanText(at.ToUnixTimeSeconds()) : at.ToString("HH:mm"), () => Set(at)))];
        // 有「明天」的比較寬，全部一樣寬才排得齊
        foreach (Button hour in hours) hour.CustomMinimumSize = new(160, 0);
        foreach (Button[] row in hours.Chunk(4)) Add(row);
        Button back = Return(ShowFriends);
        Button diary = Small("記到行事曆", () =>
        {
            string with = string.Join("、", friends.Where(f => f.State == "friend" && f.Plan == mine).Select(f => f.Name).Take(3));
            if (!Handheld.AddToCalendar(with == "" ? "奪運：約好上線" : $"奪運：和 {with} 約好上線", DateTimeOffset.FromUnixTimeSeconds(mine))) Say("這支手機沒有可以用的行事曆", true);
        });
        // 約好的時間過了半小時內還留著，那時記到行事曆已經來不及提醒
        bool ahead = mine > DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        Add(mine == 0 ? [back] : Handheld.Is && ahead ? [diary, Small("不約了", () => Set(null)), back] : [Small("不約了", () => Set(null)), back]);
        (day == 0 ? hours[0] : days[day]).GrabFocus();

        void Set(DateTimeOffset? at) => Run("處理中……", async () =>
        {
            await _backend!.Plan(at, _closed.Token);
            await LoadFriends();
            Say(at is { } time ? $"好友會看到你 {PlanText(time.ToUnixTimeSeconds())} 會來{(Handheld.Is ? $"；按「你 {PlanText(time.ToUnixTimeSeconds())} 會來」就能記到行事曆" : "")}" : "已經取消");
        });
    }

    private void ShowBoard(string board, bool friends = false) => Run("讀取中……", async () =>
    {
        Board b = await _backend!.Leaderboard(board, friends, _closed.Token);
        Page(friends ? "好友排行榜" : "排行榜", (b.Records.Length, board) switch
        {
            (0, _) when friends => "你和好友都還沒有上榜，一起打一場就會有",
            (0, "week_wins") => "這週還沒有人奪運，每週一重新計算",
            (0, _) => "還沒有人上榜",
            (_, "week_wins") => "這週真人對局的奪運次數，每週一重新計算",
            (_, "wins") => "真人對局的奪運總次數",
            _ => "真人對局的單局最高氣運",
        });
        // 分兩欄，前 20 名才放得進畫面
        var columns = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        columns.AddThemeConstantOverride("separation", 16);
        foreach (BoardRow[] half in b.Records.Chunk(10)) columns.AddChild(List(half.Select(r => Line(r.Me,
            Cell($"{r.Rank}", 32, r.Rank <= 3 ? Palette.Cinnabar : Palette.InkSoft, true),
            r.Profession is { } job ? Head(job) : new Control { CustomMinimumSize = new(Art.Head(Profession.Commoner).GetWidth() * 2, 0) }, Cell(r.Name, 226), Cell($"{r.Score}", 76, Palette.Ink, true)))));
        if (b.Records.Length > 0) _box.AddChild(columns);
        // 兩句放同一行，滿 20 名時才不會超出畫面
        List<Control> notes = [];
        if (b.Own is { } own && !b.Records.Any(r => r.Me)) notes.Add(Ui.Text($"你是第 {own.Rank} 名，{(board == "best_luck" ? $"氣運 {own.Score}" : $"{own.Score} 次")}", 24, Palette.Jade));
        if (b.Last is { } last)
        {
            string who = last.Names.Length <= 2 ? string.Join("、", last.Names) : $"{last.Names[0]} 等 {last.Names.Length} 人";
            string mine = last.Own is { } o && o.Score < last.Score ? $"；你{(o.Rank > 0 ? $"第 {o.Rank} 名，" : " ")}{o.Score} 次" : "";
            notes.Add(Ui.Text($"上週{(friends ? "好友中" : "")}奪運最多：{who}，{last.Score} 次{mine}", 24, Palette.Cinnabar));
        }
        if (notes.Count > 0) Add([.. notes]);
        (string Id, string Name)[] boards = [("week_wins", "本週奪運"), ("wins", "累計奪運"), ("best_luck", "最高氣運")];
        Button[] others = [.. boards.Where(o => o.Id != board).Select(o => Small(o.Name, () => ShowBoard(o.Id, friends)))];
        Add([.. others, Small(friends ? "看全部" : "只看好友", () => ShowBoard(board, !friends)), Return(() => ShowHome())]);
        others[0].GrabFocus();
    });

    /// <param name="focus">從哪一場的詳情回來，焦點就回到那一列。</param>
    private static Control JobTable(JobStats[] jobs) => List(Professions.All.Select((info, i) =>
    {
        JobStats job = jobs.FirstOrDefault(j => j.Profession == i) ?? new(i, 0, 0);
        Color ink = job.Matches == 0 ? Palette.InkSoft : Palette.Ink;
        return Line(false, Head(i), Cell(info.Name, 76, ink), Cell($"{job.Matches} 場", 76, ink, true), Cell($"奪運 {job.Wins}", 104, job.Wins > 0 ? Palette.Cinnabar : ink, true));
    }));

    /// <summary>和一位好友比戰績；移除好友也在這裡，免得在名單上手滑。</summary>
    /// <param name="focus">從哪一場的詳情回來，焦點就回到那一列。</param>
    private void ShowFriend(Friend f, FriendRecord? past, string? focus = null) => Run("讀取中……", () => FriendPage(f, past, focus));

    private async Task FriendPage(Friend f, FriendRecord? past, string? focus)
    {
        FriendProfile? his = null;
        Button? target = null;
        // 後端還沒更新時沒有這項，仍要能移除好友
        try { his = await _backend!.FriendProfile(f.Id, _closed.Token); }
        catch (BackendException) { }
        string was = KnownNames.Former(f.Id) is { } old ? $"原本叫 {old}。" : "";
        Page(f.Name, was + (past == null ? "還沒有同場過" : past.Matches == 0 ? "還沒有打過列入戰績的對局" : $"同場 {past.Matches} 次，你有 {past.Ahead} 次名次在前面"));
        if (his != null)
        {
            PlayerStats me = _backend!.Profile!.Stats, he = his.Stats;
            // 職業那欄很高，同場紀錄疊在左邊才放得下；兩張表的「你／對方」對齊
            var left = new VBoxContainer { SizeFlagsVertical = SizeFlags.ShrinkBegin };
            left.AddThemeConstantOverride("separation", 12);
            left.AddChild(List([Line(false, Cell("", 330), Cell("你", 110, Palette.InkSoft, true), Cell("對方", 110, Palette.InkSoft, true)),
                Compare("真人對局", me.Matches, he.Matches), Compare("奪運", me.Wins, he.Wins), Compare("最高氣運", me.BestLuck, he.BestLuck),
                .. his.Solo is { } solo && SoloRecords.Marks() is var own ? (PanelContainer[])[Compare("闖關過了幾關", own.Trail, solo.Trail), Compare("得過幾種稱號", own.Titles, solo.Titles), Compare("學會幾招絕活", own.Feats, solo.Feats)] : []]));
            if (his.Recent is { Length: > 0 } recent)
                left.AddChild(List([Line(false, Cell("最近幾次同場", 330, Palette.InkSoft), Cell("你", 110, Palette.InkSoft, true), Cell("對方", 110, Palette.InkSoft, true)),
                    // 手機的列比較高，多了單機三列就放不下五場
                    .. recent.Take(Handheld.Is && his.Solo != null ? 3 : recent.Length).Select(v =>
                    {
                        PanelContainer line = Line(false, Cell(When(v.Time), 200, Palette.InkSoft), Cell(MapName(v.Map), 120), Place(v.Mine, v.His), Place(v.His, v.Mine));
                        if (v.MatchId is not { } id) return line;
                        // 只有列入戰績的才會出現在這裡
                        Button open = Ui.Cover(line, () => ShowMatch(new(id, v.Time, v.Map, v.Mine, v.Players, 0, 0, true), () => ShowFriend(f, past, id), f.Id));
                        if (id == focus) target = open;
                        return line;
                    })]));
            Control jobs = JobTable(his.Jobs);
            var right = new VBoxContainer { SizeFlagsVertical = SizeFlags.ShrinkBegin };
            right.AddThemeConstantOverride("separation", 12);
            right.AddChild(jobs);
            if (his.Together is { Matches: > 0 } all)
            {
                right.AddChild(Ui.Centered($"一起打過 {all.Matches} 局，什麼玩法都算", 24, Palette.InkSoft));
                if (all.Allied > 0) right.AddChild(Ui.Centered($"同隊 {all.Allied} 局，贏 {all.Won} 局", 24, all.Won * 2 > all.Allied ? Palette.Cinnabar : Palette.InkSoft));
            }
            Add(left, right);
        }
        else Add(Ui.Text("現在讀不到對方的戰績", 24, Palette.InkSoft));
        bool sure = false;
        Button back = Return(ShowFriends);
        Add(Small("移除好友", () =>
        {
            if (!sure) { sure = true; Say($"要移除 {f.Name} 的話再按一次", true); return; }
            Run("處理中……", async () => { await _backend!.RemoveFriend(f.Id, _closed.Token); await LoadFriends(); });
        }), back);
        (target ?? back).GrabFocus();

        static Label Place(int rank, int other) => Cell($"第 {rank} 名", 110, rank < other ? Palette.Cinnabar : Palette.Ink, true);

        static PanelContainer Compare(string what, int mine, int his) =>
            Line(false, Cell(what, 330), Cell($"{mine}", 110, mine > his ? Palette.Cinnabar : Palette.Ink, true), Cell($"{his}", 110, his > mine ? Palette.Cinnabar : Palette.Ink, true));
    }

    /// <summary>戰績頁一頁幾場，和後端的一頁相同。</summary>
    private const int HistoryRows = 10;

    /// <summary>最近的已經跟著帳號讀回來，往前翻才問後端。</summary>
    private void TurnHistory(int page) => Run("讀取中……", async () =>
    {
        if (page == 0) { ShowHistory(); return; }
        PastPage older = await _backend!.History(page * HistoryRows, _closed.Token);
        ShowHistory(null, page, older);
    });

    /// <param name="older">不是第一頁時，那一頁的內容。</param>
    private void ShowHistory(PastMatch? focus = null, int page = 0, PastPage? older = null)
    {
        PastMatch[] all = older?.Matches ?? [.. _backend!.Profile!.History.Take(HistoryRows)];
        bool more = older?.More ?? _backend!.Profile!.History.Length > HistoryRows;
        Page(page == 0 ? "戰績" : $"戰績　第 {page + 1} 頁", all.Length == 0 ? "還沒有打完的對局" : "選一場看所有人的結果。至少兩名真人的對局才列入戰績");
        if (page == 0 && Form(_backend!.Profile!.History) is { } form) _box.AddChild(Ui.Centered(form, 24, Palette.Jade));
        Button? target = null;
        List<Control> columns = [];
        if (_backend!.Profile!.Jobs is { Length: > 0 } jobs)
            columns.Add(JobTable(jobs));
        if (all.Length > 0) columns.Add(List(all.Select(m =>
        {
            PanelContainer line = Line(m.Ranked && m.Rank == 1 && !m.Carried,
                Cell(When(m.Time), 140, Palette.InkSoft),
                Head(m.Profession),
                Cell(MapName(m.Map), 84),
                Cell($"第 {m.Rank} 名／{m.Players} 人", 168, m.Rank == 1 ? Palette.Cinnabar : Palette.Ink),
                Cell($"氣運 {m.Luck}", 130, Palette.Ink, true),
                Outcome(m));
            Button open = Ui.Cover(line, () => ShowMatch(m, () => ShowHistory(m, page, older)));
            if (m == focus) target = open;
            return line;
        })));
        foreach (Control column in columns) column.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        if (columns.Count > 0) Add([.. columns]);
        Button back = Return(() => ShowHome());
        List<Control> row = [back];
        if (_backend.Profile.Stats.Matches > 0) row.Insert(0, Small("各場地", ShowMaps));
        Button? turned = null;
        if (more) row.Insert(0, turned = Small("更早的", () => TurnHistory(page + 1)));
        if (page > 0) row.Insert(0, Small("較新的", () => TurnHistory(page - 1)));
        Add([.. row]);
        // 連續往前翻時不必每頁都重新移過去
        (target ?? (page > 0 ? turned : null) ?? back).GrabFocus();
    }

    private static Label Outcome(PastMatch m) => m switch
    {
        { Ranked: true } => Cell("列入戰績", 110, Palette.Jade, true),
        { Team: Teams.None } => Cell("不列入", 110, Palette.InkSoft, true),
        // 分隊看的是隊伍的輸贏，不是自己第幾名
        { Side: Teams.None } => Cell("分隊平手", 110, Palette.InkSoft, true),
        _ => Cell(m.Side == m.Team ? "分隊獲勝" : "分隊落敗", 110, m.Side == m.Team ? Palette.Cinnabar : Palette.InkSoft, true),
    };

    private void ShowMaps() => Run("讀取中……", async () =>
    {
        // 打得最好的在前；場數少的比例起伏大，一樣好時場數多的在前
        MapStats[] maps = [.. (await _backend!.MapStats(_closed.Token)).OrderByDescending(Share).ThenByDescending(m => m.Matches)];
        Page("各場地戰績", maps.Length == 0 ? "還沒有列入戰績的對局" : "勝過對手是名次比你後面的人占多少，越高越拿手");
        if (maps.Length > 0) Add([.. maps.Chunk(Math.Max(5, (maps.Length + 1) / 2)).Select(part =>
        {
            Control column = List([Line(false, Cell("場地", 110, Palette.InkSoft), Cell("場數", 76, Palette.InkSoft, true), Cell("奪運", 76, Palette.InkSoft, true), Cell("勝過對手", 130, Palette.InkSoft, true)),
                .. part.Select(m => Line(false, Cell(MapName(m.Map), 110), Cell($"{m.Matches}", 76, Palette.Ink, true),
                    Cell($"{m.Wins}", 76, m.Wins > 0 ? Palette.Cinnabar : Palette.Ink, true), Cell($"{Share(m):0%}", 130, Share(m) >= .6 ? Palette.Cinnabar : Palette.Ink, true)))]);
            column.SizeFlagsVertical = SizeFlags.ShrinkBegin;
            return column;
        })]);
        Button back = Return(() => ShowHistory());
        Add(back);
        back.GrabFocus();

        static double Share(MapStats m) => m.Rivals == 0 ? 0 : (double)m.Beaten / m.Rivals;
    });

    /// <summary>最近打得如何，列入戰績的與分隊的分開看；都不到三場就看不出什麼，回傳 null。</summary>
    internal static string? Form(PastMatch[] history)
    {
        string[] parts = [.. new[] { Solo(history), Squad(history) }.OfType<string>()];
        return parts.Length == 0 ? null : "最近 " + string.Join("；", parts);
    }

    /// <summary>分隊的輸贏；常常只和朋友分隊玩的人，列入戰績的那些看不出什麼。</summary>
    private static string? Squad(PastMatch[] history)
    {
        PastMatch[] squad = [.. history.Where(m => m.Team != Teams.None)];
        return squad.Length < 3 ? null : $"分隊 {squad.Length} 場贏 {squad.Count(m => m.Side == m.Team)} 場";
    }

    private static string? Solo(PastMatch[] history)
    {
        PastMatch[] ranked = [.. history.Where(m => m.Ranked && m.Players > 1)];
        if (ranked.Length < 3) return null;
        // 人數不同時名次不能直接比，換成贏過多少比例的對手
        var best = ranked.GroupBy(m => MapName(m.Map)).Where(g => g.Count() > 1)
            .Select(g => (Map: g.Key, Beaten: g.Average(m => (double)(m.Players - m.Rank) / (m.Players - 1)))).OrderByDescending(g => g.Beaten).FirstOrDefault();
        return $"{ranked.Length} 場奪運 {ranked.Count(m => m.Rank == 1 && !m.Carried)} 次，平均第 {ranked.Average(m => m.Rank):0.#} 名" + (best.Beaten >= .6 ? $"，最拿手的場地是「{best.Map}」" : "");
    }

    /// <param name="leave">返回時去哪裡，沒有就回到戰績的第一頁。</param>
    /// <param name="friend">從這位好友的頁面點進來的。</param>
    private void ShowMatch(PastMatch m, Action? leave = null, string? friend = null) => Run("讀取中……", async () =>
    {
        (PastPlayer[] players, string[]? why) = await _backend!.MatchDetail(m.MatchId, _closed.Token);
        // 後端不把電腦代打的成績算給玩家，不說的話會以為奪運漏記了
        string covered = players.FirstOrDefault(p => p.Me) is { } mine && (mine.Left || mine.Idle) ? $"。你{(mine.Left ? "中途離開" : "大半時間沒有操作")}，不算奪運與最高氣運" : "";
        bool teamed = players.Any(p => p.Team != Teams.None);
        int lead = teamed ? Score(Teams.Red) - Score(Teams.Blue) : 0;
        string result = !teamed ? $"第 {m.Rank} 名" : lead == 0 ? "平分秋色" : $"{Teams.Names[lead > 0 ? Teams.Red : Teams.Blue]}獲勝";
        Page($"{MapName(m.Map)}　{result}", $"{When(m.Time)}　{(m.Ranked ? "列入戰績" + covered : why is { Length: > 0 } ? $"不列入戰績：{string.Join("、", why)}" : players.Count(p => !p.Bot && !p.Mate && !p.Idle) < 2 ? "不列入戰績：要有兩個人各用自己的帳號上場，掛機不算" : "不列入戰績")}");
        PanelContainer header = Line(false, Cell("", 32), Cell("", 32), Cell("玩家", 226, Palette.InkSoft), Cell("氣運", 76, Palette.InkSoft, true),
            Cell("炸中", 76, Palette.InkSoft, true), Cell("被炸", 76, Palette.InkSoft, true), Cell("", 110));
        _box.AddChild(Ui.Row(List([header, .. players.Select(p => Line(p.Me,
            Cell($"{p.Rank}", 32, p.Rank <= 3 ? Palette.Cinnabar : Palette.InkSoft, true),
            Head(p.Profession),
            Cell(p.Name == "" ? "已刪除的玩家" : p.Name, 226, p.Name == "" ? Palette.InkSoft : teamed && p.Team is 1 or 2 ? Palette.Team(p.Team) : Palette.Ink),
            Cell($"{p.Luck}", 76, Palette.Ink, true), Cell($"{p.Hits}", 76, Palette.Ink, true), Cell($"{p.Taken}", 76, Palette.Ink, true),
            Cell(p.Me ? "你" : p.Bot ? "電腦" : p.Mate ? "同機" : p.Left ? "中途離開" : p.Idle ? "掛機" : "", 110, p.Me ? Palette.Cinnabar : Palette.InkSoft, true)))])));
        Button back = Return(leave ?? (() => ShowHistory(m)));
        string tape = players.FirstOrDefault(p => p.Me) is { } me ? Journal.TapeOf(m.Map == MatchReport.OwnArena ? null : MapName(m.Map), me, m.Time) : "";
        Add(tape == "" ? [back] : [Small("重看", () => Run("讀取中……", async () =>
        {
            MatchTape? found = await TapeStore.Load(tape);
            if (_closed.IsCancellationRequested) return;
            if (found == null) Say("這一場的錄影打不開", true); else RewatchRequested?.Invoke(found, m.MatchId, friend);
        })), back]);
        back.GrabFocus();

        int Score(int team) => Teams.Luck(players.Select(p => (p.Team, p.Luck)), team);
    });

    private static string When(long time) => DateTimeOffset.FromUnixTimeSeconds(time).LocalDateTime.ToString("MM/dd HH:mm");
    private static string MapName(int map) => map < Maps.All.Count ? Maps.All[map].Name : map == MatchReport.OwnArena ? "自訂" : "？";
    /// <summary>職業頭像。伺服器誰都能架，送來的數字不一定對，認不得的畫成凡人。</summary>
    private static TextureRect Head(int profession) => Ui.Picture(Art.Head(profession >= 0 && profession < Professions.All.Count ? (Profession)profession : Profession.Commoner), 2);

    /// <summary>直播或截圖時不露出整個信箱，自己仍認得出是哪一個。</summary>
    private static string Masked(string email) => email.IndexOf('@') is > 0 and var at ? $"{email[..Math.Min(2, at - 1)]}***{email[at..]}" : email;

    private void ShowAccount()
    {
        string email = _backend!.Profile!.Email;
        Page("帳號", email != "" ? $"已綁定 {Masked(email)}" : _backend.Profile.Devices > 1 ? "這個帳號在你的其他裝置也能用。綁定信箱後，裝置都換掉也找得回來" : "帳號只存在這台裝置。綁定信箱或用代碼，就能在別台電腦或手機登入，稱號與單機紀錄也會跟著");
        string address = "", password = "";
        LineEdit mail = Ui.Field("", 100, t => address = t.Trim()), secret = Ui.Field("", 64, t => password = t);
        secret.Secret = true;
        // 手機的鍵盤才會有 @、不自動改成大寫，也不記住密碼
        (mail.VirtualKeyboardType, secret.VirtualKeyboardType) = (LineEdit.VirtualKeyboardTypeEnum.EmailAddress, LineEdit.VirtualKeyboardTypeEnum.Password);
        secret.PlaceholderText = "至少 8 個字";
        Add(Ui.Text("信箱", 24, Palette.Ink), mail);
        Add(Ui.Text("密碼", 24, Palette.Ink), secret);
        Button link = email == ""
            ? Small("綁定到目前帳號", () => Run("綁定中……", async () => { await _backend.LinkEmail(address, password, _closed.Token); ShowAccount(); }))
            : Small("把密碼改成上面這個", () => Run("更改中……", async () => { await _backend.ChangePassword(password, _closed.Token); Say(_backend.Profile.Devices > 1 ? "密碼已更改。其他裝置還登入著，不要的話按「登出其他裝置」" : "密碼已更改"); }));
        bool warned = false;
        Button login = null!;
        login = Small("用信箱登入別的帳號", () =>
        {
            if (!MayLeave(ref warned)) return;
            SwitchAccount(device => _backend.SwitchToEmail(address, password, device, _closed.Token));
        });
        Add(link, login);
        bool sure = false;
        Button delete = Small("刪除帳號", () =>
        {
            if (_busy) return;
            if (!sure) { sure = true; Say("帳號、戰績與排行榜紀錄會永久刪除，無法復原。確定的話再按一次", true); return; }
            // 刪完離開這一頁；留著會馬上又建立新帳號
            Run("刪除中……", async () => { await _backend.DeleteAccount(_closed.Token); Back(); });
        }), back = Return(() => ShowHome());
        bool certain = false;
        Button others = Small("登出其他裝置", () =>
        {
            if (_busy) return;
            if (!certain) { certain = true; Say($"另外 {_backend.Profile.Devices - 1} 台裝置會登出，這台不受影響。確定的話再按一次", true); return; }
            Run("登出中……", async () => { await _backend.SignOutOthers(_closed.Token); ShowAccount(); Say("其他裝置都登出了"); });
        });
        others.Visible = _backend.Profile.Devices > 1;
        Add(Small("用代碼登入", ShowDeviceCode), others, delete, back);
        TypeFirst(mail, back).GrabFocus();
    }

    /// <summary>沒綁信箱的帳號換掉就找不回來，要再按一次才繼續。</summary>
    private bool MayLeave(ref bool warned)
    {
        if (_backend!.Profile!.Email != "" || _backend.Profile.Devices > 1 || warned) return true;
        warned = true;
        Say("這台目前的帳號沒有綁定信箱，換掉後就找不回來。確定的話再按一次", true);
        return false;
    }

    private void SwitchAccount(Func<string, Task> login) => Run("登入中……", async () =>
    {
        string device = AccountFile.NewDeviceId();
        await login(device);
        account.ChangeAccount(device);
        settings.PlayerName = _backend!.Profile!.Name;
        settings.Save();
        ShowHome();
    });

    /// <summary>兩台裝置用同一個帳號，不必綁信箱：一台顯示代碼，另一台輸入。</summary>
    private void ShowDeviceCode()
    {
        Page("用代碼登入", "兩台裝置都打開這一頁，把一台的代碼填到另一台，就會用同一個帳號");
        Label mine = Ui.Text("", 48, Palette.Jade);
        Button show = Small("顯示這台的代碼", () => Run("產生中……", async () =>
        {
            string code = await _backend!.DeviceCode(_closed.Token);
            if (IsInstanceValid(mine)) mine.Text = $"{code[..4]} {code[4..]}";
            Say("5 分鐘內有效，只能用一次。拿到代碼的人能用你的帳號，不要傳給別人");
            // 成績先送上去，另一台一登入就看得到
            Elsewhere.Sync(_backend, _closed.Token, ahead: true);
        }));
        Add(show, mine);
        string typed = "";
        LineEdit field = Ui.Field("", 12, t => typed = t);
        field.PlaceholderText = "另一台的代碼";
        bool warned = false;
        void Go()
        {
            if (typed.Count(char.IsLetterOrDigit) != 8) { Say("代碼是 8 個字，在另一台按「顯示這台的代碼」就看得到", true); return; }
            if (MayLeave(ref warned)) SwitchAccount(device => _backend!.SwitchToDevice(typed, device, _closed.Token));
        }
        field.TextSubmitted += _ => Go();
        Add(field, Small("換成那個帳號", Go));
        Add(Return(ShowAccount));
        show.GrabFocus();
    }

    /// <summary>這一頁多半是來打字的，一打開就停在欄位上；手機會因此馬上彈出鍵盤蓋住畫面，改停在別處。</summary>
    private static Control TypeFirst(LineEdit field, Control other) => Handheld.Is ? other : field;

    // ---- 動作 ----

    /// <summary>留在這一頁時每 5 秒讀一次好友名單，好友也才看得到你在線上。</summary>
    private void Watch(Action<FriendList> changed) => (_watch, _untilPoll) = (changed, 0);

    private async void Poll()
    {
        if (_watch is not { } page || _polling) return;
        _polling = true;
        try
        {
            FriendList list = await _backend!.Friends(cancel: _closed.Token, searching: _search != null);
            // 等回覆時可能已經換頁或離開；正在做別的事時留到下一次，免得舊名單蓋掉新的
            Found();
            (_searching, _rooms) = (list.Searching, list.Rooms);
            _others = list.Online > 0 ? list.Online - 1 : null;
            if (_watch != page || _busy || _closed.IsCancellationRequested) return;
            // 先說這件事，名單裡有邀請時再換成邀請
            if (_search == null && FriendWatch.Accepted(list.Friends) is { } accepted) Say(accepted);
            else if (_search == null && KnownNames.Renamed(list.Friends) is { } renamed) Say(renamed);
            page(list);
        }
        catch (BackendException) { Lost(page); }
        catch (OperationCanceledException) { }
        finally { _polling = false; }
    }

    /// <summary>連續兩次讀不到才說，偶爾掉一次不打擾。配對中有自己的訊息與結果。</summary>
    private void Lost(Action<FriendList> page)
    {
        if (++_misses < 2 || _beforeLost?.Line == _status || _watch != page || _busy || _search != null || _closed.IsCancellationRequested) return;
        _beforeLost = (_status, _status.Text, _status.LabelSettings.FontColor);
        Say(LostText, true);
    }

    /// <summary>恢復後換回原本那行字；這段時間換過頁或有新訊息就不動。</summary>
    private void Found()
    {
        _misses = 0;
        if (_beforeLost is not { } before) return;
        _beforeLost = null;
        if (_closed.IsCancellationRequested || before.Line != _status || _status.Text != LostText) return;
        (_status.Text, _status.LabelSettings.FontColor) = (before.Text, before.Color);
    }

    private void Connect() => Connect(null);

    /// <param name="then">登入後馬上要做的事。</param>
    private void Connect(Action? then)
    {
        Page("線上配對");
        Button back = Ui.Button("返回", Back);
        Add(back);
        // 連不上的伺服器要等上好幾秒，這段時間鍵盤與手把也要能返回
        back.GrabFocus();
        Run($"連線到 {(account.Unconfigured ? "伺服器" : Short(account.Url))}……", async () =>
        {
            _backend = new(account.Url);
            await _backend.SignIn(account.DeviceId, settings.PlayerName, _closed.Token);
            // 在這台登入過卻變成新帳號，不說的話會以為戰績不見了
            if (_backend.Created && account.DeviceAt(account.Url) == account.DeviceId) notice = "原本的帳號已經從這台登出或刪除，現在是新帳號。綁過信箱的話，到「帳號」登入就能找回";
            _offline = null;
            _news = account.Confirm(_backend.Server);
            ShowHome(notice);
            notice = null;
            if (then != null) Callable.From(then).CallDeferred();
            else if (autoStart) Callable.From(StartSearch).CallDeferred();
            // 只回去一次：之後按重試或換伺服器，不能又被帶回這間房
            else if (rejoin is { } room) { rejoin = null; Callable.From(() => EnterRoom(room)).CallDeferred(); }
        }, ShowOffline);
    }

    private async void StartSearch()
    {
        if (_search != null || _busy) return;
        settings.Save();
        var search = _search = new();
        _searchTime = 0;
        Page("線上配對");
        _box.AddChild(new Runners());
        Button cancel = Ui.Button("取消", search.Cancel);
        var hurry = new CancellationTokenSource();
        Button now = null!;
        now = Ui.Button("不等了，直接進場", () => { hurry.Cancel(); now.Disabled = true; cancel.GrabFocus(); });
        Friend? host = null;
        bool accepted = false;
        Button join = Ui.Dress(Ui.Button("", () => { accepted = true; search.Cancel(); }), Ui.Look.Main);
        Control invited = Ui.Row(join);
        invited.Visible = false;
        _box.AddChild(invited);
        Add(now, cancel);
        cancel.GrabFocus();
        // 等待時也繼續報到，好友看得到你在線上；這時收到的邀請可以直接改去朋友那裡
        Watch(list =>
        {
            if (accepted) return;
            if (!now.Disabled) now.Text = list.Playing > 0 ? $"直接加入，已有 {list.Playing} 人" : "不等了，直接進場";
            host = list.Friends.FirstOrDefault(f => f.Room != "");
            invited.Visible = host != null;
            if (host != null) join.Text = $"加入 {host.Name} 的房間";
            else if (GetViewport().GuiGetFocusOwner() == null) cancel.GrabFocus();
        });
        string? problem = null;
        Handoff? found = null;
        try { found = await _backend!.FindMatch(Patience, search.Token, hurry.Token); }
        catch (OperationCanceledException) { }
        catch (BackendException e) { problem = e.Message; }
        _search = null;
        if (_closed.IsCancellationRequested) return;
        if (accepted)
        {
            Run("進房中……", async () => Enter(_backend!, await _backend!.AcceptInvite(host!.Id, _closed.Token)), ShowHome);
            return;
        }
        // 剛好在成局時按下取消，仍以取消為準
        if (found != null && !search.IsCancellationRequested) Enter(_backend!, found);
        else ShowHome(problem);
    }

    /// <summary>執行後端動作：進行中不接受其他動作，失敗就顯示原因並留在原頁。</summary>
    private async void Run(string doing, Func<Task> action, Action<string>? failed = null)
    {
        if (_busy) return;
        _busy = true;
        Say(doing);
        try { await action(); }
        catch (OperationCanceledException) { }
        // 等回覆時已經翻到別頁，動作照樣生效，只是原來那頁不必再更新
        catch (ObjectDisposedException) { }
        catch (BackendException e)
        {
            if (_closed.IsCancellationRequested) return;
            if (failed != null) failed(e.Message); else Say(e.Message, true);
        }
        finally { _busy = false; }
    }

    private void Back()
    {
        settings.Save();
        BackRequested?.Invoke();
    }

    private string Crowd() => _others switch { null => "", 0 => "目前沒有其他人在線上　", { } n => $"另有 {n} 人在線上　" };

    public override void _Process(double delta)
    {
        if (_watch != null && (_untilPoll -= delta) <= 0) { _untilPoll = 5; Poll(); }
        if (_search == null) return;
        _searchTime += delta;
        Say($"{Crowd()}尋找對手中…… {(int)_searchTime} 秒。{Patience.TotalSeconds:0} 秒內沒有人，就由電腦補位");
    }

    // 有些頁一打開就停在空的輸入欄，那裡會先吃掉返回鍵；還沒打字就直接返回，打了字則先結束輸入
    public override void _Input(InputEvent e)
    {
        if (GetViewport().GuiGetFocusOwner() is LineEdit { Text: "" }) _UnhandledInput(e);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!PlayerInput.IsBack(e)) return;
        GetViewport().SetInputAsHandled();
        if (_search != null) _search.Cancel(); else _up();
    }

    // ---- 元件 ----

    /// <summary>有事要處理的排前面，再來是在線上的，離線的以最近上線的在前。</summary>
    internal static IEnumerable<Friend> Sorted(Friend[] friends) => friends.OrderBy(f => (f.Room != "", f.State, f.Place) switch
    {
        (true, _, _) => 0, (_, "asking", _) => 1, (_, _, "game") when f.Waiting => 2, (_, _, "menu") => 3, (_, _, "game") => 4, (_, "friend", _) => f.Plan > 0 ? 5 : 6, _ => 7,
    }).ThenBy(f => f.Place is "menu" or "game" ? 0 : f.Plan).ThenByDescending(f => f.Seen).ThenBy(f => f.Name, StringComparer.Ordinal);

    internal static (string Text, Color Color) Whereabouts(Friend f) => f.Place switch
    {
        "menu" when f.Reply == "skipped" => ("這次不來", Palette.InkSoft),
        "menu" when f.Reply == "waiting" => ("等對方回覆", Palette.Jade),
        "menu" => ("在線上", Palette.Jade),
        "game" when f.Waiting => ("在大廳等人", Palette.Jade),
        "game" => (f.Left > 0 ? $"對局中，剩 {(f.Left + 59) / 60} 分鐘" : "對局中", Palette.Ink),
        _ when Coming(f) => ($"{PlanText(f.Plan)} 會來", Palette.Jade),
        _ => (f.Seen == 0 ? "離線" : $"離線　{Ago(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - f.Seen)}", Palette.InkSoft),
    };

    /// <summary>約了還沒來。約的時間到了以後上線過就算來過了；伺服器要過半小時才取消，這段時間照實寫最後上線。</summary>
    internal static bool Coming(Friend f) => f.Plan > 0 && f.Seen < f.Plan;

    /// <summary>約好的時間，用這台電腦的時區。</summary>
    internal static string PlanText(long time)
    {
        DateTime at = DateTimeOffset.FromUnixTimeSeconds(time).LocalDateTime;
        return (at.Date > DateTime.Now.Date ? DayText(at) + " " : "") + at.ToString("HH:mm");
    }

    /// <summary>最遠只能約六天後，寫星期幾就不會弄錯。</summary>
    private static string DayText(DateTime day) => day.Date == DateTime.Now.Date.AddDays(1) ? "明天" : "週" + "日一二三四五六"[(int)day.DayOfWeek];

    private static string Ago(long seconds) => seconds switch
    {
        < 600 => "剛剛還在",
        < 3600 => $"{seconds / 60} 分鐘前",
        < 86400 => $"{seconds / 3600} 小時前",
        < 30 * 86400 => $"{seconds / 86400} 天前",
        _ => "很久以前",
    };

    internal static Button Small(string text, Action pressed)
    {
        Button b = Ui.Small(text, pressed);
        b.CustomMinimumSize = new(140, 0);
        return b;
    }

    internal static Label Cell(string text, int width, Color? color = null, bool number = false)
    {
        Label cell = Ui.Text(text, 24, color ?? Palette.Ink);
        cell.CustomMinimumSize = new(width, 0);
        // 數字靠右對齊，位數不同才好比大小
        if (number) cell.HorizontalAlignment = HorizontalAlignment.Right;
        else (cell.ClipText, cell.TextOverrunBehavior) = (true, TextServer.OverrunBehavior.TrimEllipsis);
        return cell;
    }

    internal static PanelContainer Line(bool highlight, params Control[] cells)
    {
        HBoxContainer row = Ui.Row(cells);
        row.AddThemeConstantOverride("separation", 12);
        PanelContainer line = Ui.Plate(row);
        line.AddThemeStyleboxOverride("panel", Ui.RowBox(highlight, 8, 2));
        return line;
    }

    private static PanelContainer List(IEnumerable<PanelContainer> lines)
    {
        var list = new VBoxContainer();
        list.AddThemeConstantOverride("separation", 2);
        foreach (PanelContainer line in lines) list.AddChild(line);
        return Ui.Plate(list, "inset", 8);
    }

    /// <summary>找對手時各職業一個追一個，跑過整張紙牌。</summary>
    private sealed partial class Runners : Control
    {
        private const int Scaling = 3, Gap = 34, Speed = 90;
        private float _time;

        public override void _Ready()
        {
            CustomMinimumSize = new Vector2(180, 36) * Scaling;
            SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
            ClipContents = true;
        }

        public override void _Process(double delta)
        {
            _time += (float)delta;
            QueueRedraw();
        }

        public override void _Draw()
        {
            DrawSetTransform(Vector2.Zero, 0, Vector2.One * Scaling);
            float loop = Size.X / Scaling + Gap * Professions.All.Count;
            for (int i = 0; i < Professions.All.Count; i++)
            {
                // 兩端各留半個身位，出場和離場都在紙牌外
                float x = Mathf.PosMod(_time * Speed - i * Gap + loop / 2, loop) - Gap / 2f;
                var runner = new PlayerView { Id = i, Profession = (Profession)i, Facing = 1, OnGround = true, Vel = new(Speed, 0) };
                Art.DrawPlayer(this, runner, new(x, 34), _time, Colors.White);
            }
        }
    }
}
