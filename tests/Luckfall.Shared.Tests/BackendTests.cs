using System.Net;
using System.Text.Json;
using Luckfall.Shared;

namespace Luckfall.Tests;

[Collection(nameof(NetworkTests))]
public class BackendTests
{
    private const string Secret = "0123456789abcdef0123456789abcdef";
    private static readonly Guid A = Guid.Parse("11111111-2222-3333-4444-555555555555"), B = Guid.Parse("aaaaaaaa-2222-3333-4444-555555555555");
    private int _nonce;

    private string Ticket(Guid user, string name = "客", string room = "", int seconds = 60, string secret = Secret, bool matched = false) =>
        TicketVerifier.Issue(secret, new(user, name, room, matched), DateTimeOffset.UtcNow.ToUnixTimeSeconds() + seconds, $"n{_nonce++}");

    [Fact]
    public void Ticket_signed_by_the_backend_is_accepted_once()
    {
        // 用 Node 的 crypto 依文件格式算出的固定值，確保兩邊的格式一致
        const string known = "11111111222233334444555555555555.4102444800.AB12.6Zi_56aP8J-YgA.abcd1234.P7gKMlO7u4i-F25hBIIxd53GAQbhpgprrAyH700fC9I";
        var verifier = new TicketVerifier(Secret);
        Assert.Equal(new EntryPass(A, "阿福😀", "AB12"), verifier.Redeem(known));
        Assert.Null(verifier.Redeem(known));
    }

    [Fact]
    public void Forged_expired_or_malformed_tickets_are_refused()
    {
        var verifier = new TicketVerifier(Secret);
        string good = Ticket(A);
        Assert.Null(verifier.Redeem(good.Replace(A.ToString("N"), B.ToString("N"))));
        Assert.Null(verifier.Redeem(Ticket(A, secret: "another-secret")));
        Assert.Null(verifier.Redeem(Ticket(A, seconds: -5)));
        foreach (string bad in (string[])["", ".....", "a.b", good + "x", good[..^1], new('x', 5000)]) Assert.Null(verifier.Redeem(bad));
        Assert.NotNull(verifier.Redeem(good));
    }

    private sealed class Server
    {
        public readonly RoomDirectory Rooms;
        public readonly List<MatchReport> Reports = [];
        private readonly Dictionary<int, NetClient> _clients = [];
        private int _next = 1;

        public Server(int matchTicks = 60)
        {
            Rooms = new(new() { Match = new() { MatchTicks = matchTicks } }, 4, 3)
            {
                Send = (c, p, _) => { if (_clients.TryGetValue(c, out NetClient? client)) client.Receive(p); },
                Kick = Leave,
                Redeem = new TicketVerifier(Secret).Redeem,
                MatchEnded = Reports.Add,
            };
        }

        public (int Connection, NetClient Client) Join(string ticket, ulong token = 0)
        {
            int c = _next++;
            _clients[c] = new("自稱", token, Profession.Commoner, "自選", ticket) { Send = (p, _) => Rooms.Receive(c, p) };
            Rooms.Connected(c);
            _clients[c].Connected();
            return (c, _clients[c]);
        }

        public void Leave(int c) { _clients.Remove(c); Rooms.Disconnected(c); }

        public void PlayToEnd()
        {
            foreach (NetClient c in _clients.Values) c.SetReady(true);
            for (int i = 0; i < 1000 && Reports.Count == 0; i++) Rooms.Tick();
        }
    }

    [Fact]
    public void Server_with_a_backend_takes_name_and_room_from_the_ticket()
    {
        var s = new Server();
        Assert.Equal(RejectReason.BadToken, s.Join("").Client.Rejection);
        NetClient a = s.Join(Ticket(A, "甲", "ROOM1")).Client;
        Assert.Equal(("ROOM1", "甲"), (a.Lobby!.Room, a.Lobby.Seats[0].Name));
        Assert.Equal(1, s.Rooms.RoomCount);
    }

    [Fact]
    public void Matched_strangers_cannot_change_the_length()
    {
        NetClient host = new Server(new MatchConfig().MatchTicks).Join(Ticket(A, room: "R", matched: true)).Client;
        Assert.True(host.Lobby is { IsHost: true, LengthLocked: true, Room: "R" });
        host.SetRoom(host.Lobby!.Settings with { MatchSeconds = 3 * 60 });
        Assert.Equal(5 * 60, host.Lobby.Settings.MatchSeconds);
    }

