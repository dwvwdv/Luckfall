using System.Runtime.InteropServices;
using Godot;
using Luckfall.Server;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>程式進入點：依參數啟動專用伺服器或遊戲，並負責畫面切換與 30Hz 推進。</summary>
public partial class Main : Node
{
    private Control? _menu;
    private IMatchSource? _match;
    private NetSession? _session;
    private ServerNode? _server;
    private MatchView? _view;
    private Hud? _hud;
    private Highlight? _highlight;
    private Replay? _replay;
    private ChatPanel? _chat;
    private Settings _settings = null!;
    private Audio? _audio;
    private readonly Curtain _curtain = new();
    private DevOptions _dev = null!;
    private Updater? _updater;
    private double _accumulator;
    private InputLatch _keys = new();
    private Buttons _walk;
    /// <summary>觀戰時看全場，還是拉近看一個人。</summary>
    private bool _whole = true;
    private bool _menuOpen, _finished;
    /// <summary>目前的房間是從後端進來的才有。</summary>
    private BackendClient? _backend;
    private int _shownMatch;
    private string _guestTrouble = "";
    /// <summary>單機打完按「再來一局」與「換職業或場地」時做什麼；從編輯器試玩的要回到編輯器。</summary>
    private Action? _again, _setup;
    private bool _drafting;
    /// <summary>離開目前這間房後回到哪一頁。</summary>
    private Action<string?> _leaveRoom = null!;
    /// <summary>用房號做出邀請好友的畫面；沒有經過後端的房間為 null。</summary>
    private Func<string, InvitePanel>? _invite;
    /// <summary>進房時用的房號；打到一半才進來的人沒看過大廳。</summary>
    private string _room = "";
    /// <summary>大廳裡告訴房主怎麼找朋友進來；不是房主時為空。</summary>
    private Func<string> _hint = () => "";

    public override void _Ready()
    {
        _dev = DevOptions.Parse(OS.GetCmdlineUserArgs());
        if (_dev.ApplyUpdate != null) { ApplyUpdate(_dev.ApplyUpdate); return; }
        if (_dev.Server) { RunDedicatedServer(); return; }

        RenderingServer.SetDefaultClearColor(Palette.Ink);
        Ui.DressScrollBars();
        _settings = Settings.Load();
        PlayerInput.Register(_settings);
        Input.JoyConnectionChanged += PadChanged;
        Journal.Rewatch = ShowTape;
        AddChild(_curtain);
        // 無畫面模式（CI、測試用客戶端）不需要聲音
        if (DisplayServer.GetName() != "headless")
        {
            AddChild(_audio = new Audio(_settings));
            if (DisplayServer.HasFeature(DisplayServer.Feature.VirtualKeyboard)) AddChild(new KeyboardRoom());
            else if (_settings.Fullscreen) Ui.ApplyFullscreen(_settings);
            Input.SetCustomMouseCursor(Ui.Image("cursor"), Input.CursorShape.Arrow, new(2, 2));
            MatchView.ShakeOn = _settings.Shake;
            Handheld.SavePower(_settings.Saver);
        }
        // 自動測試不連後端
        if (_dev is { Online: null, Connect: null, Demo: false } && DisplayServer.GetName() != "headless")
        {
            FriendWatch friends = _friends = new(() => _session == null && _menu is not BackendMenu, () => _match != null && !_finished);
            friends.Joined += EnterRoom;
            friends.Called += Alert;
            AddChild(friends);
        }
        // 從原始碼執行時由 git 更新
        if (_dev.UpdateFrom != null || _dev is { Online: null, Connect: null, Demo: false } && DisplayServer.GetName() != "headless" && !OS.HasFeature("editor"))
            AddChild(_updater = new(_dev.UpdateFrom, _dev.UpdateFailed, _dev.QuitOnFinish ? ok => GetTree().Quit(ok ? 0 : 1) : null));
        if (_dev.Online != null)
        {
            _settings.PlayerName = _dev.Name ?? _settings.PlayerName;
            ShowMatchmaking(null);
        }
        else if (_dev.Connect != null) Join(_dev.Connect, _dev.Room);
        else if (_dev.Editor is { } slot) ShowEditor(slot);
        else if (_dev.Demo) StartSolo();
        else if (!PickUp()) ShowMenu();
    }

    /// <summary>
    /// 引擎關閉時會逐一放掉 C# 這邊的物件，回收執行緒若剛好也在放，偶爾會報錯甚至閃退。
    /// 所以離開前先收乾淨，之後到程序結束都不再回收。
    /// </summary>
    public override void _ExitTree()
    {
        // 手機的執行環境不同，沒有這個問題，也不支援下面的做法
        if (Handheld.Is) return;
        GC.Collect();
        GC.WaitForPendingFinalizers();
        // 只是避免偶發的閃退，做不到就照常關閉
        try { if (!GC.TryStartNoGCRegion(64 << 20)) return; }
        catch (Exception e) when (e is ArgumentOutOfRangeException or InvalidOperationException) { return; }
        // 進入前那次回收又排進一些要收尾的物件；之後不會再回收，這次等完就真的乾淨了
        GC.WaitForPendingFinalizers();
    }

    /// <summary>這個程序是剛下載的新版，只負責替換檔案，見 <see cref="UpdateInstaller"/>。</summary>
    private async void ApplyUpdate(string work)
    {
        string version = Updater.Version;
        int code = 0;
        try { await Task.Run(() => UpdateInstaller.Apply(work, version)); }
        catch (Exception e) { GD.PrintErr($"更新失敗：{e.Message}"); code = 1; }
        GetTree().Quit(code);
    }

    /// <summary>留著參考，否則會被回收而收不到訊號。</summary>
    private PosixSignalRegistration[] _signals = [];

    private void RunDedicatedServer()
    {
        Engine.MaxFps = 60;
        var server = new ServerNode();
        BackendLink? backend;
        try { backend = BackendLink.FromEnvironment(); }
        catch (InvalidOperationException e) { GD.PrintErr(e.Message); GetTree().Quit(1); return; }
        MatchConfig match = Length(_dev.MatchSeconds);
        if (server.Start(_dev.Port, new() { Match = match, MapIndex = _dev.Map, BotLevel = _dev.Bots ?? BotLevel.Normal, Teamed = _dev.Teams ?? false }, _dev.Rooms, new() { MaxPerAddress = _dev.PerAddress }, backend) != Error.Ok)
        {
            GD.PrintErr($"無法監聽 UDP {_dev.Port}，可能已被占用");
            GetTree().Quit(1);
            return;
        }
        AddChild(server);
        // 多留一秒，讓最後一批人收到斷線通知
        server.Drained += () => GetTree().CreateTimer(1).Timeout += () => GetTree().Quit();
        // docker stop 與系統關機送 SIGTERM，Ctrl+C 送 SIGINT。再送一次就不等了
        int asked = 0;
        void Stop(PosixSignalContext signal)
        {
            signal.Cancel = true;
            bool again = Interlocked.Increment(ref asked) > 1;
            Callable.From(() => { if (again) GetTree().Quit(); else server.Drain(); }).CallDeferred();
        }
        _signals = [PosixSignalRegistration.Create(PosixSignal.SIGTERM, Stop), PosixSignalRegistration.Create(PosixSignal.SIGINT, Stop)];
        if (_dev.QuitOnFinish) server.MatchFinished += () => GetTree().CreateTimer(3).Timeout += () => GetTree().Quit();
    }

