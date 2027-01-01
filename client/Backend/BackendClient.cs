using System.Net.Http;
using System.Text.Json;
using Luckfall.Shared;
using Nakama;

namespace Luckfall.Client;

public sealed record PlayerStats(int Matches, int Wins, int BestLuck);
/// <param name="Ranked">至少兩名沒有掛機的真人才列入戰績。</param>
/// <param name="Team">分隊時自己在哪一隊；這一項推出前的對局沒有。</param>
/// <param name="Side">哪一隊贏，平手是 <see cref="Teams.None"/>。</param>
/// <param name="Carried">中途離開或掛機、由電腦代打的；名次不算奪運。</param>
public sealed record PastMatch(string MatchId, long Time, int Map, int Rank, int Players, int Luck, int Profession, bool Ranked, int Team = Teams.None, int Side = Teams.None, bool Carried = false);
/// <param name="More">還有更早的。</param>
public sealed record PastPage(PastMatch[] Matches, bool More);
/// <param name="Name">空白表示帳號已經刪除。</param>
/// <param name="Left">中途離開，由電腦代打到完。</param>
public sealed record PastPlayer(string Name, int Profession, int Luck, int Rank, int Hits, int Taken, bool Bot, bool Left, bool Me, bool Idle = false, int Team = Teams.None, bool Mate = false);

/// <param name="Why">不列入戰績的原因；真人太少時沒有，舊的對局也沒有。</param>
public sealed record PastDetail(PastPlayer[] Players, string[]? Why = null);
/// <summary>某個職業列入戰績的場數與奪運次數。</summary>
public sealed record JobStats(int Profession, int Matches, int Wins);

