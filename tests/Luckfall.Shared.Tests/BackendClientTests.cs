using Luckfall.Client;
using Luckfall.Shared;

namespace Luckfall.Tests;

/// <summary>需要執行中的後端，用環境變數 LUCKFALL_TEST_BACKEND 與 LUCKFALL_HTTP_KEY 指定；沒設定就略過。</summary>
public sealed class BackendFactAttribute : FactAttribute
{
    public static readonly string Url = Environment.GetEnvironmentVariable("LUCKFALL_TEST_BACKEND") ?? "";
    public BackendFactAttribute() { if (Url == "") Skip = "沒有設定 LUCKFALL_TEST_BACKEND"; }
}

/// <summary>會等網路回應的測試。模擬對局的測試會占滿執行緒，一起跑時回應遲遲輪不到處理而逾時，所以單獨跑。</summary>
[CollectionDefinition(nameof(NetworkTests), DisableParallelization = true)]
public sealed class NetworkTests;

[Collection(nameof(NetworkTests))]
public class BackendClientTests : IAsyncLifetime
{
    // 假的遊戲伺服器，讓後端有地方可以分配
    private readonly BackendApi _api = new(BackendFactAttribute.Url, Environment.GetEnvironmentVariable("LUCKFALL_HTTP_KEY") ?? "");
    private readonly ServerInfo _server = new(Guid.NewGuid(), "game.test", 7999, 0, 5, "CERT", []);

    public async Task InitializeAsync() { if (BackendFactAttribute.Url != "") Assert.Null((await _api.Heartbeat(_server)).Problem); }

    public async Task DisposeAsync()
    {
        if (BackendFactAttribute.Url != "") await _api.Heartbeat(_server with { MaxRooms = 0 });
        _api.Dispose();
    }

    private static string NewId() => Guid.NewGuid().ToString();

    private static async Task<BackendClient> SignIn(string name, string? device = null)
    {
        var client = new BackendClient(BackendFactAttribute.Url);
        await client.SignIn(device ?? NewId(), name);
        return client;
    }

    [Fact]
    public async Task Unreachable_backend_fails_quickly_with_a_readable_message()
    {
        var client = new BackendClient("http://127.0.0.1:9");
        var e = await Assert.ThrowsAsync<BackendException>(() => client.SignIn(NewId(), "甲")).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("連不上線上伺服器，請確認網路後再試", e.Message);
        Assert.Throws<BackendException>(() => new BackendClient("127.0.0.1"));
    }

    [BackendFact]
    public async Task Knows_whether_the_servers_accept_another_version()
    {
        BackendClient client = await SignIn("甲");
        Assert.True(await client.Accepts(Wire.Version));
        Assert.False(await client.Accepts(Wire.Version + 1));
    }

    [BackendFact]
    public async Task Ping_measures_one_round_trip() => Assert.InRange(await (await SignIn("甲")).Ping(), 0, 500);

    [BackendFact]
    public async Task Device_account_keeps_its_name()
    {
        string device = NewId();
        BackendClient first = await SignIn("甲", device);
        await first.Rename(" 新名字 ");
        Assert.Equal("新名字", first.Profile!.Name);
        Assert.Equal("新名字", (await SignIn("別的", device)).Profile!.Name);
    }

    [BackendFact]
    public async Task Resuming_never_creates_an_account()
    {
        string device = NewId();
        var client = new BackendClient(BackendFactAttribute.Url);
        Assert.False(await client.Resume(device));
        Assert.False(await client.Resume(device));
        await SignIn("甲", device);
        Assert.True(await client.Resume(device));
        Assert.Equal("甲", client.Profile!.Name);
    }

    [BackendFact]
    public async Task A_banned_player_is_told_so_until_unbanned()
    {
        string device = NewId();
        BackendClient client = await SignIn("搗蛋鬼", device);
        string code = (await client.Friends()).Code;
        // 後端以秒計，同一秒內才登入的不會被登出
        await Task.Delay(1100);
        await Ban(false);
        // 已經登入的也立刻失效
        foreach (Func<Task> attempt in new Func<Task>[] { () => client.Refresh(), () => client.Friends(), () => client.Resume(device), () => client.SignIn(device, "x") })
            Assert.Equal("這個帳號已被伺服器的管理者停用", (await Assert.ThrowsAsync<BackendException>(attempt)).Message);
        await Ban(true);
        await client.Refresh();
        Assert.Equal("搗蛋鬼", client.Profile!.Name);

        async Task Ban(bool off)
        {
            using var http = new HttpClient();
            string key = Environment.GetEnvironmentVariable("LUCKFALL_HTTP_KEY") ?? "";
            using HttpResponseMessage reply = await http.PostAsync($"{BackendFactAttribute.Url}/v2/rpc/ban?unwrap&http_key={key}", new StringContent($$"""{"code":"{{code}}","off":{{(off ? "true" : "false")}}}"""));
            reply.EnsureSuccessStatusCode();
        }
    }