    private void ShowMenu()
    {
        LeaveEverything();
        _couch = false;
        var menu = new MainMenu(_settings);
        menu.SoloRequested += ShowSolo;
        menu.OnlineRequested += () => ShowOnline(null);
        menu.MatchmakingRequested += () => ShowMatchmaking(null);
        menu.InviteAccepted += (room, url) => ShowMatchmaking(null, null, (room, url));
        menu.ArenaAccepted += map => { StartSolo(map); (_setup, _again, _drafting) = (ShowSolo, () => StartSolo(map), false); };
        menu.FriendAccepted += (code, url) => ShowMatchmaking(null, null, friend: (code, url));
        SetMenu(menu);
        _updater?.AtMenu(menu);
    }

    /// <param name="couch">兩人同機選了還沒畫好的場地，先來這裡畫：畫好按開始還是兩個人玩，返回回到兩人同機。</param>
    private void ShowEditor(int slot, bool couch = false)
    {
        LeaveEverything();
        _couch = couch;
        var editor = new ArenaEditor(slot);
        editor.PlayRequested += map =>
        {
            StartSolo(map);
            (_setup, _again, _drafting) = (() => ShowEditor(slot, couch), () => StartSolo(map), true);
        };
        editor.BackRequested += couch ? ShowCouch : ShowSolo;
        SetMenu(editor);
    }

    private void ShowSolo()
    {
        LeaveEverything();
        _couch = false;
        var menu = new SoloMenu(_settings) { Scores = _friends == null ? null : (map, seconds, level) => _friends.Daily(SoloRecords.Today, map, seconds, level) };
        FreshArena.Prepare();
        FreshArena.Today();
        menu.StartRequested += StartSolo;
        menu.TrailRequested += ShowTrail;
        menu.CouchRequested += () => { ResetDuel(); ShowCouch(); };
        menu.EditRequested += slot => ShowEditor(slot);
        menu.BackRequested += ShowMenu;
        SetMenu(menu);
    }

    /// <summary>多人同機各贏幾局；從單機頁重新進入或有人加入退出時重算。</summary>
    private readonly int[] _duel = new int[CouchPilot.Most];
    /// <summary>分成兩隊時紅隊與藍隊各贏幾局。</summary>
    private readonly int[] _rivals = new int[2];
    /// <summary>記下目前這輪勝場對應的 3P、4P 手把順序，座位換人時歸零。</summary>
    private int[] _duelRoster = [];
    /// <summary>接下來的單機要幾個人一起玩。</summary>
    private bool _couch;
    /// <summary>2P 起每個人的按鍵；只有多人同機的對局裡才有。</summary>
    private InputLatch[] _guests = [];
    /// <summary>這一局坐在這台電腦前的人，依 1P、2P 的順序。</summary>
    private int[] _us = [0];
    private int Crew => _us.Length;

    private void ResetDuel()
    {
        Array.Clear(_duel);
        Array.Clear(_rivals);
        _duelRoster = [];
    }

    private void ShowCouch()
    {
        LeaveEverything();
        FreshArena.Prepare();
        FreshArena.Today();
        var menu = new CouchMenu(_settings);
        menu.StartRequested += StartCouch;
        menu.BackRequested += ShowSolo;
        menu.RosterChanged += ResetDuel;
        SetMenu(menu);
    }

    private void StartCouch()
    {
        _couch = true;
        // 上一局拔掉的手把不再占位子；「再來一局」不經過準備頁，不然那個人會站著不動
        CouchPilot.DropMissing();
        int[] roster = CouchPilot.Roster();
        if (!_duelRoster.SequenceEqual(roster)) { ResetDuel(); _duelRoster = roster; }
        if (_settings.Couch == CouchMode.Trail) StartTrail(new(true), ShowCouch, StartCouch);
        else StartSolo();
    }

    private void ShowTrail()
    {
        LeaveEverything();
        Open(new TrailMenu(_settings, new()));

        void Open(TrailMenu menu)
        {
            menu.StartRequested += StartTrail;
            menu.BackRequested += ShowSolo;
            menu.RestartRequested += () => Open(new(_settings, new()));
            SetMenu(menu);
        }
    }

    // 上一輪結束了，讀出來就會是新的一輪
    private void StartTrail() => StartTrail(new(), ShowTrail, StartTrail);

    private void StartTrail(Trail trail, Action setup, Action again)
    {
        StartSolo(trail.Map, trail);
        trail.Begin();
        (_setup, _again, _drafting) = (setup, again, false);
    }

    private void ShowOnline(string? notice) => ShowOnline(notice, null);

    /// <param name="heirs">剛離開的房間還有別人在，可以接手。</param>
    private void ShowOnline(string? notice, Succession? heirs)
    {
        LeaveEverything();
        var menu = new OnlineMenu(_settings, notice, heirs);
        menu.HostRequested += () => HostRoom();
        menu.TakeOverRequested += () => HostRoom(heirs?.Room);
        menu.JoinRequested += () =>
        {
            if (_settings.Address == "") ShowOnline("先填朋友給你的位址");
            else Join(_settings.Address, _settings.Room);
        };
        menu.ResumeRequested += r =>
        {
            LeaveEverything();
            Connect(r.Host, "", r.Port, seat: r.Token, guests: r.Guests, resumedRoom: r.Room);
        };
        menu.LanRoomPicked += (address, port) => { LeaveEverything(); Connect(address, "", port); };
        menu.BackRequested += ShowMenu;
        SetMenu(menu);
    }

    private void ShowMatchmaking(string? notice) => ShowMatchmaking(notice, null);

    /// <param name="rejoin">連上後直接回到這間房。</param>
    /// <param name="invite">朋友邀請去的房間，可能在另一台伺服器。</param>
    /// <param name="friend">要加的好友，可能在另一台伺服器。</param>
    /// <param name="match">直接打開這一場的結果。</param>
    /// <param name="matchFriend">那一場是從這位好友的頁面打開的。</param>
    private void ShowMatchmaking(string? notice, string? rejoin, (string Room, string Url)? invite = null, (string Code, string Url)? friend = null, string? match = null, string? matchFriend = null)
    {
        LeaveEverything();
        AccountFile account = _dev.Online != null ? AccountFile.Temporary(_dev.Online) : AccountFile.Load();
        var menu = new BackendMenu(_settings, account, notice, autoStart: _dev.Online != null && notice == null && rejoin == null, rejoin, invite, friend) { Reopen = match, ReopenFriend = matchFriend };
        menu.RewatchRequested += (tape, id, from) => ShowTape(tape, () => ShowMatchmaking(null, null, match: id, matchFriend: from));
        menu.Matched += EnterRoom;
        menu.Called += Alert;
        menu.ResumeRequested += (backend, r) =>
        {
            LeaveEverything();
            Connect(r.Host, "", r.Port, "", r.Cert, r.Token, r.Guests, room => new InvitePanel(backend, room, r.Host, r.Port), home: backend.Url, resumedRoom: r.Room);
            _leaveRoom = ShowMatchmaking;
            _backend = backend;
        };
        menu.DirectRequested += () => ShowOnline(null);
        menu.BackRequested += ShowMenu;
        SetMenu(menu);
    }

    /// <summary>等人時常會切去別的視窗；有事要處理就敲一聲鼓，並讓工作列上的圖示閃爍。</summary>
    private void Alert()
    {
        if (DisplayServer.WindowIsFocused()) return;
        DisplayServer.WindowRequestAttention();
        _audio?.Play(Audio.Sound.Drum);
    }

    /// <summary>帶著後端給的票證進房。</summary>
    private void EnterRoom(BackendClient backend, Handoff h)
    {
        Alert();
        LeaveEverything();
        Connect(h.Host, h.Room, h.Port, h.Ticket, h.Cert, invite: room => new InvitePanel(backend, room, h.Host, h.Port), home: backend.Url);
        _backend = backend;
        _hint = () => Uncounted() is { } why ? $"{why}，這樣打不列入戰績" : "";
        _leaveRoom = ShowMatchmaking;
    }

