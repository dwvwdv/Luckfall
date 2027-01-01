using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>
/// 停在主選單或打單機時，在背後讓好友看得到你在線上，有人邀請、想加好友、好友在大廳等人或上線就跳出紙牌。
/// 只用已經存在的線上帳號，沒用過線上配對的人不會因此建立帳號。
/// </summary>
/// <param name="available">現在能不能接受邀請。已經在房間裡，或「線上配對」頁自己會顯示邀請時為 false。</param>
/// <param name="playing">正在打單機；紙牌會擋到畫面，所以只偶爾出現。</param>
public partial class FriendWatch(Func<bool> available, Func<bool> playing) : CanvasLayer
{
    /// <summary>後端 20 秒沒消息就當作離線。</summary>
    private const double PollSeconds = 8, RetrySeconds = 60;
    /// <summary>單機中每隔一段時間提醒一次，邀請還有效就會再出現。</summary>
    private const double ShowSeconds = 15, RepeatSeconds = 60;
    /// <summary>對局中排在八人氣運榜的底下。</summary>
    private const int BelowBoard = 340;
    private readonly CancellationTokenSource _closed = new();
    private readonly Label _text = Ui.Text("", 24, Palette.Paper);
    private readonly BoxContainer _box = new();
    private PanelContainer _card = null!;
    private Button _join = null!;
    private HBoxContainer _choices = null!;
    private BackendClient? _backend;
    private (string Url, string Device) _account;
    /// <summary>紙牌上的人：邀請我去他的房間、想加我好友，或在大廳等人。</summary>
    private Friend? _host;
    /// <summary>已經提示過的好友申請與在等人的好友，不重複打擾；之後在「好友」頁處理。</summary>
    private readonly HashSet<string> _told = [];
    /// <summary>每位好友已經提示過的時間。</summary>
    private readonly Dictionary<string, long> _plans = [];
    /// <summary>提醒過的自己約的時間。</summary>
    private long _due;
    /// <summary>約的時間過了這麼久才看到就不提醒了。</summary>
    private const long LateSeconds = 10 * 60;
    /// <summary>上次看到的自己約的時間；還沒看過是 null。</summary>
    private long? _mine;
    /// <summary>按過「略過」的邀請，同一個人叫去同一間房就不再提醒，直到那個邀請失效。</summary>
    private readonly HashSet<(string Id, string Room)> _skipped = [];
    /// <summary>每位好友最後一次在線上是什麼時候；隔了一陣子才再出現的人才值得提示。</summary>
    private readonly Dictionary<string, ulong> _seen = [];
    private const ulong AwayMsec = 10 * 60 * 1000;
    /// <summary>多久看一次今日場地有沒有被好友超過。</summary>
    private const ulong CompareMsec = 3 * 60 * 1000;
    private ulong _nextCompare;
    /// <summary>問上週好友排行失敗後，什麼時候再問。</summary>
    private ulong _nextWeek;
    /// <summary>說到哪一週了，以及說過哪些好友和我約在同一個時間。</summary>
    private const string WeekPath = "user://week.cfg";
    /// <summary>送出好友邀請、還在等對方答應的人。「線上配對」頁也用同一份，才不會兩邊各說一次。</summary>
    private static readonly HashSet<string> Asked = [];
    private string _notice = "";
    private double _untilPoll, _shown;
    /// <summary>正在說的是錯過的邀請或約好的時間到了，說完之前不讓別的消息蓋掉。</summary>
    private bool _sticky;
    private bool _active, _polling, _joining, _polled, _back;

    public event Action<BackendClient, Handoff>? Joined;
    /// <summary>紙牌貼著上緣時底部的位置；沒有顯示則為 0。</summary>
    public static float Bottom { get; private set; }
    /// <summary>現在畫面正顯示可以按加入／同意的邀請卡片，手把 Back 須讓給邀請卡片。</summary>
    public static bool Offering { get; private set; }
    /// <summary>現在有幾個人在找對手，或在開放的房間裡等人；不知道時是 0。</summary>
    public static int Waiting { get; private set; }
    /// <summary>已經說過有人在等。</summary>
    private bool _crowd;
    /// <summary>紙牌上的邀請是幾點收到的。</summary>
    private DateTime _asked;
    /// <summary>人不在電腦前時錯過了邀請，這句話留到有人碰滑鼠或按鍵才開始倒數。</summary>
    private bool _held;
    /// <summary>有新的邀請或好友申請。</summary>
    public event Action? Called;