    [BackendFact]
    public async Task Email_opens_the_same_account_on_another_device()
    {
        string email = $"{Guid.NewGuid():N}@example.com", secondDevice = NewId();
        BackendClient home = await SignIn("老家");
        await Assert.ThrowsAsync<BackendException>(() => home.LinkEmail(email, "short"));
        await home.LinkEmail(email, "correct horse");

        BackendClient other = await SignIn("訪客");
        Assert.Equal("帳號或密碼不對", (await Assert.ThrowsAsync<BackendException>(() => other.SwitchToEmail(email, "wrong password", secondDevice))).Message);
        Assert.Equal("訪客", other.Profile!.Name);
        Assert.Equal("這個信箱已經被別的帳號使用", (await Assert.ThrowsAsync<BackendException>(() => other.LinkEmail(email, "correct horse"))).Message);
        await other.SwitchToEmail(email, "correct horse", secondDevice);
        Assert.Equal(("老家", email), (other.Profile!.Name, other.Profile.Email));
        Assert.Equal("老家", (await SignIn("x", secondDevice)).Profile!.Name);

        // 忘記密碼時，任何一台已登入的電腦都能重設
        await Assert.ThrowsAsync<BackendException>(() => home.ChangePassword("short"));
        await home.ChangePassword("battery staple");
        BackendClient third = await SignIn("丙");
        await Assert.ThrowsAsync<BackendException>(() => third.SwitchToEmail(email, "correct horse", NewId()));
        await third.SwitchToEmail(email, "battery staple", NewId());
        Assert.Equal("老家", third.Profile!.Name);
    }

    [BackendFact]
    public async Task Deleted_account_is_gone_and_its_email_is_free_again()
    {
        string device = NewId(), email = $"{Guid.NewGuid():N}@example.com";
        BackendClient a = await SignIn("甲", device);
        await a.LinkEmail(email, "correct horse");
        await a.DeleteAccount();
        BackendClient again = await SignIn("新人", device);
        Assert.Equal(("新人", ""), (again.Profile!.Name, again.Profile.Email));
        await again.LinkEmail(email, "another horse");
    }

    [BackendFact]
    public async Task Two_players_searching_get_the_same_room()
    {
        BackendClient a = await SignIn("甲"), b = await SignIn("乙");
        Handoff[] found = await Task.WhenAll(a.FindMatch(TimeSpan.FromSeconds(40)), b.FindMatch(TimeSpan.FromSeconds(40)));
        Assert.NotEqual("", found[0].Room);
        Assert.Equal(found[0].Room, found[1].Room);
        Assert.NotEqual(found[0].Ticket, found[1].Ticket);
    }