    /// <summary>在大廳離開得太久（手機切去聊天、電腦睡眠），伺服器替他留的座位也過期了。好友房用同一個房號再進去一次；配對的房間多半已經開打，不追。</summary>
    /// <summary>不改存著的房號：這間可能是朋友的房，自己的房號要留著。</summary>
    private void ComeBack(LobbyInfo room) => ShowMatchmaking(null, room.Room);

    private void SetMenu(Control? menu)
    {
        _menu?.QueueFree();
        _menu = menu;
        if (menu == null) return;
        AddChild(menu);
        _audio?.Home();
        _curtain.Sweep();
    }

    private static MatchConfig Length(int? seconds) => seconds is { } s ? new() { MatchTicks = s * MatchConfig.TickRate } : new();

    // 選「隨機」時的順序，整次開著遊戲都用同一副，適合人數的都打過一輪才會重複
    private readonly MapOrder _order = new(new((ulong)Random.Shared.NextInt64()));
    private int _lastPicked = -1;

    private int PickMap() => _lastPicked = _order.Next(_lastPicked, _couch ? CouchMenu.Players(_settings) : _settings.PlayerCount, _settings.Skipped);

    private void StartSolo()
    {
        if (_dev.Map == null && _settings.Map is ArenaStore.Fresh or ArenaStore.Daily) { StartFresh(_settings.Map == ArenaStore.Daily); return; }
        ArenaMap? own = null;
        if (_dev.Map == null && ArenaStore.Slot(_settings.Map) is { } slot)
        {
            // 還沒畫或還有問題，就先去畫好
            if (ArenaStore.Load(slot) is not { } draft || ArenaCheck.Run(draft).Count > 0) { ShowEditor(slot, _couch); return; }
            own = draft.Build();
        }
        StartSolo(own ?? Maps.All[_dev.Map ?? (_settings.Map >= 0 ? _settings.Map : PickMap())], twist: _settings.Twist);
        (_setup, _again, _drafting) = (_couch ? ShowCouch : ShowSolo, _couch ? StartCouch : StartSolo, false);
    }

    private bool _awaitingFresh;
    /// <summary>自動測試時沒有。</summary>
    private FriendWatch? _friends;
    /// <summary>這一局是今日場地時，成績記在哪一天底下。</summary>
    private string? _daily;
    private Control? _freshFrom;

    private async void StartFresh(bool daily)
    {
        _freshFrom = _menu;
        if (_awaitingFresh) return;
        _awaitingFresh = true;
        // 失敗時會重新排，所以每格都再問一次
        Task<ArenaDraft> draft;
        while (!(draft = daily ? FreshArena.Today() : FreshArena.Prepare()).IsCompletedSuccessfully && IsInstanceValid(this)) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        _awaitingFresh = false;
        // 等的時候已經離開這一頁，就留給下一次用
        if (!IsInstanceValid(this) || _menu != _freshFrom) return;
        // 今日場地要和朋友比，大家都用一般玩法
        StartSolo((daily ? draft.Result : FreshArena.TryTake()!).Build(), twist: daily ? Twist.None : _settings.Twist);
        _daily = daily ? SoloRecords.Today : null;
        (_setup, _again, _drafting) = (_couch ? ShowCouch : ShowSolo, _couch ? StartCouch : StartSolo, false);
    }

    /// <summary>正在闖關；一般的單機是 null。</summary>
    private Trail? _trail;
    /// <summary>這一局單機的設定。</summary>
    private (int Seconds, BotLevel Level, Twist Twist) _rules;
    private readonly TwistOrder _twists = new(new((ulong)Random.Shared.NextInt64()));

    /// <summary>這一局單機怎麼開的，切到別的程式時存起來；多人同機與展示是 null。</summary>
    private Interrupted? _start;
    /// <summary>正在快轉回來的那一局。</summary>
    private Interrupted? _back;

    /// <summary>上次打到一半，在背景被手機關掉了，就接著打。</summary>
    /// <returns>false 表示沒有可以接的，照常開主選單。</returns>
    private bool PickUp()
    {
        if (!Handheld.Is || Interrupted.Load() is not { } back) return false;
        // 接好了才重新存，萬一接到一半閃退，下次才不會又卡在同一局
        Interrupted.Delete();
        if (!back.Fresh || back.Place is not { } map) { GiveBack(back); return false; }
        Trail? trail = back.OnTrail ? new(unfinished: true) : null;
        if (trail != null && trail.Map != map) return false;
        StartSolo(map, trail, back: back);
        trail?.Begin();
        _daily = back.Daily;
        if (trail != null) (_setup, _again) = (ShowTrail, StartTrail);
        else (_setup, _again) = (ShowSolo, back.Gift ? () => StartSolo(map) : StartSolo);
        _drafting = false;
        // 重新開始時要用的，和單機頁一樣先準備好
        if (back.Arena != "") { FreshArena.Prepare(); FreshArena.Today(); }
        return true;
    }

    /// <summary>接不回來，至少不要白燒一炷香。</summary>
    private static void GiveBack(Interrupted back)
    {
        if (back.OnTrail) _ = new Trail(unfinished: true);
    }

    /// <summary>手機可能在背景關掉遊戲，先把這一局記下來。</summary>
    private void KeepPlace()
    {
        // 還在接的時候又切出去
        _back?.Save();
        if (!Handheld.Is || _start == null || _back != null || _finished || _drafting || _view == null || _match is not LocalMatch { Current: { } now } match) return;
        Interrupted kept = _start with
        {
            Daily = _daily, Gift = _trail == null && _again != (Action)StartSolo, Sky = Skies.Today, Learned = _learned, Skilled = _skilled,
            Pressed = [.. match.Pressed], Ending = Interrupted.Look(now),
        };
        if (kept.Save()) GD.Print($"KEPT {now.Tick}");
    }

    /// <summary>每一格快轉這麼久（毫秒），畫面才不會停住。</summary>
    private const int SkimMs = 25;

    private void CatchUp(Interrupted back)
    {
        var match = (LocalMatch)_match!;
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        while (match.Pressed.Count < back.Pressed.Length)
        {
            match.Step(back.Pressed[match.Pressed.Count]);
            MatchSnapshot now = match.Current!;
            if (_view == null)
            {
                OpenMatchView(now);
                _menuOpen = true;
                _hud!.ShowCatchUp();
            }
            _view!.Skim(now, match.Events);
            _hud!.Skim(now);
            _highlight!.Advance(now, match.Events);
            _tape?.Add(now, match.Events, match.Said, CardsOf(now));
            _feat?.Step(now, match.Events);
            if (System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds > SkimMs) return;
        }
        if (_view == null || Interrupted.Look(match.Current!) != back.Ending)
        {
            GD.Print("LOST_PLACE");
            GiveBack(back);
            ShowMenu();
            return;
        }
        (_back, _learned, _skilled) = (null, back.Learned, back.Skilled);
        if (_feat is { Times: > 0 } feat)
        {
            // 和照常打的時候一樣：已經練熟（包括這局在被收掉前練熟的）就不再數，也不再寫進度
            if (SoloRecords.FeatTimes(FeatPlace) >= Feat.Mastery(_match!.Map)) (_feat, _hud!.Feat) = (null, "");
            else _hud!.Feat = FeatSoFar(feat);
        }
        _view.Advance(match.Current!, []);
        // 暫停時不會再畫，先把人和鏡頭都擺到現在的位置
        _view.Render(1, 1);
        _hud!.Refresh(match.Current!);
        _hud.ShowPause("剛才打到一半，按「繼續」接著打");
        _keys.Forget();
        GD.Print($"PICKED_UP {match.Current!.Tick}");
        KeepPlace();
    }