    public FriendWatch() : this(() => false, () => false) { }

    public override void _Ready()
    {
        // 蓋過對局畫面，但在換畫面的墨幕底下
        Layer = 50;
        _join = Ui.Dress(Ui.Button("加入", Join), Ui.Look.Main);
        _join.AddThemeFontSizeOverride("font_size", 24);
        // 不搶選單的焦點，鍵盤和手把用專用的鍵
        _join.FocusMode = Control.FocusModeEnum.None;
        _join.CustomMinimumSize = new(150, 0);
        Button skip = Ui.Dress(Ui.Button("略過", Skip), Ui.Look.Quiet);
        skip.AddThemeFontSizeOverride("font_size", 24);
        skip.FocusMode = Control.FocusModeEnum.None;
        skip.CustomMinimumSize = new(90, 0);
        _choices = Ui.Row(_join, skip);
        _text.HorizontalAlignment = HorizontalAlignment.Center;
        _box.AddThemeConstantOverride("separation", 12);
        _box.AddChild(_text);
        _box.AddChild(_choices);
        // 深色底才不會和選單的紙牌混在一起
        _card = Ui.Plate(_box, "plate_dark", 14);
        _card.Visible = false;
        AddChild(_card);
    }

    public override void _ExitTree()
    {
        Offering = false;
        _closed.Cancel();
    }

    public override void _Process(double delta)
    {
        bool active = available();
        if (active != _active)
        {
            _active = active;
            // 剛離開「線上配對」時帳號可能換過，重新讀；自己約的時間也要重新認，否則換帳號會被當成自己剛改過時間
            (_host, _notice, _untilPoll, _held, _mine) = (null, "", 0, false, null);
            // 剛從房間或「線上配對」頁回來，那時就在等的好友已經看過了
            _back = active && _polled;
        }
        if (_held) _shown = 0; else _shown += delta;
        _card.Visible = _active && (_notice != "" ? _shown < ShowSeconds : _host switch
        {
            null => false,
            { Room: "" } => !playing() && _shown < ShowSeconds,
            _ => !playing() || _shown % RepeatSeconds < ShowSeconds,
        });
        Bottom = 0;
        if (_card.Visible) Fill();
        Offering = _card.Visible && _choices.Visible;
        if (!_active || _polling || _joining || (_untilPoll -= delta) > 0) return;
        _untilPoll = PollSeconds;
        Poll();
    }

    private void Fill()
    {
        // 選單中貼著上緣；對局中折成窄的直排靠右，不蓋住站在場邊的自己，中間也留給畫面與大字
        bool side = playing();
        _text.Text = _notice != "" ? _notice : _joining ? "處理中……" : _host!.State == "asking" ? $"{_host.Name} 想加你好友" : _host.Room == "" ? $"{_host.Name} 在大廳等人" : $"{_host.Name} 邀請你{(side ? "\n" : "")}到房號 {_host.Room}";
        _choices.Visible = _notice == "" && !_joining;
        string yes = _host?.State == "asking" ? "答應" : "加入";
        _join.Text = PlayerInput.JoinKeyName is { } key ? $"{yes}（{key}）" : yes;
        _box.Vertical = side;
        Vector2 size = _card.GetCombinedMinimumSize();
        _card.Size = size;
        float wide = _card.GetViewportRect().Size.X;
        // 主頁左邊是標題，靠右才不會蓋住
        // 觸控時右下是操作鈕，改放在狀態牌底下
        _card.Position = side ? PlayerInput.UsingTouch ? new(16 + Handheld.SafeSides(GetViewport()).Left, 182) : new(wide - size.X - 12, BelowBoard) : new(Showcase.OnScreen ? wide - size.X - 20 : (wide - size.X) / 2, 8);
        if (!side) Bottom = _card.Position.Y + size.Y;
    }