    [Fact]
    public void Friends_with_a_room_code_may_change_the_length_but_it_does_not_count()
    {
        var s = new Server(new MatchConfig().MatchTicks);
        NetClient host = s.Join(Ticket(A, room: "R")).Client, guest = s.Join(Ticket(B, room: "R")).Client;
        guest.SetReady(true);
        Assert.Equal(0, host.Lobby!.SecondsLeft);
        host.SetRoom(host.Lobby.Settings with { MatchSeconds = 3 * 60 });
        host.SetReady(true);
        guest.SetReady(true);
        for (int i = 0; i < 200 * MatchConfig.TickRate && s.Reports.Count == 0; i++) s.Rooms.Tick();
        MatchReport report = Assert.Single(s.Reports);
        Assert.Equal((180, true), (report.Seconds, report.Casual));
        Assert.Equal(["改過時間"], report.Why);
    }

    [Fact]
    public void Friends_may_pick_a_twist_everyone_hears_about_it_and_it_does_not_count()
    {
        var s = new Server(new MatchConfig().MatchTicks);
        NetClient host = s.Join(Ticket(A, room: "R")).Client, guest = s.Join(Ticket(B, room: "R")).Client;
        guest.SetRoom(guest.Lobby!.Settings with { Twist = Twist.Bags });
        Assert.Equal(Twist.None, host.Lobby!.Settings.Twist);
        host.SetRoom(host.Lobby.Settings with { Twist = Twist.Both, MatchSeconds = 3 * 60 });
        Assert.Equal(Twist.Both, guest.Lobby.Settings.Twist);
        host.SetReady(true);
        guest.SetReady(true);
        for (int i = 0; i < 200 * MatchConfig.TickRate && s.Reports.Count == 0; i++) s.Rooms.Tick();
        Assert.Equal((Twist.Both, Twist.Both), (host.Twist, guest.Twist));
        MatchReport report = Assert.Single(s.Reports);
        Assert.True(report.Casual);
        Assert.Equal(["天翻地覆", "改過時間"], report.Why);
    }

    [Fact]
    public void Strangers_play_by_the_usual_rules()
    {
        var s = new Server(new MatchConfig().MatchTicks);
        NetClient host = s.Join(Ticket(A)).Client;
        host.SetRoom(host.Lobby!.Settings with { Twist = Twist.Bombs });
        Assert.Equal(Twist.None, host.Lobby.Settings.Twist);
    }

    [Fact]
    public void Only_connected_accounts_count_as_playing()
    {
        var s = new Server(5 * MatchConfig.TickRate);
        s.Join(Ticket(A, "甲", "R1")).Client.SetReady(true);
        (int c, NetClient b) = s.Join(Ticket(B, "乙", "R2"));
        b.SetReady(true);
        for (int i = 0; i < 10; i++) s.Rooms.Tick();
        Assert.Equal([(A, "R1"), (B, "R2")], s.Rooms.Users.OrderBy(p => p.Room).Select(p => (p.Id, p.Room)));
        long ends = s.Rooms.Users.First().Ends, now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        Assert.InRange(ends - now, 1, 20 * 60);
        s.Leave(c);
        for (int i = 0; i < 3 * MatchConfig.TickRate; i++) s.Rooms.Tick();
        Assert.Equal([new(A, "R1", Ends: ends)], s.Rooms.Users); // 同一局裡不變，才不會一直提早送心跳
        for (int i = 0; i < MatchSim.MaxPlayers - 1; i++) s.Join(Ticket(Guid.NewGuid(), "客", "R1"));
        Assert.Equal(MatchSim.MaxPlayers, s.Rooms.Users.Count());
        Assert.All(s.Rooms.Users, p => Assert.Equal("", p.Room)); // 滿了就不能加入
    }

    [Fact]
    public void Latecomers_join_a_matched_game_once_it_started_but_never_a_friends_room()
    {
        var s = new Server(60 * MatchConfig.TickRate);
        s.Join(Ticket(Guid.NewGuid(), "友", "R1")).Client.SetReady(true);
        NetClient matched = s.Join(Ticket(A, "甲", "R2", matched: true)).Client;
        Assert.Equal(0, s.Rooms.OpenHumans); // 還在等配對到的其他人
        matched.SetReady(true);
        for (int i = 0; i < 20 * MatchConfig.TickRate && matched.State != NetState.Playing; i++) s.Rooms.Tick();
        Assert.Equal(1, s.Rooms.OpenHumans);
        Assert.Equal(NetState.Playing, s.Join(Ticket(B, "乙", "")).Client.State);
        Assert.Equal((2, 2), (s.Rooms.OpenHumans, s.Rooms.RoomCount));
        s.Rooms.Closing = true;
        Assert.Equal(0, s.Rooms.OpenHumans);
    }