    private string FeatSoFar(Feat feat) => $"{Feat.How(_match!.Map)}（這局 {feat.Times}／{Feat.Mastery(_match.Map)} 次）";

    private void StartSolo(ArenaMap map, Trail? trail = null, Twist twist = Twist.None, Interrupted? back = null)
    {
        LeaveEverything();
        (_daily, _trail) = (null, trail);
        // 接著打的那局照存下來的設定；不能先抽一次特別玩法，否則輪替會跳掉一個
        _rules = back != null ? (back.Seconds, back.Level, back.Twist)
            : (_dev.MatchSeconds ?? (trail != null ? Trail.Seconds : _settings.MatchSeconds), _dev.Bots ?? trail?.Now.Level ?? _settings.BotLevel, trail?.Now.Twist ?? _twists.Next(twist));
        bool couch = trail?.Pair ?? _couch;
        if (couch) (_keys, _guests) = (new(new CouchPilot(0)), [.. Enumerable.Range(1, CouchPilot.Crew - 1).Select(i => new InputLatch(new CouchPilot(i)))]);
        _us = [.. Enumerable.Range(0, _guests.Length + 1)];
        int players = back?.Players ?? (couch ? CouchMenu.Players(_settings) : trail != null ? Trail.Players : _settings.PlayerCount);
        bool teamed = back?.Teamed ?? (!couch && trail == null && (_dev.Teams ?? _settings.Teamed));
        Profession job = back?.Profession ?? _dev.Profession ?? _settings.Profession;
        ulong seed = back?.Seed ?? _dev.Seed ?? (ulong)Random.Shared.NextInt64();
        _start = couch || _dev.Demo ? null : new(map.Name, Maps.All.Contains(map) ? "" : ArenaDraft.From(map).ToCode(), players, job, _rules.Level, _rules.Twist, _rules.Seconds, seed, teamed, trail != null);
        _back = back;
        _match = new LocalMatch(map, players, job, _rules.Level, seed, _dev.Demo, _rules.Twist.Apply(Length(_rules.Seconds)), CouchMenu.Sides(couch ? _settings.Couch : teamed ? CouchMode.Allies : CouchMode.Duel, players), couch ? _settings.Guests[..(CouchPilot.Crew - 1)] : null);
    }

    /// <param name="inherited">接手的房間，照原本的設定開。</param>
    private void HostRoom(LobbyInfo? inherited = null)
    {
        LeaveEverything();
        var server = new ServerNode();
        if (server.Start(_dev.Port, new() { Match = Length(_dev.MatchSeconds ?? _settings.MatchSeconds), MapIndex = _dev.Map, BotLevel = _dev.Bots ?? _settings.BotLevel, FillTo = _settings.RoomCount, Teamed = _settings.Teamed, Bots = _settings.RoomBots }) != Error.Ok) { server.Free(); ShowOnline($"無法開房：UDP {_dev.Port} 已被占用"); return; }
        AddChild(_server = server);
        server.AddChild(new LanAdvertiser(server, _dev.Port, _settings.PlayerName));
        PortMapper? mapper = _settings.OpenToInternet ? new(_dev.Port) : null;
        if (mapper != null) server.AddChild(mapper);
        // 虛擬區網（Tailscale）的位址也列出來，用它的朋友看不到自動公告
        string ips = string.Join("、", LanAddress.ForFriends().Take(3));
        string lan = $"同一個網路的朋友會在「連線對戰」看到這間房，也可以輸入位址：{(ips == "" ? "（找不到區網位址）" : ips)}";
        Connect("127.0.0.1", inherited: inherited);
        _hint = () => mapper?.Status ?? lan;
    }

    private void Join(string text, string room = "")
    {
        LeaveEverything();
        var (address, port) = NetAddress.Parse(text, _dev.Port);
        Connect(address, room, port);
    }

    private void Connect(string address, string room = "", int? port = null, string? ticket = null, string cert = "", ulong seat = 0, ulong[]? guests = null, Func<string, InvitePanel>? invite = null, string home = "", LobbyInfo? inherited = null, string resumedRoom = "")
    {
        _session = new(address, port ?? _dev.Port, _settings, _dev.Name, room, ticket ?? _dev.Ticket, cert) { Seat = seat, GuestSeats = guests ?? [], RememberSeat = _server == null && _dev.Online == null, Home = home, Inherited = inherited, ResumedRoom = resumedRoom };
        AddChild(_session);
        _match = _session;
        // 開著選單或疊在大廳上的頁面時，Enter 仍是按下按鈕
        AddChild(_chat = new(_session, () => _menuOpen || _menu?.GetChildren().Any(c => c is ControlsMenu or InvitePanel or LobbyMenu.ArenaPicker or TwistMenu or MateMenu or DemoMenu) == true, () => _menu?.GetChildren().Any(c => c is Practice or DemoMenu) == true,
            () => _menu is LobbyMenu lobby ? lobby.ChatArea : _finished ? _hud?.ChatArea : null));
        _chat.Heard += line =>
        {
            _view?.Say(line);
            _hud?.Say(line);
            (_menu as LobbyMenu)?.Say(line);
        };
        _leaveRoom = ShowOnline;
        (_invite, _room) = (invite, room != "" ? room : resumedRoom);
        _shownMatch = 0;
        _hint = () => "";
        ShowLobby();
    }

    /// <summary>自己要離開。正和區網房主斷線時，下一頁就能接手開房。</summary>
    private void LeaveRoom()
    {
        if (_session?.Stranded is { } heirs) ShowOnline("和房主斷線了", heirs);
        else _leaveRoom(null);
    }

    private void ShowLobby()
    {
        CloseMatchView();
        var lobby = new LobbyMenu(_session!, _settings, () => _hint(), _invite);
        lobby.ChatRequested += () => _chat?.Open();
        lobby.LeaveRequested += LeaveRoom;
        lobby.SomeoneCame += Alert;
        lobby.JustMe += Alert;
        SetMenu(lobby);
    }

    /// <summary>看這一局有沒有使出場地的絕活；不計的局是 null。</summary>
    private Feat? _feat;
    /// <summary>這一局「學會」或「練熟」了絕活，都沒有是空字串。</summary>
    private string _learned = "";
    /// <summary>這一局使出過了，今日差事要看；學會過的也算。</summary>
    private bool _skilled;

    /// <summary>絕活記在哪張場地底下；今日場地每天分開記。</summary>
    private string FeatPlace => _daily ?? _match!.Map.Name;

    /// <summary>這一局會記進「最近對局」，所以邊打邊錄；不記的是 null。</summary>
    private MatchTape.Recorder? _tape;

    /// <summary>重看以前的一局，看完回到「最近對局」。</summary>
    private void ShowTape(MatchTape tape) => ShowTape(tape, () =>
    {
        ShowMenu();
        var book = new TitleBook(_settings);
        _menu!.AddChild(book);
        book.AddChild(new Journal());
    });

    private void ShowTape(MatchTape tape, Action done)
    {
        LeaveEverything();
        var player = new TapePlayer(tape);
        player.Closed += done;
        SetMenu(player);
    }

    private MatchTape.Recorder StartTape(MatchSnapshot first)
    {
        ArenaMap map = _match!.Map;
        int index = Maps.All.IndexOf(map);
        return new(new(_match.LocalId, Math.Max(0, index), CardsOf(first), Arena: index < 0 ? ArenaDraft.From(map).ToCode() : "", Twist: Played), Skies.On(map));
    }