    /// <summary>和上一份名單比，有人答應了你的好友邀請就回傳要說的話；這次開遊戲之前就答應的不提。</summary>
    internal static string? Accepted(Friend[] friends)
    {
        string[] names = [.. friends.Where(f => f.State == "friend" && Asked.Contains(f.Id)).Select(f => f.Name)];
        Asked.Clear();
        Asked.UnionWith(friends.Where(f => f.State == "asked").Select(f => f.Id));
        return names.Length == 0 ? null : $"{string.Join("、", names.Take(3))}{(names.Length > 3 ? $" 等 {names.Length} 人" : "")} 答應了你的好友邀請";
    }

    /// <summary>上次送出的單機成績。連線打的絕活與稱號、別台裝置同步過來的也會變，所以每次都比一下，變了才送。</summary>
    private SoloMarks? _soloSent;

    private async void Poll()
    {
        _polling = true;
        try
        {
            if (!await SignedIn()) { (_untilPoll, Waiting) = (double.MaxValue, 0); return; }
            SoloMarks? solo = playing() ? null : SoloRecords.Marks();
            if (solo == _soloSent) solo = null;
            FriendList list = await _backend!.Friends(cancel: _closed.Token, solo: solo);
            if (solo != null) _soloSent = solo;
            Friend[] friends = list.Friends;
            // 自己剛離開的房間還會列著幾秒，不要算進去
            Waiting = list.Searching + (list.Open ?? []).Where(r => r.Waiting && !(r.Players == 1 && r.Name == _backend?.Profile?.Name)).Sum(r => r.Players);
            // 等的人走光、或主選單的按鈕上已經寫著，都要每次更新就記下，不能等到後面才記：前面常有別的消息先說完就停了
            if (Waiting == 0) _crowd = false;
            else if (Showcase.OnScreen) _crowd = true;
            if (!playing()) Elsewhere.Sync(_backend, _closed.Token);
            Friend[] hosts = [.. friends.Where(f => f.Room != "")];
            if (!_active || _joining) return;
            _polled = true;
            // 自己剛改過時間的話，那時就看得到誰約在同一個時間，不必再說
            if (_mine is { } before && before != list.Plan) Joining(friends, list.Plan);
            _mine = list.Plan;
            _skipped.IntersectWith(hosts.Select(f => (f.Id, f.Room)));
            Friend? host = hosts.FirstOrDefault(f => !_skipped.Contains((f.Id, f.Room)));
            // 三分鐘內都沒有回應，多半是人剛好不在，回來時要知道誰找過
            if (host == null && !playing() && _host is { Room: not "" } missed)
            {
                (_notice, _shown, _held, _sticky) = ($"{missed.Name} {_asked:HH:mm} 邀請過你", 0, true, true);
                // 對方還在大廳等的話，接著再問一次要不要加入
                _told.Remove(missed.Id);
            }
            // 人回來之前先不說別的
            if (host == null && !playing() && !_held)
            {
                // 在大廳等人的好友，離開房間前只說一次，連打好幾局不會每局都來問
                if (_back) _told.UnionWith(friends.Where(f => f.Waiting).Select(f => f.Id));
                _back = false;
                _told.ExceptWith(friends.Where(f => f.State == "friend" && f.Place != "game").Select(f => f.Id));
                host = friends.OrderBy(f => f.State != "asking").FirstOrDefault(f => (f.State == "asking" || f.Waiting && f.Open) && (f.Id == _host?.Id && _shown < ShowSeconds || !_told.Contains(f.Id)));
                if (host != null) _told.Add(host.Id);
            }
            if (host != null && (host.Id, host.Room) != (_host?.Id, _host?.Room)) { (_shown, _notice, _held, _asked) = (0, "", false, DateTime.Now); Called?.Invoke(); }
            _host = host;
            Friend[] online = [.. friends.Where(f => f.State == "friend" && f.Place != "offline")];
            // 自己約的時間到了，打單機打到忘記時也要提醒；有邀請要處理時就不必說了
            long clock = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            // 時間早就過了才看到（在房裡和朋友打了一陣子才回選單、或重開遊戲），多半已經碰過面，不必再提醒
            if (list.Plan > 0 && list.Plan <= clock - LateSeconds) _due = list.Plan;
            if (host == null && !_held && list.Plan > 0 && list.Plan <= clock && list.Plan != _due)
            {
                _due = list.Plan;
                // 這些人已經一起說了，下一次更新別再當成剛上線又說一次
                ulong seen = Time.GetTicksMsec();
                foreach (Friend f in online) _seen[f.Id] = seen;
                string[] here = [.. online.Select(f => f.Name)];
                string who = here.Length switch { 0 => "好友還沒上線", <= 2 => $"{string.Join("、", here)} 在線上", _ => $"{here.Length} 位好友在線上" };
                (_notice, _shown, _held, _sticky) = ($"你約的 {BackendMenu.PlanText(list.Plan)} 到了{(playing() ? "\n" : "，")}{who}", 0, !playing(), true);
                Called?.Invoke();
                return;
            }
            // 打單機時先不記，回到選單才提示
            if (playing()) return;
            ulong now = Time.GetTicksMsec();
            string[] back = [.. online.Where(f => !_seen.TryGetValue(f.Id, out ulong last) || now - last > AwayMsec).Select(f => f.Name)];
            // 人不在時也要記著誰一直在線上，回來時才不會把他們都當成剛上線
            if (_held) foreach (Friend f in online) _seen[f.Id] = now;
            // 有邀請或申請要處理時，那個比較重要
            if (host != null || _held) return;
            foreach (Friend f in online) _seen[f.Id] = now;
            // 錯過的邀請和約好的時間要讓人看完，回來一動滑鼠就被別的消息蓋掉就白說了
            if (_sticky && _notice != "" && _shown < ShowSeconds) return;
            _sticky = false;
            // 剛答應的人多半也剛上線，只說這件事就好
            if (Accepted(friends) is { } accepted) { (_notice, _shown) = (accepted, 0); return; }
            // 先說改名，接著看到新名字上線才知道是誰
            if (KnownNames.Renamed(friends) is { } renamed) { (_notice, _shown) = (renamed, 0); return; }
            if (back.Length > 0) { (_notice, _shown) = (back.Length <= 3 ? $"{string.Join("、", back)} 在線上" : $"{string.Join("、", back[..3])} 等 {back.Length} 位好友在線上", 0); return; }
            if (_notice != "" && _shown < ShowSeconds) return;
            if (Joining(friends, list.Plan) is { } joining) { (_notice, _shown) = (joining, 0); return; }
            // 同一個時間只說一次，改了時間才再說。約在好幾天後的到前一天才說，才不會每次開遊戲都說。
            // 人在線上卻約幾個小時後，說的是下一次
            long unix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            // 已經過了的時間，或約了之後已經來過，就不再說「會來」
            if (friends.FirstOrDefault(f => f.Plan > (f.Place == "offline" ? unix : unix + 2 * 3600) && f.Plan < unix + 86400 && BackendMenu.Coming(f) && _plans.GetValueOrDefault(f.Id) != f.Plan) is { } coming)
            {
                _plans[coming.Id] = coming.Plan;
                (_notice, _shown) = ($"{coming.Name} {BackendMenu.PlanText(coming.Plan)} 會來", 0);
                return;
            }
            // 主選單的按鈕上已經寫著，在單機頁或剛打完單機時才說；等的人走光了再有人來才會再說
            if (Waiting > 0 && !Showcase.OnScreen && !_crowd)
            {
                _crowd = true;
                (_notice, _shown) = ($"線上有 {Waiting} 人在等，回主選單就能一起打", 0);
                return;
            }
            if ((friends.Any(f => f.State == "friend") ? await LastWeek() : null) is { } week) { if (_host == null) (_notice, _shown) = (week, 0); return; }
            if (await Overtaken() is { } passed && _host == null) (_notice, _shown) = (passed, 0);
        }
        // 在背後做的事，失敗不打擾玩家，晚點再試
        catch (Exception e) when (e is BackendException or OperationCanceledException) { (_backend, _untilPoll, Waiting) = (null, RetrySeconds, 0); }
        finally { _polling = false; }
    }