    [Fact]
    public void Friends_can_open_their_room_to_strangers()
    {
        var s = new Server(new MatchConfig().MatchTicks);
        NetClient host = s.Join(Ticket(A, "甲", "R1")).Client, guest = s.Join(Ticket(B, "乙", "R1")).Client;
        Assert.True(host.Lobby!.CanOpen);
        guest.SetReady(true);
        guest.SetRoom(guest.Lobby!.Settings with { Open = true });
        Assert.Equal((false, 0), (host.Lobby!.Settings.Open, s.Rooms.OpenHumans)); // 只有房主能開放
        Assert.All(s.Rooms.Users, u => Assert.False(u.Open));
        host.SetRoom(host.Lobby.Settings with { Open = true });
        Assert.Equal((true, 2), (host.Lobby.Seats[1].Ready, s.Rooms.OpenHumans)); // 開放加入不取消別人的準備
        Assert.All(s.Rooms.Users, u => Assert.True(u.Open));
        NetClient stranger = s.Join(Ticket(Guid.NewGuid(), "路人", "")).Client;
        Assert.Equal(("R1", 3), (stranger.Lobby!.Room, stranger.Lobby.Seats.Length));

        host.Evict("路人");
        Assert.Equal(RejectReason.Evicted, stranger.Rejection);
        host.SetRoom(host.Lobby.Settings with { Bots = false });
        host.SetReady(true);
        guest.SetReady(true);
        for (int i = 0; i < 20 * MatchConfig.TickRate && host.State != NetState.Playing; i++) s.Rooms.Tick();
        Assert.Equal(0, s.Rooms.OpenHumans); // 沒有電腦可接手，進來只能空等
    }

    [Fact]
    public void Matched_strangers_cannot_open_the_room()
    {
        NetClient host = new Server().Join(Ticket(A, room: "R", matched: true)).Client;
        host.SetRoom(host.Lobby!.Settings with { Open = true });
        Assert.Equal((false, false), (host.Lobby.CanOpen, host.Lobby.Settings.Open));
    }

    [Fact]
    public void Four_friends_without_bots_still_count()
    {
        var s = new Server(5 * 60 * MatchConfig.TickRate);
        NetClient[] all = [.. Enumerable.Range(0, 4).Select(i => s.Join(Ticket(Guid.NewGuid(), $"友{i}", "R")).Client)];
        all[0].SetRoom(all[0].Lobby!.Settings with { FillTo = 4 });
        foreach (NetClient c in all) c.SetReady(true);
        for (int i = 0; i < 320 * MatchConfig.TickRate && s.Reports.Count == 0; i++) s.Rooms.Tick();
        MatchReport report = Assert.Single(s.Reports);
        Assert.False(report.Casual);
        Assert.Empty(report.Why);
        Assert.Equal((4, 4), (report.Players.Length, report.Players.Count(p => p.UserId != null)));
    }

    [Fact]
    public void Reconnecting_needs_no_ticket_and_one_account_holds_one_seat()
    {
        var s = new Server(9000);
        (int c, NetClient a) = s.Join(Ticket(A, room: "R"));
        a.SetReady(true);
        s.Rooms.Tick();
        s.Leave(c);
        (int again, NetClient back) = s.Join("", a.Token);
        Assert.Equal(NetState.Playing, back.State);
        // 重開遊戲後憑證不見了，用新票證仍回到同一個座位
        NetClient fresh = s.Join(Ticket(A, room: "R")).Client;
        Assert.Equal((NetState.Playing, a.LocalId), (fresh.State, fresh.LocalId));
        Assert.Equal(1, s.Rooms.HumanCount);
    }

    [Fact]
    public void Finished_match_is_reported_once_with_accounts_bots_and_leavers()
    {
        var s = new Server();
        NetClient a = s.Join(Ticket(A, "甲", "R")).Client;
        (int c, _) = s.Join(Ticket(B, "乙", "R"));
        s.PlayToEnd();
        MatchReport first = Assert.Single(s.Reports);
        Assert.Equal((8, 2), (first.Players.Length, first.Players.Count(p => p.UserId != null)));
        Assert.Equal((2, 1), (first.Seconds, first.Players[0].Rank));
        Assert.DoesNotContain(first.Players, p => p.Left);

        for (int i = 0; i < 20; i++) s.Rooms.Tick();
        Assert.Single(s.Reports);
        // 結算後回大廳再打一場，這次乙中途離開
        for (int i = 0; i < new HostConfig().ResultTicks; i++) s.Rooms.Tick();
        s.Reports.Clear();
        a.SetReady(true);
        for (int i = 0; i < 31 * MatchConfig.TickRate && s.Rooms.Rooms.Single().Host.Sim == null; i++) s.Rooms.Tick();
        s.Leave(c);
        s.PlayToEnd();
        MatchReport second = Assert.Single(s.Reports);
        Assert.NotEqual(first.MatchId, second.MatchId);
        Assert.Equal([B], second.Players.Where(p => p.Left).Select(p => p.UserId!.Value));
    }