/// <summary>一張場地的戰績。</summary>
/// <param name="Beaten">名次在我後面的人數，各場相加。</param>
/// <param name="Rivals">對手人數，各場相加。</param>
public sealed record MapStats(int Map, int Matches, int Wins, int Beaten, int Rivals);
/// <param name="Jobs">只有打過的職業；後端還沒更新時沒有這一欄。</param>
/// <param name="Outdated">線上的遊戲伺服器都是別的版本，進不了場。</param>
/// <param name="Server">架設的人取的名字與公告；後端還沒更新時沒有。</param>
/// <param name="Others">那台現在有幾個別人在線上。</param>
/// <param name="ServerVersion">開著的遊戲伺服器最新是哪個連線版本，都沒開或後端還沒更新時是 0。</param>
public sealed record Profile(string Name, string Email, PlayerStats Stats, PastMatch[] History, JobStats[]? Jobs = null, bool Outdated = false, ServerCard? Server = null, int Others = 0, int ServerVersion = 0, int Devices = 1)
{
    /// <summary>進不了場時是哪一邊比較舊，平常是空白。1.0.9 以前的後端不說版本，那就是它比較舊。</summary>
    public string Mismatch => !Outdated ? "" : ServerVersion > Wire.Version ? "你的遊戲比這台伺服器舊。回主選單會自動更新，也可以到 Releases 下載最新版" : "這台伺服器還沒換到你這一版，現在進不了場。請架設的人更新，或先換別台";
}
/// <summary>架設的人寫給玩家看的，沒寫就是空白。</summary>
/// <param name="Page">用瀏覽器打開這台的網址有下載連結與連線步驟。</param>
/// <param name="Discord">有人約時間、找對手時，這台會到架設的人的 Discord 頻道說一聲。</param>
public sealed record ServerCard(string Name, string Notice, bool Page = false, bool Discord = false)
{
    /// <summary>伺服器可能是任何人架的，內容不能照單全收。</summary>
    public ServerCard Clean() => new(Wire.CleanText(Name, 12), Wire.CleanText(Notice, 40), Page, Discord);
}
/// <param name="Profession">打最多場的職業；舊版後端或很久以前的戰績沒有。</param>
public sealed record BoardRow(int Rank, string Name, int Score, bool Me, int? Profession = null);
/// <param name="Last">上週榜首，只有本週奪運榜才有。</param>
public sealed record Board(BoardRow[] Records, BoardRow? Own, Champions? Last = null);
/// <summary>同分的人並列。</summary>
/// <param name="Own">自己上週的名次，沒有奪運過或後端較舊時是 null。</param>
public sealed record Champions(string[] Names, int Score, LastWeek? Own = null);
/// <param name="Rank">20 名以外是 0。</param>
public sealed record LastWeek(int Rank, int Score);
/// <param name="State">friend 互為好友、asked 我送出還沒答應、asking 對方送來的。</param>
/// <param name="Place">menu 在選單或打單機，可以邀請、game 對局中、offline 離線；還不是好友時空白。</param>
/// <param name="Room">對方邀請我去的房號，沒有就空白。</param>
/// <param name="Open">對方在房間裡而且還有空位，可以直接加入。</param>
/// <param name="Seen">離線的好友最後一次在選單或大廳的時間（Unix 秒，誤差約五分鐘）；0 表示不知道。</param>
/// <param name="Reply">我邀請他之後的回應：waiting 還沒回、skipped 這次不來；沒有邀請就空白。</param>
/// <param name="Waiting">房間還沒開打，正在大廳等人。</param>
/// <param name="Left">對局大約還有幾秒打完；0 表示不知道或沒有在打。</param>
/// <param name="Plan">他說幾點會來（Unix 秒），沒約是 0。</param>
public sealed record Friend(string Id, string Name, string State, string Place, string Room, bool Open, long Seen = 0, string Reply = "", bool Waiting = false, int Left = 0, long Plan = 0);
/// <summary>和好友同場的一局，兩人各是第幾名。</summary>
/// <param name="MatchId">舊版後端沒有，就點不開那一場。</param>
public sealed record Versus(long Time, int Map, int Mine, int His, string? MatchId = null, int Players = 0);
/// <summary>好友的總戰績與各職業戰績。</summary>
/// <param name="Recent">最近幾次同場，新的在前；舊版後端沒有這項。</param>
/// <param name="Together">舊版後端沒有這項。</param>
/// <param name="Solo">舊版後端或他還沒更新時沒有這項。</param>
public sealed record FriendProfile(PlayerStats Stats, JobStats[] Jobs, Versus[]? Recent = null, Together? Together = null, SoloMarks? Solo = null);

/// <summary>單機的成績：闖關最多過幾關、得過幾種稱號、學會幾張場地的絕活。只給好友看。</summary>
public sealed record SoloMarks(int Trail, int Titles, int Feats);

/// <summary>一起打完的局數，不列入戰績的也算；其中同隊幾局、贏幾局。</summary>
public sealed record Together(int Matches, int Allied, int Won);
/// <summary>和一位好友同場的場數，以及我名次在前的場數。</summary>
/// <param name="Matches">列入戰績的同場；只玩過分隊或特別玩法時是 0。</param>
/// <param name="Played">連同不列入戰績的；舊版後端沒有。</param>
public sealed record FriendRecord(string Id, int Matches, int Ahead, int Played = 0);