    /// <summary>
    /// 有好友也約了我約的時間，約的人才知道有人會來。還有好幾天也說，但說過的記在檔案裡，不會每次開遊戲都說。
    /// </summary>
    private string? Joining(Friend[] friends, long plan)
    {
        if (plan <= DateTimeOffset.UtcNow.ToUnixTimeSeconds()) return null;
        Friend[] same = [.. friends.Where(f => f.State == "friend" && f.Plan == plan)];
        if (same.Length == 0) return null;
        var file = new ConfigFile();
        file.Load(WeekPath);
        Friend[] fresh = [.. same.Where(f => file.GetValue("joining", f.Id, 0).AsInt64() != plan)];
        if (fresh.Length == 0) return null;
        foreach (Friend f in fresh)
        {
            _plans[f.Id] = plan;
            file.SetValue("joining", f.Id, plan);
        }
        file.Store(WeekPath);
        string who = fresh.Length <= 2 ? string.Join("、", fresh.Select(f => f.Name)) : $"{fresh[0].Name} 等 {fresh.Length} 位好友";
        return $"{who} {BackendMenu.PlanText(plan)} 也會來";
    }

    /// <returns>false 表示沒有可用的線上帳號，不必再試。</returns>
    private async Task<bool> SignedIn()
    {
        AccountFile file = AccountFile.Load();
        if (file.Unconfigured) return false;
        if (_backend != null && _account == (file.Url, file.DeviceId)) return true;
        var backend = new BackendClient(file.Url);
        // 版本不同進不了房，就不要讓好友以為邀得到
        if (!await backend.Resume(file.DeviceId, _closed.Token) || backend.Profile!.Outdated) return false;
        (_backend, _account) = (backend, (file.Url, file.DeviceId));
        return true;
    }