    [Fact]
    public void Someone_who_never_touches_the_controls_is_reported_idle()
    {
        var s = new Server(4 * MatchConfig.TickRate);
        NetClient a = s.Join(Ticket(A, "甲", "R")).Client;
        s.Join(Ticket(B, "乙", "R"));
        a.SetReady(true);
        for (int i = 0; i < 60 * MatchConfig.TickRate && s.Reports.Count == 0; i++)
        {
            s.Rooms.Tick();
            if (a.State == NetState.Playing) a.Step(i / 10 % 2 == 0 ? Buttons.Left : Buttons.Right);
        }
        MatchReport report = Assert.Single(s.Reports);
        Assert.Equal([B], report.Players.Where(p => p.Idle).Select(p => p.UserId!.Value));
    }

    private sealed class FakeBackend(params HttpStatusCode[] replies) : HttpMessageHandler
    {
        public readonly List<string> Bodies = [];
        public Uri? Url;
        public string Reply = "{}";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Url = request.RequestUri;
            Bodies.Add(await request.Content!.ReadAsStringAsync(cancel));
            return new(replies[Math.Min(Bodies.Count, replies.Length) - 1]) { Content = new StringContent(Reply) };
        }
    }

    private static readonly MatchReport Sample = new(A, 1, 480, false, [new(B, "乙", 2, 900, 1, 3, 4, false, false), new(null, "阿福", 0, 5, 2, 0, 0, false, false)]);

    [Fact]
    public async Task Report_is_retried_until_the_backend_accepts_it()
    {
        var http = new FakeBackend(HttpStatusCode.ServiceUnavailable, HttpStatusCode.InternalServerError, HttpStatusCode.OK);
        using var reporter = new BackendApi("http://nakama:7350/", "k&y", http) { FirstDelay = TimeSpan.FromMilliseconds(1) };
        Assert.True(await reporter.Send(Sample));
        Assert.Equal(3, http.Bodies.Count);
        Assert.Equal("/v2/rpc/report_match?unwrap&http_key=k%26y", http.Url!.PathAndQuery);
        JsonElement p = JsonDocument.Parse(http.Bodies[0]).RootElement.GetProperty("players");
        Assert.Equal(B.ToString(), p[0].GetProperty("userId").GetString());
        Assert.Equal(JsonValueKind.Null, p[1].GetProperty("userId").ValueKind);
    }

    [Fact]
    public async Task Heartbeat_reports_failure_without_retrying()
    {
        var http = new FakeBackend(HttpStatusCode.ServiceUnavailable, HttpStatusCode.OK);
        using var api = new BackendApi("http://nakama:7350", "k", http);
        var info = new ServerInfo(A, "game.test", 7777, 1, 10, "CERT", [new(A, "R1")]);
        Assert.Equal("HTTP 503", (await api.Heartbeat(info)).Problem);
        // 舊後端只回空的內容
        Assert.Equal((null, 0), await api.Heartbeat(info) is var ok ? (ok.Problem, ok.Banned.Length) : default);
        Assert.Equal("/v2/rpc/server_heartbeat?unwrap&http_key=k", http.Url!.PathAndQuery);
        Assert.Equal(10, JsonDocument.Parse(http.Bodies[1]).RootElement.GetProperty("maxRooms").GetInt32());
        Assert.Equal(A, JsonDocument.Parse(http.Bodies[1]).RootElement.GetProperty("players")[0].GetProperty("id").GetGuid());
        http.Reply = $$"""{"banned":["{{A}}"]}""";
        Assert.Equal([A], (await api.Heartbeat(info)).Banned);
    }

    [Fact]
    public async Task Report_the_backend_calls_invalid_is_dropped_without_leaking_the_key()
    {
        var http = new FakeBackend(HttpStatusCode.BadRequest);
        var log = new List<string>();
        using var reporter = new BackendApi("http://nakama:7350", "secret", http) { Log = log.Add };
        Assert.False(await reporter.Send(Sample));
        Assert.Single(http.Bodies);
        Assert.DoesNotContain("secret", Assert.Single(log));
    }
}