/// <param name="Online">現在總共幾人在線上，含自己；後端還沒更新時是 0。</param>
/// <param name="Playing">現在直接進場會遇到幾個真人；0 表示只有電腦。</param>
/// <param name="Searching">除了自己，現在有幾人正在找對手。</param>
/// <param name="Rooms">none 是沒有遊戲主機在線上，full 是房間都開滿了，平常是空白。</param>
/// <param name="Plan">我告訴好友幾點會來（Unix 秒），沒約是 0。</param>
/// <param name="Open">房主開放路人加入的房間；後端還沒更新時是 null。</param>
public sealed record FriendList(string Code, Friend[] Friends, int Online = 0, int Playing = 0, int Searching = 0, string Rooms = "", long Plan = 0, OpenRoom[]? Open = null);
/// <param name="Name">房裡的其中一人。</param>
/// <param name="Waiting">還在大廳等人；否則是對局中，進去接手一名電腦。</param>
/// <param name="Left">這一局大約還剩幾秒。</param>
public sealed record OpenRoom(string Server, string Room, string Name, int Players, bool Waiting, int Left = 0);
/// <summary>好友或自己在今日場地拿過的最高氣運。</summary>
public sealed record DailyScore(string Name, int Luck, bool Me);
/// <summary>送出好友邀請的結果。</summary>
/// <param name="State">asked 等對方答應；friend 是對方早就邀過我，已經成為好友。</param>
public sealed record Asked(string Name, string State = "asked")
{
    public string Text => State == "friend" ? $"和 {Name} 成為好友" : $"已邀請 {Name} 當好友，等對方答應";
}
/// <summary>最近同場過的真人。</summary>
public sealed record Acquaintance(string Id, string Name);
/// <summary>配對結果：要連到哪台遊戲伺服器、哪個房間、入場票證，以及那台伺服器的憑證。</summary>
public sealed record Handoff(string Host, int Port, string Room, string Ticket, string Cert);

/// <summary>可以直接顯示給玩家的後端錯誤。</summary>
public sealed class BackendException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// 遊戲與 Nakama 之間唯一的接點，不依賴 Godot。裝置編號等同登入憑證，由呼叫端保存。
/// 所有方法失敗時都丟 <see cref="BackendException"/>；被取消時丟 <see cref="OperationCanceledException"/>。
/// </summary>
public sealed class BackendClient
{
    /// <summary>內建的公開識別，要和後端的 NAKAMA_SERVER_KEY 相同。</summary>
    public const string ServerKey = "luckfall";
    private const int MatchedCode = 100, NoServerCode = 101;
    public const string WrongVersion = "遊戲版本和線上伺服器不同。回主選單會自動更新；已是最新版就要等伺服器換版";
    private const string Expired = "登入已經失效，請返回主選單再進來一次";
    private const string Banned = "這個帳號已被伺服器的管理者停用";
    /// <summary>也可能是遊戲太舊，而官方伺服器沒有人可以「請架設的人」，所以不說是哪一邊舊。</summary>
    private const string NoFeature = "伺服器和遊戲的版本不同，沒有這個功能。遊戲已經是最新版的話，要等伺服器換版";
    private const string NoServer = "目前沒有可用的遊戲伺服器";
    private readonly Nakama.Client _client;
    private ISession? _session;
    private string? _device;

    public Profile? Profile { get; private set; }
    public ServerCard Server => (Profile?.Server ?? new("", "")).Clean();
    public string Url { get; }
    /// <summary>說明頁的網址，可以附在給朋友的邀請裡；這台沒有就是空白。</summary>
    public string PageUrl => Server.Page && Url.StartsWith("https://") ? Url : "";