    /// <summary>
    /// 今日場地上自己與好友的最高氣運，順便送出自己的。每次都送最高的，之前沒連上也會補到。
    /// 沒有線上帳號、連不上或沒有好友打過時是空的。
    /// </summary>
    /// <param name="place">哪一天的今日場地，見 <see cref="SoloRecords.Today"/>。</param>
    public async Task<DailyScore[]> Daily(string place, ArenaMap map, int seconds, BotLevel level)
    {
        try
        {
            if (!await SignedIn()) return [];
            // 遊戲版本不同時，同一天可能排出不同的場地，不能放在一起比
            uint shape = 2166136261;
            foreach (char c in string.Concat(map.Rows)) shape = (shape ^ c) * 16777619;
            string key = $"{shape:x8}_{seconds}_{(int)level}";
            int best = SoloRecords.BestOf(place, seconds, level);
            DailyScore[] scores = await _backend!.Daily(place[^8..], key, best, _closed.Token);
            // 玩家現在就看得到誰贏過自己，之後只說新超過的人
            if (scores.FirstOrDefault(s => s.Me) is { } me) SoloRecords.Compared = (place, key, me.Luck, Ahead(scores, me.Luck));
            return scores.All(s => s.Me) ? [] : scores;
        }
        // 只是附帶的資訊，後端還沒更新或連不上就不顯示
        catch (Exception e) when (e is BackendException or OperationCanceledException) { return []; }
    }

    private static string[] Ahead(DailyScore[] scores, int luck) => [.. scores.Where(s => !s.Me && s.Luck > luck).Select(s => s.Name)];

