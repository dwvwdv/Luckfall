using Luckfall.Shared;

namespace Luckfall.Tests;

/// <summary>幾個人用同一台電腦進同一間線上房間。</summary>
public class MatesTests
{
    private sealed class Net
    {
        public readonly RoomDirectory Rooms;
        private readonly Dictionary<int, NetClient> _clients = [];
        private int _next = 1;

        public readonly List<MatchReport> Reports = [];

        /// <param name="backend">要票證的伺服器，票證就是「名字@房號」。</param>
        public Net(bool backend = false, bool matched = false, HostConfig? config = null, Guid? user = null) => Rooms = new(config ?? new(), 5, 3)
        {
            Send = (c, packet, _) => { if (_clients.TryGetValue(c, out NetClient? client)) client.Receive(packet); },
            Kick = c => { _clients.Remove(c); Rooms!.Disconnected(c); },
            MatchEnded = Reports.Add,
            Redeem = !backend ? null : ticket => ticket.Split('@') is [var name, var room] ? new(user ?? Guid.NewGuid(), name, room, matched) : null,
        };

        public (int Connection, NetClient Client) Join(string ticket, string room = "ABCD", ulong token = 0)
        {
            int c = _next++;
            var client = new NetClient("小明", token, Profession.Commoner, room, ticket) { Send = (p, _) => Rooms.Receive(c, p) };
            _clients[c] = client;
            Rooms.Connected(c);
            client.Connected();
            return (c, client);
        }

        public void Leave(int c) { _clients.Remove(c); Rooms.Disconnected(c); }
        public void Tick(int n = 1) { for (int i = 0; i < n; i++) Rooms.Tick(); }
    }

    [Fact]
    public void Mate_sits_in_the_same_room_without_a_ticket_of_his_own()
    {
        var net = new Net(backend: true);
        NetClient first = net.Join("小明@ABCD").Client;
        // 房號填錯也一樣跟著 1P
        NetClient mate = net.Join(Mates.Ticket(first.Token), "ZZZZ").Client;
        Assert.Equal(NetState.Lobby, mate.State);
        net.Tick(3);
        Assert.Equal(["小明", "小明2"], first.Lobby!.Seats.Select(s => s.Name));
        // 只有 1P 是後端帳號
        Assert.Single(net.Rooms.Users);
        // 斷線後拿自己的憑證回來，不必再靠 1P
        Assert.Equal(NetState.Lobby, net.Join("", token: mate.Token).Client.State);
    }

    [Fact]
    public void Number_after_a_name_that_ends_in_a_digit_stays_apart()
    {
        var net = new Net(backend: true);
        NetClient first = net.Join("錦鯉17@ABCD").Client;
        net.Join("錦鯉17@ABCD");
        net.Tick(3);
        Assert.Equal(["錦鯉17", "錦鯉17-2"], first.Lobby!.Seats.Select(s => s.Name));
    }