    private PlayerCard[] CardsOf(MatchSnapshot s) => [.. s.Players.Select(p => new PlayerCard(p.Name, p.Profession, p.Team, p.Away, Math.Max(0, Titles.Worn.ToList().IndexOf(TitleOf(p.Id))), PalOf(p.Id), DyeOf(p.Id), Palette.SuitsOf(p.Id)))];

    /// <summary>自己認真打的一局，才算進生涯與最近對局。</summary>
    private bool Counts => !_dev.Demo && !_drafting && (Crew == 1 || _session != null) && _session?.Client.Watching != true;

    private void OpenMatchView(MatchSnapshot first)
    {
        CloseMatchView();
        // 大廳練習或選單裡按著的鍵，要放開再按才算進這一局，不然一開打就在出生點丟爆竹
        _keys.Forget();
        foreach (InputLatch g in _guests) g.Forget();
        if (_session != null) _us = _session.Us;
        // 和單機成績一樣，特別玩法、自己做的場地與多人同機不算；連線也算。練熟的只有今日差事要用時才再看
        ArenaMap here = _match!.Map;
        int known = SoloRecords.FeatTimes(FeatPlace), enough = Feat.Mastery(here);
        string feat = _session?.Client.Watching == true || _dev.Demo || Crew > 1 || here.Look != here && _daily == null || Played != Twist.None || !_settings.TutorialDone || known >= enough && Errands.WantedPlace() != here ? "" : Feat.How(here);
        // 學會過的再寫出還要幾次才練熟
        if (feat != "" && known > 0 && known < enough) feat += $"（一局 {enough} 次就練熟）";
        (_feat, _learned, _skilled) = (feat == "" ? null : new(_match!.Map, _match.LocalId), "", false);
        SetMenu(null);
        if (_session != null) Alert();
        Palette.Assign([.. first.Players.Select(p => p.Team)], [.. first.Players.Select(p => DyeOf(p.Id))], SuitsNow());
        bool alone = _session == null && !_couch && _trail == null && !_dev.Demo;
        Skies.Today = _dev.Weather ?? _back?.Sky ?? (_daily != null ? Skies.Daily(_match!.Map) : alone ? _settings.Sky : null) ?? (Played == Twist.Night && Skies.Of(_match!.Map).Contains(Weather.Night) ? (Weather?)Weather.Night : null) ?? Skies.Pick(_match!.Map, _session == null ? GD.Randi() : Skies.Roll(_match.Map, first.Tick, DateTimeOffset.UtcNow));
        _view = new()
        {
            Lead = () => _session?.Client.Lead ?? 0,
            Whole = Crew > 1 || _session?.Client.Watching == true && _whole,
            Us = _us,
            Cooldown = Cooldown,
            Teaching = () => _hud?.Teaching == true || _session?.Client.Watching == true,
            TitleOf = TitleOf,
            PalOf = PalOf,
            Playing = !_dev.Demo && _session?.Client.Watching != true,
            Watching = _session?.Client.Watching == true,
            Sight = Played.Sight(),
        };
        AddChild(_view);
        _view.Setup(_match!.Map, first, _match.LocalId, _audio);
        // 旁邊的人中途下場只是換個畫面，錄影接著錄
        _tape = !Counts ? null : _joining ? _tape ?? StartTape(first) : StartTape(first);
        _joining = false;
        _audio?.Battle(Art.ThemeOf(_match.Map), Skies.On(_match.Map));
        _hud = new()
        {
            PalOf = PalOf,
            Feat = feat,
            // 試玩自己畫的場地不記職業，不排除的話每次倒數都會當成第一次
            Untried = _session?.Client.Watching != true && !_dev.Demo && !_drafting && Crew == 1 && _settings.TutorialDone && Career.Untried(first.Players[_match!.LocalId].Profession),
            Us = _us,
            Cooldown = Cooldown,
            Exchange = () => _view?.Exchange ?? [],
            Place = Where(),
            Drafting = _drafting,
            Trail = _session == null ? _trail : null,
            Twist = Played,
            Keep = _drafting || _dev.Demo || _match!.Map.Look == _match.Map || ArenaStore.Has(_match.Map) ? null : _match.Map,
            Watching = _session?.Client.Watching == true,
            Online = _session != null,
            // 和大廳一樣，坐滿時先說明，不讓好友答應了才被擋在外面
            Invite = _invite is { } invite && (_session?.Client.Lobby?.Room ?? _room) is { Length: > 0 } code ? () =>
            {
                InvitePanel panel = invite(code);
                panel.Full = () => _session?.Client.Lobby is { Seats.Length: >= MatchSim.MaxPlayers };
                return panel;
            } : null,
            Bring = () => _session is { Client: { Watching: false, Lobby: null or { FillLocked: false, Settings.Bots: true } } } && !Handheld.Is && _session.Guests.Count is var beside && beside < Mates.Most && (beside == 0 || CouchPilot.Spare) ? ($"加入 {beside + 2}P", BringGuest) : null,
            LeaveNote = () => _server != null ? "你是房主，離開後這間房就會關掉" : _session?.Stranded != null ? "不想等房主的話，離開後可以接手開房" : "",
            Recorded = _backend != null,
            Settings = _settings,
            Instant = _dev.Demo,
            WantsAgain = id => _session?.Client.WantsAgain(id),
            Wins = id => _session?.Client.Wins(id) ?? 0,
            Series = () => _session?.Client.Series ?? SeriesInfo.None,
            NextMaps = () => _session?.Client.NextMaps ?? [],
            Highlight = _highlight = new(),
            Replay = PlayBest,
            Retake = best => new(_match!.Map, best, null, () => { }) { Small = true, Sight = Played.Sight(), TitleOf = TitleOf, PalOf = PalOf, Signed = _session == null && Crew == 1 && !_dev.Demo ? (_match.LocalId, _settings.PlayerName) : null },
            Rivals = Crew > 1 ? null : () => _view?.Rivals ?? default,
            Dodges = () => _view?.Dodges ?? 0,
            Fooled = () => _view?.Fooled ?? 0,
            // 結算當下的那一份；之後才到的事件不能讓圖和旁邊的數字對不上
            Spots = () => [.. _view?.Spots ?? []],
        };
        AddChild(_hud);
        _hud.Setup(_match!.Map, first, _match.LocalId);
        _curtain.Sweep();
        if (!_dev.Demo && Crew == 1 && !_settings.TutorialDone && _session?.Client.Watching != true) _hud.StartCoach(first.Players[_match.LocalId].Profession);
        _hud.RestartRequested += _again;
        _hud.LevelRequested += level =>
        {
            _settings.BotLevel = level;
            _settings.Save();
            _again?.Invoke();
        };
        _hud.AgainRequested += () => _session?.Again();
        _hud.VoteRequested += choice => _session?.Client.Vote(choice);
        // 連線時回到來的地方，和從大廳離開一樣；中途離開的人馬上看得到「回到對局」
        _hud.MenuRequested += () => { if (_session != null) LeaveRoom(); else ShowMenu(); };
        _hud.SetupRequested += _setup;
        _hud.ResumeRequested += ToggleMenu;
        // 等這次觸控處理完再開，否則聊天欄會把同一次觸控當成點到別處而馬上關掉
        _hud.ChatRequested += () => Callable.From(() => { _chat?.Open(); }).CallDeferred();
    }

    /// <summary>旁邊的人中途下場，正要換成多一個人的畫面。</summary>
    private bool _joining;

    /// <summary>身邊的人現在就下場，接手一個電腦，不必等這局打完。</summary>
    private void BringGuest()
    {
        ToggleMenu();
        int beside = _session!.Guests.Count;
        if (beside == 0) CouchPilot.Seat(2); else CouchPilot.Claim();
        _session.Bring(_settings.Guests[beside]);
    }