    /// <summary>停在選單時偶爾看一下，有好友在今日場地超過自己就回傳要說的話。</summary>
    private async Task<string?> Overtaken()
    {
        if (SoloRecords.Compared is not { } last || last.Place != SoloRecords.Today || Time.GetTicksMsec() < _nextCompare) return null;
        _nextCompare = Time.GetTicksMsec() + CompareMsec;
        DailyScore[] scores;
        // 後端還沒更新時不能影響好友名單
        try { scores = await _backend!.Daily(last.Place[^8..], last.Key, last.Luck, _closed.Token); }
        catch (BackendException) { return null; }
        // 等回覆時剛好打完一局，那邊已經比過了
        if (playing() || SoloRecords.Compared is not { } now || (now.Place, now.Key, now.Luck) != (last.Place, last.Key, last.Luck)) return null;
        string[] ahead = Ahead(scores, last.Luck);
        DailyScore? passed = scores.FirstOrDefault(s => !s.Me && s.Luck > last.Luck && !last.Ahead.Contains(s.Name));
        if (passed == null) return null;
        SoloRecords.Compared = last with { Ahead = ahead };
        return $"{passed.Name} 在今日場地拿到 {passed.Luck} 氣運，超過你的 {last.Luck}";
    }

    /// <summary>換週之後說一次上週好友中誰奪運最多；沒有人奪運過就不說。</summary>
    private async Task<string?> LastWeek()
    {
        // 和後端一樣，台灣時間星期一零點換週；1970 年的第一個星期一是 1 月 5 日
        long week = (DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 8 * 3600 - 4 * 86400) / (7 * 86400);
        var file = new ConfigFile();
        file.Load(WeekPath);
        if (file.GetValue("week", "told", 0).AsInt64() >= week || Time.GetTicksMsec() < _nextWeek) return null;
        Champions? last;
        try { last = (await _backend!.Leaderboard("week_wins", true, _closed.Token)).Last; }
        // 伺服器出問題時別每次更新都問，隔一陣子再試
        catch (BackendException) { _nextWeek = Time.GetTicksMsec() + CompareMsec; return null; }
        // 等回覆時開打了、去了線上配對、進了房間或有人邀請，這張卡出不來；下次再說，這週還沒算說過
        if (playing() || !_active || _host != null) return null;
        file.SetValue("week", "told", week);
        file.Store(WeekPath);
        return last == null ? null : Told(last);
    }

    private static string Told(Champions last)
    {
        bool mine = last.Own?.Score == last.Score;
        if (mine) return last.Names.Length == 1 ? $"上週你奪運 {last.Score} 次，好友中最多" : $"上週你奪運 {last.Score} 次，和好友並列最多";
        // 只寫一個名字，才不會蓋到標題
        string who = last.Names.Length == 1 ? last.Names[0] : $"{last.Names[0]} 等 {last.Names.Length} 人";
        return $"上週好友中 {who} 奪運最多，{last.Score} 次{(last.Own is { } own ? $"；你 {own.Score} 次" : "")}";
    }

    private async void Join()
    {
        if (_joining || _host is not { } host || _backend is not { } backend) return;
        _joining = true;
        try
        {
            if (host.State == "asking")
            {
                await backend.AcceptFriend(host.Id, _closed.Token);
                (_notice, _shown) = ($"和 {host.Name} 成為好友", 0);
                return;
            }
            Handoff found = host.Room == "" ? await backend.JoinFriend(host.Id, _closed.Token) : await backend.AcceptInvite(host.Id, _closed.Token);
            // 等回覆時玩家可能自己進了別的房間
            if (_active) Joined?.Invoke(backend, found);
        }
        catch (OperationCanceledException) { }
        catch (BackendException e) { (_notice, _shown) = (e.Message, 0); }
        finally { (_joining, _host) = (false, null); }
    }

    private void Skip()
    {
        if (_joining || _host is not { } host) return;
        _skipped.Add((host.Id, host.Room));
        if (host.Room != "") Decline(host.Id);
        _host = null;
        // 還有別人的邀請就馬上接著顯示
        _untilPoll = 0;
    }

    /// <summary>告訴邀請的人不用等。沒送到也沒關係，邀請三分鐘後就過期。</summary>
    private async void Decline(string from)
    {
        try { await _backend!.SkipInvite(from, _closed.Token); }
        catch (Exception e) when (e is BackendException or OperationCanceledException) { }
    }

    public override void _Input(InputEvent e) => _held = false;

    public override void _UnhandledInput(InputEvent e)
    {
        if (!_card.Visible || !_choices.Visible || !PlayerInput.IsJoin(e)) return;
        GetViewport().SetInputAsHandled();
        Join();
    }
}