    [Fact]
    public void Report_tells_a_mate_from_a_bot()
    {
        var net = new Net(backend: true, config: new() { Match = new() { CountdownTicks = 1, MatchTicks = 30 } });
        NetClient first = net.Join("小明@ABCD").Client, mate = net.Join(Mates.Ticket(first.Token)).Client;
        first.SetReady(true);
        mate.SetReady(true);
        net.Tick(60);
        ReportedPlayer[] players = Assert.Single(net.Reports).Players;
        ReportedPlayer his = players.Single(p => p.Name == "小明2");
        Assert.Null(his.UserId);
        Assert.Equal(players.Single(p => p.Name == "小明").UserId, his.With);
        Assert.Equal(1, players.Count(p => p.With != null));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Mate_still_follows_a_leader_whose_seat_was_reissued(bool playing)
    {
        var user = Guid.NewGuid();
        var net = new Net(backend: true, user: user, config: new() { Match = new() { CountdownTicks = 1, MatchTicks = 3000 } });
        var (old, first) = net.Join("小明@ABCD");
        NetClient mate = net.Join(Mates.Ticket(first.Token)).Client;
        if (playing) { first.SetReady(true); mate.SetReady(true); net.Tick(30); }
        // 遊戲重開後沒有原本的憑證，用帳號取回座位
        net.Leave(old);
        NetClient again = net.Join("小明@ABCD").Client;
        Assert.NotEqual(first.Token, again.Token);
        net.Rooms.Remove(user);
        Assert.Equal((NetState.Rejected, RejectReason.Evicted), (mate.State, mate.Rejection));
        // 停用前拿到的票證還能用，同一個帳號連回來也不能取回座位
        NetClient back = net.Join("小明@ABCD").Client;
        Assert.Equal((NetState.Rejected, RejectReason.Evicted), (back.State, back.Rejection));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Taking_the_seat_on_another_device_leaves_the_old_devices_mate_behind(bool playing)
    {
        var user = Guid.NewGuid();
        var net = new Net(backend: true, user: user, config: new() { Match = new() { CountdownTicks = 1, MatchTicks = 3000 } });
        NetClient first = net.Join("小明@ABCD").Client;
        NetClient mate = net.Join(Mates.Ticket(first.Token)).Client;
        if (playing) { first.SetReady(true); mate.SetReady(true); net.Tick(30); }
        // 同一個帳號在另一台裝置打開，先前那台還連著
        NetClient phone = net.Join("小明@ABCD").Client;
        Assert.Equal((NetState.Rejected, RejectReason.Moved), (first.State, first.Rejection));
        Assert.Equal((NetState.Rejected, RejectReason.Evicted), (mate.State, mate.Rejection));
        net.Tick(20);
        // 新的裝置可以帶滿自己的人
        for (int i = 0; i < Mates.Most; i++) Assert.NotEqual(NetState.Rejected, net.Join(Mates.Ticket(phone.Token)).Client.State);
        // 舊那台的 2P 也拿不回座位
        Assert.Equal(NetState.Rejected, net.Join("", token: mate.Token).Client.State);
    }

    [Fact]
    public void A_mate_who_dropped_just_before_the_move_cannot_come_back_either()
    {
        var net = new Net(backend: true, user: Guid.NewGuid());
        NetClient first = net.Join("小明@ABCD").Client;
        var (c, mate) = net.Join(Mates.Ticket(first.Token));
        ulong token = mate.Token;
        net.Leave(c);
        net.Join("小明@ABCD");
        Assert.Equal((NetState.Rejected, RejectReason.Moved), (first.State, first.Rejection));
        Assert.Equal(NetState.Rejected, net.Join("", token: token).Client.State);
    }

    [Fact]
    public void A_mate_who_dropped_before_the_leader_was_evicted_cannot_come_back()
    {
        var net = new Net();
        NetClient host = net.Join("").Client, first = net.Join("").Client;
        var (c, mate) = net.Join(Mates.Ticket(first.Token));
        ulong token = mate.Token;
        net.Tick(3);
        net.Leave(c);
        net.Tick(3);
        host.Evict(first.Lobby!.Seats[first.Lobby.LocalSeat].Name);
        net.Tick(3);
        Assert.Equal(RejectReason.Evicted, first.Rejection);
        // 這間房誰都能進來，但只能當新來的人，拿不回 2P 的座位
        NetClient back = net.Join("", token: token).Client;
        Assert.NotEqual(token, back.Token);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Nobody_gets_in_with_a_made_up_leader(bool backend)
    {
        var net = new Net(backend);
        net.Join("小明@ABCD");
        foreach (string ticket in (string[])[Mates.Ticket(12345), "with:", "with:0000000000000000"])
        {
            NetClient liar = net.Join(ticket).Client;
            if (backend || Mates.Leader(ticket) != 0) Assert.Equal((NetState.Rejected, RejectReason.BadToken), (liar.State, liar.Rejection));
        }
    }

    [Fact]
    public void Strangers_rooms_and_matched_rooms_take_one_person_per_computer()
    {
        foreach (Net net in (Net[])[new(backend: true, matched: true), new()])
        {
            NetClient first = net.Join("小明@ABCD", "").Client;
            Assert.Equal((NetState.Rejected, RejectReason.Full), (net.Join(Mates.Ticket(first.Token), "").Client is var mate ? (mate.State, mate.Rejection) : default));
        }
    }

    [Theory]
    [InlineData("小明", "小明2")]
    [InlineData("福星27", "福星27-2")]
    public void Same_name_gets_a_number_that_reads_as_one(string name, string second)
    {
        var net = new Net(backend: true);
        NetClient first = net.Join($"{name}@ABCD").Client;
        net.Join(Mates.Ticket(first.Token));
        net.Tick();
        Assert.Equal([name, second], first.Lobby!.Seats.Select(s => s.Name));
    }

    [Fact]
    public void Leader_brings_at_most_three_and_a_mate_brings_nobody()
    {
        var net = new Net();
        NetClient first = net.Join("").Client;
        NetClient mate = net.Join(Mates.Ticket(first.Token)).Client;
        Assert.Equal(NetState.Rejected, net.Join(Mates.Ticket(mate.Token)).Client.State);
        for (int i = 1; i < Mates.Most; i++) Assert.Equal(NetState.Lobby, net.Join(Mates.Ticket(first.Token)).Client.State);
        Assert.Equal(NetState.Rejected, net.Join(Mates.Ticket(first.Token)).Client.State);
    }

    [Fact]
    public void Evicting_the_leader_takes_the_mate_along_but_nobody_else()
    {
        var net = new Net();
        NetClient host = net.Join("").Client;
        NetClient guest = net.Join("").Client, mate = net.Join(Mates.Ticket(guest.Token)).Client, other = net.Join("").Client;
        net.Tick(60);
        host.Evict("小明2");
        net.Tick(60);
        Assert.Equal((RejectReason.Evicted, RejectReason.Evicted), (guest.Rejection, mate.Rejection));
        Assert.Equal(NetState.Lobby, other.State);
        Assert.Equal(2, host.Lobby!.Seats.Length);
    }

    [Fact]
    public void An_absent_host_with_a_mate_does_not_hold_the_others_up()
    {
        var net = new Net(config: new() { HostWaitTicks = 30, LobbyTicks = 30 });
        NetClient host = net.Join("").Client;
        net.Join(Mates.Ticket(host.Token));
        // 只有他們兩個人時沒有人在等
        net.Tick(300);
        Assert.Equal(NetState.Lobby, host.State);
        net.Join("").Client.SetReady(true);
        net.Tick(120);
        Assert.Equal(NetState.Playing, host.State);
    }

    [Fact]
    public void Mate_starts_on_the_same_side()
    {
        var net = new Net(config: new() { Teamed = true });
        net.Join("");
        NetClient guest = net.Join("").Client, mate = net.Join(Mates.Ticket(guest.Token)).Client;
        LobbyInfo l = mate.Lobby!;
        Assert.Equal(l.Seats[1].Team, l.Seats[l.LocalSeat].Team);
        Assert.NotEqual(l.Seats[0].Team, l.Seats[1].Team);
    }

    [Theory]
    [InlineData(Twist.None, 2)]
    [InlineData(Twist.Night, 2)]
    [InlineData(Twist.None, 4)]
    [InlineData(Twist.Night, 4)]
    public void Everyone_moves_without_delay_on_one_screen(Twist twist, int people)
    {
        var net = new Net();
        NetClient first = net.Join("").Client;
        NetClient[] all = [first, .. Enumerable.Range(1, people - 1).Select(_ => net.Join(Mates.Ticket(first.Token)).Client)];
        first.SetRoom(first.Lobby!.Settings with { Twist = twist });
        foreach (NetClient c in all) c.Pick(Profession.ShadowPuppeteer);
        net.Tick();
        foreach (NetClient c in all) c.SetReady(true);
        var rng = new DetRandom(9);
        int bombs = 0, together = 0;
        for (int i = 0; i < 1500; i++)
        {
            net.Tick();
            foreach (NetClient c in all) c.Step((Buttons)rng.Range(0, 127));
            if (first.Current is not { } shown || all.Any(c => c.Current == null)) continue;
            int[] us = [.. all.Select(c => c.LocalId)];
            Assert.Equal(people, us.Distinct().Count());
            int seen = shown.Players.Count(p => !Night.Hides(p.Pos));
            for (int n = 1; n < people; n++) Mates.Join(shown, all[n].Current!, us[n], n);
            Mates.Blur(shown, us);
            for (int n = 1; n < people; n++) Assert.Equal(all[n].Current!.Players[us[n]].Pos, shown.Players[us[n]].Pos);
            Assert.True(shown.Players.Count(p => !Night.Hides(p.Pos)) >= seen);
            Assert.Equal(shown.Bombs.Length, shown.Bombs.Select(x => x.Id).Distinct().Count());
            Assert.Equal(shown.Decoys.Length, shown.Decoys.Select(x => x.Id).Distinct().Count());
            Assert.DoesNotContain(shown.Decoys, d => us.Contains(d.OwnerId) && d.Known);
            bombs += shown.Bombs.Count(x => x.OwnerId == us[^1]);
            if (us.All(id => shown.Bombs.Any(x => x.OwnerId == id))) together++;
        }
        Assert.True(bombs > 0 && together > 0);
    }
}