    private int Cooldown(int id) => _session?.Cooldown(id) ?? (_match as LocalMatch)?.Cooldown(id) ?? 0;

    /// <summary>誰在哪張場地打的；單機再加上會影響氣運高低的設定。</summary>
    private string Where()
    {
        string place = _daily != null ? $"今日場地「{_match!.Map.Name}」" : _match!.Map.Name;
        if (_session?.Client.Watching == true) return place;
        // 表格裡自己那列只寫「你」，傳給朋友看時要認得出是誰
        place = $"{(Crew > 1 ? $"{CouchPilot.People(Crew)}同機" : _settings.PlayerName)}　{place}";
        if (_session != null || Crew > 1 && _settings.Couch == CouchMode.Duel) return place;
        if (_trail != null) return $"{place}　闖關第 {_trail.Passed + 1} 關　{Trail.Tell(_trail.Passed)}";
        return $"{place}　{Ui.LengthText(_rules.Seconds)}　電腦：{BotTuning.All[(int)_rules.Level].Name}{(_rules.Twist == Twist.None ? "" : $"　{Twists.All[(int)_rules.Twist].Name}")}";
    }

    private static bool Won(MatchSnapshot s, PlayerView me) =>
        s.Teamed ? s.TeamLuck(me.Team) > s.TeamLuck(Teams.Other(me.Team)) : s.Ranking().First(r => r.PlayerId == me.Id).Rank == 1;

    /// <summary>生涯成績單機與連線都算。要在 <see cref="KeepSolo"/> 之前記，第一次才不會把這一局算兩遍。</summary>
    private void KeepCareer(MatchSnapshot s)
    {
        if (!Counts) return;
        PlayerView me = s.Players[_match!.LocalId];
        _hud!.Mastered = Career.Add(me, Won(s, me));
        Journal.Add(_match.Map.Name, _session != null, s, me, _tape);
        _tape = null;
        int rank = s.Ranking().First(r => r.PlayerId == me.Id).Rank;
        _hud.Errand = Errands.Add(new(me, s.Teamed ? Won(s, me) ? 1 : s.Players.Length : rank, Won(s, me), _view?.Dodges ?? 0, _daily != null, _trail != null && rank <= _trail.Now.Need, _skilled ? _match.Map : null));
        if (SoloRecords.Feats().Count == Maps.All.Count && !TitleBook.Has(Titles.Versatile) && TitleBook.Keep(Titles.Versatile)) _hud.Mastered = _hud.Mastered == "" ? Titles.Versatile : $"{_hud.Mastered}、{Titles.Versatile}";
    }

    /// <summary>記下單機的成績；展示、特別玩法與自己做的場地不算：場地隨時會改，名字也可能和內建的一樣。</summary>
    private void KeepSolo(Hud hud, MatchSnapshot s)
    {
        if (_session != null || _dev.Demo || Crew > 1 || _match!.Map.Look != _match.Map && _daily == null) return;
        PlayerView me = s.Players[_match.LocalId];
        // 特別玩法的氣運不能和一般的比，不留紀錄；闖關的進度照算
        if (_rules.Twist == Twist.None) hud.ShowRecord(SoloRecords.Add(_daily ?? _match.Map.Name, _daily != null ? "今日場地" : _match.Map.Name, _rules.Seconds, _rules.Level, me.Luck, Won(s, me), _learned));
        if (_daily != null) Compare(hud, _daily, _match.Map, hud.Record);
        if (_trail == null)
        {
            (_settings.Pace, hud.Advice) = s.Teamed ? _settings.Pace.After(_rules.Level, Won(s, me) ? 1 : 2, 2) : _settings.Pace.After(_rules.Level, s.Ranking().First(r => r.PlayerId == me.Id).Rank, s.Players.Length);
            // 特別玩法沒有紀錄那一行，紀錄太長也放不下按鈕；沒說出口的建議不算提過
            if (hud.Advice is { } advice) hud.AdviceUnheard = () => { _settings.Pace = _settings.Pace.Unheard(advice); _settings.Save(); };
            _settings.Save();
            return;
        }
        // 一般關卡的紀錄那行也要看得到，闖關進度接在下面
        string step = _trail.Finish(s.Ranking().First(r => r.PlayerId == me.Id).Rank);
        hud.ShowRecord(_rules.Twist == Twist.None && hud.Record != "" ? $"{hud.Record}\n{step}" : step);
        if (_trail.Passed == Trail.Stages.Length && TitleBook.Keep(Titles.Conqueror)) hud.Mastered = hud.Mastered == "" ? Titles.Conqueror : $"{hud.Mastered}、{Titles.Conqueror}";
    }

    /// <summary>多人同機不記成績，只寫這一輪各贏幾局；一起闖關時記下進度。</summary>
    private void KeepDuel(Hud hud, MatchSnapshot s)
    {
        if (Crew == 1 || _session != null || s.Teamed && _settings.Couch != CouchMode.Rivals) return;
        if (s.Teamed)
        {
            if (s.TeamLuck(Teams.Red) - s.TeamLuck(Teams.Blue) is not 0 and var lead) _rivals[lead > 0 ? 0 : 1]++;
            hud.ShowRecord($"{Teams.Names[Teams.Red]}贏過 {_rivals[0]} 局　{Teams.Names[Teams.Blue]}贏過 {_rivals[1]} 局");
            return;
        }
        List<RankEntry> ranking = s.Ranking();
        RankEntry[] ours = [.. ranking.Where(r => r.PlayerId < Crew)];
        if (_trail != null) { hud.ShowRecord(_trail.Finish(ours[0].Rank)); return; }
        if (ours[0].Rank != ours[1].Rank) _duel[ours[0].PlayerId]++;
        hud.ShowRecord(string.Join("　", _duel.Take(Crew).Select((won, i) => $"{i + 1}P 贏過 {won} 局")));
    }

    /// <summary>今日場地打完，補上在好友之間排第幾。</summary>
    private async void Compare(Hud hud, string day, ArenaMap map, string record)
    {
        if (_friends == null || await _friends.Daily(day, map, _rules.Seconds, _rules.Level) is not { Length: > 0 } scores || !IsInstanceValid(hud)) return;
        DailyScore rival = scores.First(s => !s.Me);
        int me = scores.FirstOrDefault(s => s.Me)?.Luck ?? 0, rank = scores.Count(s => s.Luck > me) + 1;
        hud.ShowRecord($"{record}\n今天在好友中第 {rank}　{rival.Name} 拿過 {rival.Luck}");
    }

    /// <summary>照房間現在的設定打會不列入戰績的原因，會列入就是 null。和 MatchReport.Casual 的條件一致。</summary>
    private string? Uncounted()
    {
        if (_session?.Client.Lobby is not { } l) return null;
        string[] why = [.. new[]
        {
            l.Arena != "" ? "不是內建場地" : "",
            l.Settings.Teamed ? "分成兩隊" : "",
            l.Settings.Twist != Twist.None ? "選了特別玩法" : "",
            !l.LengthLocked && l.Settings.MatchSeconds * MatchConfig.TickRate != new MatchConfig().MatchTicks ? "改過時間" : "",
            !l.Settings.Bots && l.Seats.Count(s => !s.Rest) < MatchSim.MinPlayers ? $"不到 {MatchSim.MinPlayers} 人" : "",
        }.Where(t => t != "")];
        return why.Length == 0 ? null : string.Join("、", why);
    }