    [BackendFact]
    public async Task Search_can_be_cancelled_and_leaves_the_queue()
    {
        BackendClient a = await SignIn("甲");
        using var stop = new CancellationTokenSource(500);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => a.FindMatch(TimeSpan.FromSeconds(30), stop.Token));
        Assert.Equal("", (await a.FindMatch(TimeSpan.FromMilliseconds(300))).Room);
        using var hurry = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        Assert.Equal("", (await a.FindMatch(TimeSpan.FromSeconds(60), hurry: hurry.Token).WaitAsync(TimeSpan.FromSeconds(10))).Room);
    }

    [BackendFact]
    public async Task A_dropped_connection_rejoins_the_queue()
    {
        using var road = new Road(new(BackendFactAttribute.Url));
        var a = new BackendClient(road.Url);
        await a.SignIn(NewId(), "甲");
        BackendClient b = await SignIn("乙");
        Task<Handoff> first = a.FindMatch(TimeSpan.FromSeconds(40));
        await Task.Delay(1500);
        Assert.True(road.Cut() > 0);
        await Task.Delay(2500);
        Handoff[] found = await Task.WhenAll(first, b.FindMatch(TimeSpan.FromSeconds(30)));
        Assert.NotEqual("", found[0].Room);
        Assert.Equal(found[0].Room, found[1].Room);
    }

    [BackendFact]
    public async Task A_silent_connection_does_not_hold_the_search()
    {
        using var road = new Road(new(BackendFactAttribute.Url));
        var a = new BackendClient(road.Url);
        await a.SignIn(NewId(), "甲");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Task<Handoff> search = a.FindMatch(TimeSpan.FromSeconds(20));
        await Task.Delay(1500);
        road.Freeze();
        // 畫面在等的時候每五秒報到一次，沒回應的連線逾時後就會換新的
        while (!search.IsCompleted)
        {
            try { await a.Friends(searching: true); }
            catch (BackendException) { }
            await Task.WhenAny(search, Task.Delay(5000));
        }
        Assert.Equal("", (await search).Room);
        Assert.InRange(clock.Elapsed.TotalSeconds, 0, 32);
    }

    /// <summary>轉送到後端的一段路，可以把走到一半的連線全部切斷，或讓它們不再有回應。</summary>
    private sealed class Road : IDisposable
    {
        private readonly System.Net.Sockets.TcpListener _gate = new(System.Net.IPAddress.Loopback, 0);
        private readonly System.Collections.Concurrent.ConcurrentBag<System.Net.Sockets.TcpClient> _open = [];
        private readonly HashSet<System.Net.Sockets.TcpClient> _frozen = [];
        public string Url => $"http://{_gate.LocalEndpoint}";

        public Road(Uri to)
        {
            _gate.Start();
            _ = Accept();

            async Task Accept()
            {
                try
                {
                    while (true)
                    {
                        System.Net.Sockets.TcpClient near = await _gate.AcceptTcpClientAsync(), far = new();
                        await far.ConnectAsync(to.Host, to.Port);
                        _open.Add(near);
                        _open.Add(far);
                        _ = Pass(near, far);
                        _ = Pass(far, near);
                    }
                }
                catch (Exception e) when (e is System.Net.Sockets.SocketException or ObjectDisposedException) { }
            }

            async Task Pass(System.Net.Sockets.TcpClient from, System.Net.Sockets.TcpClient into)
            {
                try
                {
                    byte[] buffer = new byte[8192];
                    for (int n; (n = await from.GetStream().ReadAsync(buffer)) > 0;)
                        if (!Frozen(from)) await into.GetStream().WriteAsync(buffer.AsMemory(0, n));
                }
                catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { }
                into.Close();
            }
        }

        private bool Frozen(System.Net.Sockets.TcpClient c) { lock (_frozen) return _frozen.Contains(c); }

        /// <summary>現有的連線看起來還通，但送什麼都到不了，像手機換了網路；新的連線正常。</summary>
        public void Freeze() { lock (_frozen) _frozen.UnionWith(_open); }

        public int Cut()
        {
            int cut = 0;
            while (_open.TryTake(out System.Net.Sockets.TcpClient? c)) { c.Close(); cut++; }
            return cut;
        }

        public void Dispose() { _gate.Stop(); Cut(); }
    }

    [BackendFact]
    public async Task Friends_are_added_by_code_and_can_be_invited_to_a_room()
    {
        BackendClient a = await SignIn("甲"), b = await SignIn("乙");
        Assert.Equal("找不到這個帳號", (await Assert.ThrowsAsync<BackendException>(() => a.AddFriend("ZZZZZZZ"))).Message);
        Assert.Equal(new Asked("乙"), await a.AddFriend((await b.Friends()).Code));
        Friend request = Assert.Single((await b.Friends()).Friends);
        Assert.Equal(("甲", "asking"), (request.Name, request.State));
        await b.AcceptFriend(request.Id);
        await b.InviteFriend(request.Id, "ABC");
        Friend host = Assert.Single((await a.Friends()).Friends);
        Assert.Equal(("friend", "menu", "ABC"), (host.State, host.Place, host.Room));
        Assert.Equal("ABC", (await a.AcceptInvite(host.Id)).Room);
        Assert.Equal("邀請已經過期，請對方再邀請一次", (await Assert.ThrowsAsync<BackendException>(() => a.AcceptInvite(host.Id))).Message);
        await b.InviteFriend(request.Id, "XYZ", _server.Host, _server.Port);
        Assert.Equal(("XYZ", _server.Port), await a.AcceptInvite(host.Id) is var h ? (h.Room, h.Port) : default);
        await a.RemoveFriend(host.Id);
        Assert.Empty((await b.Friends()).Friends);
    }

    [BackendFact]
    public async Task Leaderboards_and_direct_rooms_are_readable()
    {
        BackendClient a = await SignIn("甲");
        Assert.Null((await a.Leaderboard("wins")).Own);
        Assert.Equal("ABC", (await a.Play("abc")).Room);
        await Assert.ThrowsAsync<BackendException>(() => a.Leaderboard("nope"));
    }
}