    public BackendClient(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) || uri.Scheme is not ("http" or "https")) throw new BackendException("後端位址要像 http://127.0.0.1:7350");
        Url = url;
        _client = new(uri.Scheme, uri.Host, uri.Port, ServerKey) { Timeout = 8, GlobalRetryConfiguration = new(300, 1) };
    }

    /// <summary>剛才的登入建立了新帳號。</summary>
    public bool Created { get; private set; }

    /// <summary>用裝置編號登入，第一次會建立帳號並取好名字。</summary>
    public Task SignIn(string deviceId, string firstName, CancellationToken cancel = default) => Guard(async () =>
    {
        _session = await _client.AuthenticateDeviceAsync(deviceId, canceller: cancel);
        (_device, Created) = (deviceId, _session.Created);
        await Load(cancel);
        if (Profile!.Name == "") await Rename(firstName, cancel);
    });

    /// <summary>只登入已經存在的帳號，不會建立新的。</summary>
    /// <returns>false 表示這個裝置還沒有帳號。</returns>
    public Task<bool> Resume(string deviceId, CancellationToken cancel = default) => Guard(async () =>
    {
        try { _session = await _client.AuthenticateDeviceAsync(deviceId, create: false, canceller: cancel); }
        catch (ApiResponseException e) when (e.StatusCode == 404) { return false; }
        _device = deviceId;
        await Load(cancel);
        return true;
    });

    /// <summary>現在的遊戲伺服器收不收這個版本的連線格式。</summary>
    public Task<bool> Accepts(int version, CancellationToken cancel = default) => Guard(async () => !(await Call<Profile>("profile", new { version }, cancel)).Outdated);

    /// <summary>來回一趟要幾毫秒。問三次取最短的，連線剛建立或剛好塞車的那次才不算數。
    /// 離開主執行緒量，否則回覆要等到下一幀才處理，會多算十幾毫秒。</summary>
    public Task<int> Ping(CancellationToken cancel = default) => Guard(() => Task.Run(async () =>
    {
        double best = double.MaxValue;
        for (int i = 0; i < 3; i++)
        {
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            await Call<Profile>("profile", new { version = Wire.Version }, cancel);
            best = Math.Min(best, System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
        return (int)Math.Round(best);
    }, cancel));

    public Task Refresh(CancellationToken cancel = default) => Guard(() => Load(cancel));

    /// <summary>剛打完的對局送到後端後的戰績；還沒送到就等一下再讀。</summary>
    /// <param name="last">打之前最近一場的編號，沒打過是 null。</param>
    /// <returns>等不到時為 null。</returns>
    public Task<PastMatch?> LatestMatch(string? last, CancellationToken cancel = default) => Guard(async () =>
    {
        for (int i = 0; i < 5; i++)
        {
            await Task.Delay(TimeSpan.FromSeconds(1 + i), cancel);
            await Load(cancel);
            if (Profile!.History.FirstOrDefault() is { } latest && latest.MatchId != last) return latest;
        }
        return null;
    });

    private async Task Load(CancellationToken cancel) => Profile = await Call<Profile>("profile", new { version = Wire.Version }, cancel);

    public Task Rename(string name, CancellationToken cancel = default) => Guard(async () =>
    {
        var saved = await Call<Dictionary<string, string>>("rename", new { name }, cancel);
        Profile = Profile! with { Name = saved["name"] };
    });

    /// <summary>綁定信箱，之後可在別台電腦用信箱登入同一個帳號。</summary>
    public Task LinkEmail(string email, string password, CancellationToken cancel = default) => Guard(async () =>
    {
        await _client.LinkEmailAsync(_session!, email, password, canceller: cancel);
        Profile = Profile! with { Email = email };
    });

    /// <summary>不需要舊密碼：這台電腦已經登入。</summary>
    public Task ChangePassword(string password, CancellationToken cancel = default) =>
        Guard(() => Call<Dictionary<string, string>>("change_password", new { password }, cancel));

    /// <summary>永久刪除帳號與戰績。之後同一個裝置編號再登入會是全新的帳號。</summary>
    public Task DeleteAccount(CancellationToken cancel = default) => Guard(async () =>
    {
        await Call<Dictionary<string, string>>("delete_account", new { }, cancel);
        (_session, _device, Profile) = (null, null, null);
    });

    /// <summary>改用信箱帳號，並把新的裝置編號綁上去，下次開啟就會自動登入。</summary>
    public Task SwitchToEmail(string email, string password, string newDeviceId, CancellationToken cancel = default) => Guard(async () =>
    {
        ISession session = await _client.AuthenticateEmailAsync(email, password, create: false, canceller: cancel);
        await _client.LinkDeviceAsync(session, newDeviceId, canceller: cancel);
        (_session, _device) = (session, newDeviceId);
        await Load(cancel);
    }, denied: "帳號或密碼不對");

    /// <summary>自己的另一台裝置登入用的代碼，5 分鐘內有效，只能用一次。</summary>
    public Task<string> DeviceCode(CancellationToken cancel = default) =>
        Guard(async () => (await Call<Dictionary<string, string>>("device_code", new { }, cancel))["code"]);

    /// <summary>其他裝置都登出，只留這一台。</summary>
    public Task SignOutOthers(CancellationToken cancel = default) => Guard(async () =>
    {
        await Call<Dictionary<string, string>>("device_logout", new { device = _device }, cancel);
        // 登入憑證全部作廢了，這一台換一張新的
        _session = await _client.AuthenticateDeviceAsync(_device!, create: false, canceller: cancel);
        await Load(cancel);
    });

    /// <summary>用別台裝置上的代碼改用那個帳號，並把新的裝置編號綁上去。</summary>
    public Task SwitchToDevice(string code, string newDeviceId, CancellationToken cancel = default) => Guard(async () =>
    {
        await Call<Dictionary<string, string>>("device_login", new { code, device = newDeviceId }, cancel);
        _session = await _client.AuthenticateDeviceAsync(newDeviceId, create: false, canceller: cancel);
        _device = newDeviceId;
        await Load(cancel);
    }, notFound: "代碼不對，或已經過期。請在另一台重新產生一組");

    /// <summary>目前登入的帳號。</summary>
    public string UserId => _session?.UserId ?? "";

    /// <summary>最近對局裡的某一場，所有人的結果，依名次排好。</summary>
    public Task<PastDetail> MatchDetail(string matchId, CancellationToken cancel = default) =>
        Guard(() => Call<PastDetail>("match_detail", new { matchId }, cancel), "找不到這場對局，或後端還沒更新");

    /// <param name="friends">只和好友比，名次重新算。</param>
    public Task<Board> Leaderboard(string board, bool friends = false, CancellationToken cancel = default) =>
        Guard(() => Call<Board>("leaderboard", new { board, friends }, cancel));

    /// <summary>存下這台裝置的成績，回傳同一個帳號在別台裝置上的，以裝置代號分開。</summary>
    public Task<Dictionary<string, Dictionary<string, int>>> Progress(string device, IReadOnlyDictionary<string, int> values, CancellationToken cancel = default) =>
        Guard(async () => (await Call<Devices>("progress", new { device, values }, cancel)).Others);

    /// <summary>存下這台裝置自己畫的場地，回傳別台裝置的代碼。</summary>
    public Task<string[]> Arenas(string device, IReadOnlyList<string> codes, CancellationToken cancel = default) =>
        Guard(async () => (await Call<OtherArenas>("arenas", new { device, codes }, cancel)).Others);

    private sealed record OtherArenas(string[] Others);
    private sealed record Devices(Dictionary<string, Dictionary<string, int>> Others);

    /// <summary>好友名單與自己的代碼。定時呼叫，好友才看得到你在線上。</summary>
    /// <param name="inRoom">已經在房間裡，好友看到的是「對局中」而不是「在線上」。</param>
    /// <param name="searching">正在找對手，別人會看到有人在等。</param>
    /// <summary>告訴好友我幾點會來，null 是不約了。</summary>
    public Task Plan(DateTimeOffset? time, CancellationToken cancel = default) => Guard(() => Call<object>("plan", new { time = time?.ToUnixTimeSeconds() ?? 0 }, cancel));

    /// <param name="solo">順便送出單機的成績，好友才比得到。</param>
    public Task<FriendList> Friends(bool inRoom = false, CancellationToken cancel = default, bool searching = false, SoloMarks? solo = null) =>
        Guard(() => Call<FriendList>("friends", new { inRoom, searching, version = Wire.Version, solo }, cancel));

    /// <summary>用代碼送出好友邀請。</summary>
    public Task<Asked> AddFriend(string code, CancellationToken cancel = default) => Guard(() => Call<Asked>("friend_add", new { code }, cancel));

    /// <summary>最近十場同場過的真人，新的在前；可能已經是好友。</summary>
    /// <param name="matchId">只看這一場。</param>
    public Task<Acquaintance[]> RecentPlayers(string? matchId = null, CancellationToken cancel = default) =>
        Guard(async () => (await Call<Dictionary<string, Acquaintance[]>>("recent_players", new { matchId }, cancel))["players"]);

    /// <summary>送出自己今天的最高氣運，讀回自己與好友的，高的在前；還沒打的人不在裡面。</summary>
    /// <param name="key">場地與設定；一樣的才放在一起比。</param>
    public Task<DailyScore[]> Daily(string day, string key, int luck, CancellationToken cancel = default) =>
        Guard(async () => (await Call<Dictionary<string, DailyScore[]>>("daily", new { day, key, luck }, cancel))["scores"]);

    /// <summary>往前翻更早的對局，新的在前。</summary>
    /// <param name="skip">跳過最近幾場。</param>
    public Task<PastPage> History(int skip, CancellationToken cancel = default) => Guard(() => Call<PastPage>("history", new { skip }, cancel));

    /// <summary>自己在各張場地的戰績；沒打過的場地不在裡面。</summary>
    public Task<MapStats[]> MapStats(CancellationToken cancel = default) =>
        Guard(async () => (await Call<Dictionary<string, MapStats[]>>("map_stats", new { }, cancel))["maps"]);

    /// <summary>和好友一起打過的戰績；沒有同場過的好友不在裡面。</summary>
    public Task<FriendRecord[]> FriendRecords(CancellationToken cancel = default) =>
        Guard(async () => (await Call<Dictionary<string, FriendRecord[]>>("friend_records", new { }, cancel))["records"]);

    /// <summary>加最近同場過的人，不必知道代碼。</summary>
    public Task<Asked> AddRecent(string id, CancellationToken cancel = default) => Guard(() => Call<Asked>("friend_add", new { id }, cancel));

    public Task AcceptFriend(string id, CancellationToken cancel = default) => Guard(() => Call<Dictionary<string, string>>("friend_accept", new { id }, cancel));

    /// <summary>移除好友、收回或拒絕邀請。</summary>
    public Task<FriendProfile> FriendProfile(string id, CancellationToken cancel = default) => Guard(() => Call<FriendProfile>("friend_profile", new { id }, cancel));

    public Task RemoveFriend(string id, CancellationToken cancel = default) => Guard(() => Call<Dictionary<string, string>>("friend_remove", new { id }, cancel));

    /// <summary>請好友到這個房號，三分鐘內有效。</summary>
    /// <param name="host">已經在房裡時填那台伺服器的位址，好友才會到同一台。</param>
    public Task InviteFriend(string id, string room, string host = "", int port = 0, CancellationToken cancel = default) =>
        Guard(() => Call<Dictionary<string, string>>("friend_invite", new { id, room, host, port }, cancel));

    /// <summary>略過好友的邀請，對方會看到不用等。</summary>
    public Task SkipInvite(string from, CancellationToken cancel = default) => Guard(() => Call<Dictionary<string, string>>("friend_skip", new { id = from }, cancel));

    /// <summary>接受好友的邀請，直接進他那間房。</summary>
    public Task<Handoff> AcceptInvite(string from, CancellationToken cancel = default) => Guard(() => Call<Handoff>("play", new { from, version = Wire.Version }, cancel), "邀請已經過期，請對方再邀請一次");

    /// <summary>不用等邀請，直接去好友現在的房間。</summary>
    public Task<Handoff> JoinFriend(string id, CancellationToken cancel = default) => Guard(() => Call<Handoff>("play", new { from = id, version = Wire.Version }, cancel), "對方的房間滿了，或已經離開");

    /// <summary>進開放路人加入的房間。</summary>
    public Task<Handoff> Join(OpenRoom room, CancellationToken cancel = default) => Guard(() => Call<Handoff>("play", new { room = room.Room, server = room.Server, version = Wire.Version }, cancel), "這間房已經滿了，或不再開放");

    /// <summary>不等配對直接進場；房號空白為公開房。</summary>
    public Task<Handoff> Play(string room, CancellationToken cancel = default) => Guard(() => PlayIn(room, cancel));

    private Task<Handoff> PlayIn(string room, CancellationToken cancel) => Call<Handoff>("play", new { room, version = Wire.Version }, cancel);

    /// <summary>找其他玩家；等到 <paramref name="patience"/> 仍沒人就進公開房，由電腦補位。</summary>
    /// <param name="hurry">觸發時不再等，馬上進公開房。</param>
    public Task<Handoff> FindMatch(TimeSpan patience, CancellationToken cancel = default, CancellationToken hurry = default) => Guard(async () =>
    {
        // 停在選單時伺服器可能已經更新，先確認才不會白等
        await Load(cancel);
        if (Profile!.Outdated) throw new BackendException(Profile.Mismatch);
        var matched = new TaskCompletionSource<Handoff>(TaskCreationOptions.RunContinuationsAsynchronously);
        long until = Environment.TickCount64 + (long)patience.TotalMilliseconds;
        TimeSpan Left() => TimeSpan.FromMilliseconds(Math.Max(0, until - Environment.TickCount64));
        for (bool first = true; ; first = false)
        {
            // 連線斷了就等於退出配對，後端也不會說，要自己排回去，否則會白等到時間到
            var dropped = new TaskCompletionSource<Handoff>(TaskCreationOptions.RunContinuationsAsynchronously);
            // 預設的轉接器在關閉 IPv6 的電腦上連不出去，改用 .NET 內建的 WebSocket
            ISocket socket = Socket.From(_client, new WebSocketStdlibAdapter());
            socket.Closed += _ => dropped.TrySetException(new IOException("配對途中斷線"));
            socket.ReceivedNotification += n =>
            {
                if (n.Code == NoServerCode) matched.TrySetException(new BackendException(NoServer));
                if (n.Code != MatchedCode) return;
                try { matched.TrySetResult(Parse<Handoff>(n.Content)); }
                catch (JsonException e) { matched.TrySetException(e); }
            };
            try
            {
                await socket.ConnectAsync(_session!).WaitAsync(cancel);
                IMatchmakerTicket ticket = await socket.AddMatchmakerAsync("*", 2, 8, new() { ["version"] = $"{Wire.Version}" }).WaitAsync(cancel);
                if (await Within(Task.WhenAny(matched.Task, dropped.Task).Unwrap(), Left(), cancel, hurry) is { } found) return found;
                // 退出的同時可能剛好湊成一局，那時退出會失敗，通知隨後就到。換了網路時連線不會斷，只是沒有回應，也不能一直等
                try { await socket.RemoveMatchmakerAsync(ticket).WaitAsync(TimeSpan.FromSeconds(3), cancel); }
                catch (Exception) when (!cancel.IsCancellationRequested) // SDK 等不到回覆也是丟取消例外
                {
                    if (await Within(matched.Task, TimeSpan.FromSeconds(2), cancel) is { } late) return late;
                }
                return matched.Task.IsCompletedSuccessfully ? matched.Task.Result : await PlayIn("", cancel);
            }
            // 一開始就連不上照常說明；排過隊之後才斷線的，在時間內每秒重試
            catch (Exception e) when (e is not (BackendException or JsonException) && !cancel.IsCancellationRequested && !matched.Task.IsCompleted && (dropped.Task.IsCompleted || !first))
            {
                await Within(matched.Task, TimeSpan.FromSeconds(Math.Min(1, Left().TotalSeconds)), cancel, hurry);
                if (Left() == TimeSpan.Zero || hurry.IsCancellationRequested) return await PlayIn("", cancel);
            }
            // 中斷連線就會自動退出配對
            finally { try { await socket.CloseAsync(); } catch (Exception) { /* 已經斷線 */ } }
        }
    });

    private static async Task<Handoff?> Within(Task<Handoff> task, TimeSpan limit, CancellationToken cancel, CancellationToken hurry = default)
    {
        using var either = CancellationTokenSource.CreateLinkedTokenSource(cancel, hurry);
        try { return await task.WaitAsync(limit, either.Token); }
        catch (TimeoutException) { return null; }
        catch (OperationCanceledException) when (hurry.IsCancellationRequested && !cancel.IsCancellationRequested) { return null; }
    }

    private async Task<T> Call<T>(string rpc, object payload, CancellationToken cancel)
    {
        string body = JsonSerializer.Serialize(payload, JsonSerializerOptions.Web);
        try { return Parse<T>((await _client.RpcAsync(_session!, rpc, body, canceller: cancel)).Payload); }
        // 伺服器換過密鑰，或還原了備份：用同一個裝置編號重新登入，玩家不必離開再進來
        catch (ApiResponseException e) when (e.StatusCode == 401 && _device != null)
        {
            // 還原的備份比帳號還舊時會找不到，重新進來才會建立新的
            try { _session = await _client.AuthenticateDeviceAsync(_device, create: false, canceller: cancel); }
            catch (ApiResponseException none) when (none.StatusCode == 404) { throw new BackendException(Expired, none); }
            return Parse<T>((await _client.RpcAsync(_session, rpc, body, canceller: cancel)).Payload);
        }
    }

    private static T Parse<T>(string json) => JsonSerializer.Deserialize<T>(json, JsonSerializerOptions.Web) ?? throw new JsonException("空的回覆");

    private static Task Guard(Func<Task> action, string notFound = "找不到這個帳號", string denied = Expired) => Guard(async () => { await action(); return true; }, notFound, denied);

    private static async Task<T> Guard<T>(Func<Task<T>> action, string notFound = "找不到這個帳號", string denied = Expired)
    {
        try { return await action(); }
        catch (ApiResponseException e)
        {
            // HTTP 5xx 時 SDK 不解析內容，GrpcStatusCode 一律是 -1，只能看 HTTP 狀態
            throw new BackendException(e.StatusCode == 501 ? WrongVersion : e.StatusCode == 503 ? NoServer : e.Message.Contains("banned") ? Banned : e.Message.Contains("RPC function not found") ? NoFeature : e.GrpcStatusCode switch
            {
                3 => "格式不正確。密碼至少要 8 個字",
                5 => notFound,
                8 => "嘗試太多次，請稍後再試",
                9 => "其中一方的好友已經滿 50 人",
                7 => "對方最近拒絕過，或已經不是好友",
                10 => "對方這次不來，晚點再邀請",
                6 => "這個信箱已經被別的帳號使用",
                16 => denied,
                _ => $"後端拒絕了這個操作（{e.StatusCode}）",
            }, e);
        }
        catch (JsonException e) { throw new BackendException("後端的回覆看不懂，版本可能不同", e); }
        // 後端在、但沒有遊戲伺服器登記。SDK 會先重試幾次，最後把它包在取消例外裡
        catch (OperationCanceledException e) when (e.InnerException is ApiResponseException { StatusCode: 503 }) { throw new BackendException(NoServer, e); }
        // SDK 逾時也是丟取消例外，和玩家自己取消的區分開
        catch (OperationCanceledException e) when (!e.CancellationToken.IsCancellationRequested) { throw new BackendException("連不上線上伺服器，請確認網路後再試", e); }
        catch (Exception e) when (e is HttpRequestException or IOException or System.Net.WebSockets.WebSocketException or System.Net.Sockets.SocketException or TimeoutException) { throw new BackendException("連不上線上伺服器，請確認網路後再試", e); }
    }
}