    /// <summary>結算時說明這場有沒有列入戰績。只是附帶的資訊，讀不到就不說。</summary>
    private async void TellRecord(Hud hud)
    {
        if (_backend is not { Profile: { } before } backend) return;
        // 等回覆時可能已經回到大廳改了設定，所以先記下來
        string why = Uncounted() ?? "至少要兩名真人打完，掛機的不算";
        try
        {
            if (await backend.LatestMatch(before.History.FirstOrDefault()?.MatchId) is not { } match) return;
            string text = $"這場不列入戰績：{why}", rest = "";
            if (match.Ranked)
            {
                PlayerStats now = backend.Profile!.Stats;
                int? week = (await backend.Leaderboard("week_wins")).Own?.Rank;
                rest = $"{(week is { } r ? $"　本週第 {r} 名" : "")}{(now.BestLuck > before.Stats.BestLuck && before.Stats.Matches > 0 ? "　氣運新高！" : "")}";
                text = $"列入戰績：真人對局 {now.Matches} 場　奪運 {now.Wins} 次{rest}";
            }
            // 等回覆時可能已經開了下一局或離開
            if (IsInstanceValid(hud)) hud.ShowRecord(text);
            Acquaintance[] met = await backend.RecentPlayers(match.MatchId);
            if (met.Length == 0) return;
            Friend[] known = (await backend.Friends(inRoom: true)).Friends;
            Acquaintance[] friends = [.. met.Where(m => known.Any(f => f.Id == m.Id && f.State == "friend"))];
            met = [.. met.Where(m => !known.Any(f => f.Id == m.Id && f.State != "asking"))];
            // 按了「加好友」之後，那行要留給送出的結果，下面的同場紀錄晚到也不能蓋掉
            bool asked = false;
            if (IsInstanceValid(hud)) hud.OfferFriends(met.Length, () => { asked = true; return AskAll(backend, met); });
            if (!match.Ranked || friends.Length == 0) return;
            FriendRecord[] records = await backend.FriendRecords();
            // 只說最常一起打的那位，第一次同場沒有什麼好比；多一行會把按鈕擠出紙牌，所以取代總場數
            if (records.Where(r => r.Matches > 1 && friends.Any(f => f.Id == r.Id)).MaxBy(r => r.Matches) is not { } old || !IsInstanceValid(hud) || asked) return;
            hud.ShowRecord($"列入戰績：和 {friends.First(f => f.Id == old.Id).Name} 同場 {old.Matches} 次　領先 {old.Ahead} 次{rest}");
        }
        catch (BackendException) { }
    }

    /// <summary>向同場的人送好友申請，回傳結果。有人不收時照樣送其他人的。</summary>
    private static async Task<string> AskAll(BackendClient backend, Acquaintance[] met)
    {
        List<Asked> sent = [];
        string problem = "";
        foreach (Acquaintance a in met)
        {
            try { sent.Add(await backend.AddRecent(a.Id)); }
            catch (BackendException e) { problem = $"{a.Name}：{e.Message}"; }
        }
        // 對方先邀過的直接成為好友，其他的還要等
        string[] lines = [.. sent.GroupBy(a => a.State).Select(g => (g.First() with { Name = g.Count() > 2 ? $"{g.Count()} 人" : string.Join("、", g.Select(a => a.Name)) }).Text)];
        return string.Join("。", problem == "" ? lines : [.. lines, problem]);
    }

    /// <summary>這個人戴著的稱號；單機時只有自己戴。</summary>
    private string TitleOf(int id) => _session?.Client.TitleOf(id) ?? (id == _match!.LocalId ? _settings.Title : "");

    /// <summary>這一局實際打的特別玩法。</summary>
    private Twist Played => _session?.Client.Twist ?? _rules.Twist;

    private int DyeOf(int id) => _session?.Client.DyeOf(id) ?? (Crew == 1 && !_dev.Demo && id == _match!.LocalId ? _settings.Dye : 0);

    /// <summary>每個人要穿名家裝的職業；單機時只有自己有。</summary>
    private IEnumerable<int> SuitsNow() => _session?.Client.Suits
        ?? _match!.Current!.Players.Select(p => !_dev.Demo && p.Id == _match.LocalId ? Career.Suits(_settings) : 0);

    private int PalOf(int id) => _session?.Client.PalOf(id) ?? (id == _match!.LocalId ? _settings.Pal : Pals.OfBot(_match.Current!.Players[id].Name));

    private void PlayBest(Highlight best, Action done)
    {
        _view!.Visible = false;
        AddChild(_replay = new(_match!.Map, best, _audio, () =>
        {
            _replay?.QueueFree();
            _replay = null;
            _view!.Visible = true;
            _view.Focus();
            done();
        }) { TitleOf = TitleOf, PalOf = PalOf, Sight = Played.Sight() });
    }

    private void CloseMatchView()
    {
        Skies.Today = Weather.Usual;
        _replay?.QueueFree();
        _replay = null;
        _view?.QueueFree();
        _hud?.QueueFree();
        (_view, _hud) = (null, null);
        (_menuOpen, _finished, _joining, _accumulator) = (false, false, false, 0);
        _keys.Clear();
        foreach (InputLatch g in _guests) g.Clear();
    }

    private void LeaveEverything()
    {
        // 自己離開的就不必再接
        if (_match is LocalMatch && Handheld.Is) Interrupted.Delete();
        (_start, _back) = (null, null);
        CloseMatchView();
        SetMenu(null);
        _session?.QueueFree();
        _chat?.QueueFree();
        _server?.QueueFree();
        (_session, _server, _match, _chat, _backend) = (null, null, null, null, null);
        (_keys, _guests, _us) = (new(), [], [0]);
        // 單機打的今日場地或闖關，留著的話下一局連線對戰會被當成也是，連差事都會算進去
        (_daily, _trail) = (null, null);
    }

    private void ToggleMenu()
    {
        if (_hud == null || _finished || _back != null) return;
        _menuOpen = !_menuOpen;
        if (_menuOpen) _hud.ShowPause(); else _hud.CloseOverlay();
        // 接著打下去，記下的就舊了；留著的話打輸了關掉重開就能反悔
        if (!_menuOpen && _start != null && Handheld.Is) Interrupted.Delete();
        _keys.Forget();
        foreach (InputLatch g in _guests) g.Forget();
    }

    /// <summary>打到一半手把沒電或斷線，單機先暫停，免得人站著挨炸。</summary>
    private void PadChanged(long device, bool connected)
    {
        if (connected) return;
        // 多人同機時每支手把都有人拿著
        bool used = PlayerInput.Lost((int)device) || Crew > 1;
        if (!used || _match == null || _session != null || _menuOpen || _finished || _dev.Demo) return;
        ToggleMenu();
        _hud?.ShowPause(Handheld.Is ? "手把斷線了，用螢幕上的按鈕也能繼續" : "手把斷線了，接回來再繼續");
    }

    public override void _Notification(int what)
    {
        if (what == NotificationWMGoBackRequest) Handheld.PressBack();
        // 點朋友的連結切回來時，邀請寫在主頁上
        else if (what == NotificationWMWindowFocusIn && Handheld.Is) GetTree().CreateTimer(.8).Timeout += () =>
        {
            if (!InviteClip.Linked) return;
            if (_session == null && _menu is SoloMenu or OnlineMenu) ShowMenu();
            // 打完了就是結算頁，暫停選單已經收起來，蓋上去就回不到結算了
            else if (_match != null && _menuOpen && !_finished && _back == null) _hud?.ShowPause();
        };
        // 接電話或切到別的程式時，單機先暫停
        else if (what == NotificationApplicationPaused && _match != null && _session == null && !_dev.Demo)
        {
            if (!_menuOpen) ToggleMenu();
            KeepPlace();
        }
    }

    public override void _Input(InputEvent e)
    {
        if (_dev.Server || _dev.ApplyUpdate != null) return;
        PlayerInput.Observe(e);
        Ui.MindPointer(e);
        if (Handheld.Is)
        {
            Handheld.NoteBackKey(e);
            TapHelp.Aim(e, this);
        }
        if (e.IsActionPressed(PlayerInput.Fullscreen)) Ui.ToggleFullscreen(_settings);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        // 主頁上沒有東西可以關了，手機的返回鍵就是離開。返回鍵送來的是 Esc；手把的 Start 也算選單鍵，按了不能就關掉遊戲
        if (Handheld.Is && _menu is MainMenu && e is InputEventKey && e.IsActionPressed(PlayerInput.Menu)) GetTree().Quit();
        if (_menuOpen ? PlayerInput.IsBack(e) : e.IsActionPressed(PlayerInput.Menu)) ToggleMenu();
    }

    public override void _Process(double delta)
    {
        if (_match == null) return;
        if (_session != null && !UpdateSession()) return;
        if (_back is { } back) { if (!Curtain.Sweeping) CatchUp(back); return; }
        // 只有單機能暫停；連線時開選單只是放開按鍵
        if (_menuOpen && _session == null) return;

        _keys.Poll(_menuOpen);
        foreach (InputLatch g in _guests) g.Poll(_menuOpen);
        if (!_menuOpen && !_finished && PlayerInput.Shouted() is { } line)
        {
            if (Crew > 1 && _match is LocalMatch here) here.Say(CouchPilot.Shouter(), line);
            else if (Crew > 1 && CouchPilot.Shouter() is > 0 and var seat && seat <= _session?.Guests.Count) _session.Guests[seat - 1].Say(line);
            else if (_session?.Client.Watching == true) _chat!.Shout(line);
            else _match.Say(line);
        }
        _accumulator += Math.Min(delta, .25) * _dev.Speed;
        // 觀戰時跳躍鍵沒有別的用途
        if (_view != null && !_menuOpen && !_finished && _session?.Client.Watching == true && PlayerInput.Tapped().HasFlag(Buttons.Jump)) _view.Whole = _whole = !_whole;
        while (_accumulator >= MatchConfig.Dt && !_finished)
        {
            _accumulator -= MatchConfig.Dt;
            Buttons input = _keys.Next(_session != null && _dev.Demo ? DemoWalk() : null);
            for (int i = 0; i < _guests.Length; i++)
                if (_match is LocalMatch local) local.GuestInputs[i] = _guests[i].Next();
                else _session!.GuestInputs[i] = _guests[i].Next(_dev.Demo ? DemoWalk() : null);
            _match.Step(input);
            if (_match.Current is not { } now) continue;
            if (_view == null) OpenMatchView(now);
            // 中途有人下場就換成他的衣服
            if (_session != null) Palette.Dress(_session.Client.Suits);
            _view!.Advance(now, _match.Events);
            _highlight!.Advance(now, _match.Events);
            _view.Say(_match.Said);
            _tape?.Add(now, _match.Events, _match.Said, CardsOf(now));
            if (_view.Praise is { } praise) _hud!.Praise(praise, _view.PraiseColor);
            if (_feat?.Step(now, _match.Events, _session?.Client.Covered != true) == true)
            {
                string place = FeatPlace;
                int times = _feat.Times, enough = Feat.Mastery(_match.Map), known = SoloRecords.FeatTimes(place);
                bool expert = known >= enough, mastered = !expert && times >= enough;
                if (mastered) _learned = "練熟";
                else if (known == 0) _learned = "學會";
                SoloRecords.KeepFeat(place, times);
                _skilled = true;
                _hud!.Feat = expert || mastered ? "" : FeatSoFar(_feat);
                if (expert || mastered) _feat = null;
                _hud!.Praise(mastered ? "絕活練熟了！" : times == 1 ? "絕活！" : $"絕活 {times}／{enough}", mastered ? Palette.Gold : Palette.Jade);
                _audio?.Play(Audio.Sound.Firework);
            }
            if (_view.Scored) _hud!.Cheer();
            _hud!.Refresh(now);
            if (_session?.Client is { RoundTripMs: { } ms } client) _hud.ShowConnection(ms, client.SnapshotLoss);
            _hud.AdvanceCoach(input, now);
            _hud.ShowCovered(_session?.Client.Covered == true && now.Phase == MatchPhase.Playing);
            if (now.Phase == MatchPhase.Finished) { _finished = true; KeepCareer(now); KeepSolo(_hud, now); KeepDuel(_hud, now); if (!_dev.Demo && Crew == 1 && _session?.Client.Watching != true) _hud.FreshPals = PalBook.Fresh; _hud.ShowResult(now); TellRecord(_hud); }
            if (_dev.OnTick(this, now.Tick, _finished)) break;
        }
        _view?.Render(_finished ? 1 : (float)(_accumulator / MatchConfig.Dt), (float)delta);
        if (_view != null && _hud != null)
        {
            _hud.MakeRoom(_view.LocalOnScreen, _view.OnScreen());
            _view.Plates = _hud.Plates;
        }
    }

    /// <returns>false 表示這一幀不需要推進對局。</returns>
    private bool UpdateSession()
    {
        if (_session!.Failure is { } reason)
        {
            if ((_dev.Connect ?? _dev.Online) != null && _dev.QuitOnFinish) { GD.PrintErr($"連線失敗：{reason}"); GetTree().Quit(1); }
            if (_backend != null && _session.Dropped is { CanEvict: true } room) ComeBack(room); else if (_session.Heirs is { } heirs) ShowOnline(reason, heirs); else _leaveRoom(reason);
            return false;
        }
        if (_session.NewHome is { } home)
        {
            LeaveEverything();
            Connect(home.Address, "", home.Beacon.Port);
            return false;
        }
        // 旁邊有人時鍵盤與手把分給大家。對局中按「加入 2P」時，2P 還在連線，或沒有電腦可接手只能先觀戰，1P 照舊用全部的鍵，不必先讓出一半
        int guests = _session.Guests.Count;
        bool split = guests > 0 && (_session.Client.State != NetState.Playing || _session.Us.Length > 1);
        if (guests != _guests.Length || split != _keys.Shared) (_keys, _guests) = (split ? new(new CouchPilot(0)) : new(), [.. Enumerable.Range(1, guests).Select(i => new InputLatch(new CouchPilot(i)))]);
        if (_session.Reconnecting) _hud?.Notice(_session.Retrying);
        NetClient client = _session.Client;
        if (client.State == NetState.Lobby && _view != null) ShowLobby();
        if (_session.Gathering) return false;
        if (client.State == NetState.Playing && client.MatchNumber != _shownMatch)
        {
            _shownMatch = client.MatchNumber;
            if (_view != null) CloseMatchView();
        }
        // 旁邊的人中途下場，或是連線慢、開局後才到
        if (_view != null && !_finished && client.State == NetState.Playing && _session.Us.Length > _us.Length)
        {
            CloseMatchView();
            _joining = true;
        }
        if (_guestTrouble != _session.GuestTrouble && (_guestTrouble = _session.GuestTrouble) != "") _hud?.Praise(_guestTrouble.Split('：')[0], Palette.Cinnabar);
        if (client.State == NetState.Lobby && guests < _dev.Guests && _session.GuestTrouble == "") _session.Bring(_settings.Guests[guests]);
        if (client.State == NetState.Lobby && _dev.Demo && client.Lobby!.Seats.Length >= _dev.ReadyAt && !client.Lobby.Seats[client.Lobby.LocalSeat].Ready) client.SetReady(true);
        return client.State == NetState.Playing;
    }

    /// <summary>連線展示模式用的隨機走動。</summary>
    private Buttons DemoWalk()
    {
        if (GD.Randf() < .08f) _walk = (Buttons)GD.RandRange(0, 127);
        return _walk;
    }
}
