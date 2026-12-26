using Luckfall.Shared;

namespace Luckfall.Tests;

/// <summary>房主在大廳請人離開，以及被請離的人多久能回來。</summary>
public class EvictTests
{
    private sealed class Net
    {
        public readonly Dictionary<int, NetClient> Clients = [];
        public readonly HashSet<int> Kicked = [];
        public readonly RoomDirectory Rooms;
        private int _next = 1;

        public Net(int maxRooms = 1, Func<string, EntryPass?>? redeem = null) => Rooms = new(new() { Match = new() { CountdownTicks = 2 } }, maxRooms, 3)
        {
            Send = (c, packet, _) => { if (Clients.TryGetValue(c, out NetClient? client)) client.Receive(packet); },
            Kick = c => { Kicked.Add(c); Clients.Remove(c); Rooms!.Disconnected(c); },
            Redeem = redeem,
        };

        public (int Connection, NetClient Client) Join(string name, string address, ulong token = 0, string room = "", string ticket = "")
        {
            int c = _next++;
            var client = new NetClient(name, token, Profession.Commoner, room, ticket) { Send = (p, _) => Rooms.Receive(c, p) };
            Clients[c] = client;
            Rooms.Connected(c, address);
            client.Connected();
            return (c, client);
        }

        public void Tick(int n) { for (int i = 0; i < n; i++) Rooms.Tick(); }
        public string[] Seats => [.. Clients.Values.First(c => c.State == NetState.Lobby).Lobby!.Seats.Select(s => s.Name)];
    }

    private const int Second = MatchConfig.TickRate;

    [Fact]
    public void Host_removes_a_guest_who_is_told_why()
    {
        var net = new Net();
        NetClient host = net.Join("房主", "10.0.0.1").Client;
        (int c, NetClient guest) = net.Join("客", "10.0.0.2");
        NetClient other = net.Join("友", "10.0.0.3").Client;
        Assert.True(host.Lobby!.CanEvict);
        host.Evict("客");
        Assert.Equal((NetState.Rejected, RejectReason.Evicted), (guest.State, guest.Rejection));
        Assert.Equal(["房主", "友"], other.Lobby!.Seats.Select(s => s.Name));
        net.Tick(20);
        Assert.Contains(c, net.Kicked);
        Assert.Equal(2, net.Rooms.HumanCount);
    }

    [Fact]
    public void Stranger_removed_from_an_open_room_is_sent_elsewhere()
    {
        var net = new Net(3);
        NetClient host = net.Join("房主", "10.0.0.1", room: "R1").Client;
        host.SetRoom(host.Lobby!.Settings with { Open = true });
        Assert.Equal("R1", net.Join("路人", "10.0.0.2").Client.Lobby!.Room);
        host.Evict("路人");
        Assert.NotEqual("R1", net.Join("路人", "10.0.0.2").Client.Lobby!.Room);
    }

    [Fact]
    public void Guests_cannot_remove_anyone_and_the_host_cannot_remove_himself()
    {
        var net = new Net();
        NetClient host = net.Join("房主", "10.0.0.1").Client, guest = net.Join("客", "10.0.0.2").Client;
        guest.Evict("房主");
        guest.Evict("客");
        host.Evict("房主");
        host.Evict("沒這個人");
        Assert.Equal(["房主", "客"], net.Seats);
        Assert.Equal(0, net.Rooms.BadPackets);
        net.Rooms.Receive(1, [(byte)MessageKind.Evict, 9, 1]);
        Assert.Equal(1, net.Rooms.BadPackets);
    }

    [Fact]
    public void Ignored_during_a_match()
    {
        var net = new Net();
        NetClient host = net.Join("房主", "10.0.0.1").Client, guest = net.Join("客", "10.0.0.2").Client;
        host.SetReady(true);
        guest.SetReady(true);
        net.Tick(5);
        host.Evict("客");
        net.Tick(30);
        Assert.Equal((NetState.Playing, 2), (guest.State, net.Rooms.HumanCount));
    }

    [Fact]
    public void Right_moves_to_the_next_host()
    {
        var net = new Net();
        (int c, _) = net.Join("房主", "10.0.0.1");
        NetClient next = net.Join("二", "10.0.0.2").Client, third = net.Join("三", "10.0.0.3").Client;
        next.Evict("三");
        Assert.Equal(NetState.Lobby, third.State);
        net.Clients.Remove(c);
        net.Rooms.Disconnected(c);
        next.Evict("三");
        Assert.Equal(RejectReason.Evicted, third.Rejection);
        Assert.Equal(["二"], next.Lobby!.Seats.Select(s => s.Name));
    }

    [Fact]
    public void Removed_player_has_to_wait_but_friends_on_the_same_network_only_briefly()
    {
        var net = new Net();
        NetClient host = net.Join("房主", "10.0.0.1").Client;
        net.Join("室友", "203.0.113.5");
        // 房裡已有同名的人，座位上會是「客2」，之後仍要認得出本人
        net.Join("客", "10.0.0.9");
        NetClient guest = net.Join("客", "203.0.113.5").Client;
        host.Evict("客2");
        ulong token = guest.Token;
        RejectReason Why(string name, string address, ulong t = 0)
        {
            (int c, NetClient n) = net.Join(name, address, t);
            if (n.State == NetState.Rejected) return n.Rejection;
            net.Clients.Remove(c);
            net.Rooms.Disconnected(c);
            return 0;
        }
        // 已經在房裡的同網路朋友不受影響
        Assert.Contains("室友", net.Seats);
        Assert.Equal(RejectReason.Barred, Why("客", "203.0.113.5"));
        Assert.Equal(RejectReason.Barred, Why("換名字", "203.0.113.5"));
        Assert.Equal(RejectReason.Barred, Why("換名字", "198.51.100.7", token)); // 換了網路，憑證仍認得
        Assert.Equal((RejectReason)0, Why("客", "10.0.0.8"));                    // 同名的別人
        net.Tick(RoomDirectory.AddressBarTicks);
        Assert.Equal((RejectReason)0, Why("另一位室友", "203.0.113.5"));
        Assert.Equal(RejectReason.Barred, Why("客", "203.0.113.5"));
        net.Tick(RoomDirectory.BarTicks - RoomDirectory.AddressBarTicks - 1);
        Assert.Equal(RejectReason.Barred, Why("客", "203.0.113.5"));
        net.Tick(1);
        Assert.Equal((RejectReason)0, Why("客", "203.0.113.5"));
        Assert.Equal(60 * Second, RoomDirectory.BarTicks);
    }

    [Fact]
    public void Only_that_room_is_closed_and_same_network_seats_can_still_reconnect()
    {
        var net = new Net(3);
        NetClient host = net.Join("房主", "10.0.0.1", room: "家").Client;
        (int c, NetClient mate) = net.Join("室友", "2001:db8:1:2::1", room: "家");
        net.Join("客", "2001:db8:1:2::2", room: "家");
        host.Evict("客");
        Assert.Equal(RejectReason.Barred, net.Join("換名字", "2001:db8:1:2::3", room: "家").Client.Rejection);
        Assert.Equal(NetState.Lobby, net.Join("客", "2001:db8:1:2::2", room: "別間").Client.State);
        host.SetReady(true);
        mate.SetReady(true);
        net.Tick(5);
        net.Clients.Remove(c);
        net.Rooms.Disconnected(c);
        Assert.Equal(NetState.Playing, net.Join("室友", "2001:db8:1:2::1", mate.Token).Client.State);
    }

    [Fact]
    public void Offered_only_where_friends_gathered_by_room_code()
    {
        var open = new Net(3);
        NetClient a = open.Join("甲", "10.0.0.1").Client, b = open.Join("乙", "10.0.0.2").Client;
        Assert.False(a.Lobby!.CanEvict);
        a.Evict("乙");
        Assert.Equal(NetState.Lobby, b.State);

        var ticketed = new Net(3, t => new(Guid.NewGuid(), t, "ROOM", Matched: true));
        a = ticketed.Join("", "10.0.0.1", ticket: "甲").Client;
        b = ticketed.Join("", "10.0.0.2", ticket: "乙").Client;
        Assert.False(a.Lobby!.CanEvict);
        a.Evict("乙");
        Assert.Equal(NetState.Lobby, b.State);

        // 有後端但用房號或邀請約好的房間，也是朋友房
        var invited = new Net(3, t => new(Guid.NewGuid(), t, "ROOM"));
        a = invited.Join("", "10.0.0.1", ticket: "甲").Client;
        b = invited.Join("", "10.0.0.2", ticket: "乙").Client;
        Assert.True(a.Lobby!.CanEvict);
        a.Evict("乙");
        Assert.Equal(RejectReason.Evicted, b.Rejection);
        Assert.Equal(RejectReason.Barred, invited.Join("", "10.0.0.2", ticket: "乙").Client.Rejection);
    }

    [Fact]
    public void A_banned_account_loses_its_seat_even_during_a_match()
    {
        Guid troll = Guid.NewGuid();
        var used = new HashSet<string>();
        // 票證只能用一次，和真的一樣
        var net = new Net(3, t => used.Add(t) ? new(t == "搗蛋" ? troll : Guid.NewGuid(), t, "ROOM", Matched: true) : null);
        NetClient other = net.Join("", "10.0.0.1", ticket: "甲").Client;
        (int c, NetClient bad) = net.Join("", "10.0.0.2", ticket: "搗蛋");
        net.Rooms.Remove(Guid.NewGuid());
        Assert.Equal(2, net.Rooms.HumanCount);
        other.SetReady(true);
        bad.SetReady(true);
        net.Tick(3 * Second);
        Assert.Equal((NetState.Playing, NetState.Playing), (other.State, bad.State));
        ulong token = bad.Token;

        net.Rooms.Remove(troll);
        Assert.Equal(RejectReason.Evicted, bad.Rejection);
        Assert.DoesNotContain(troll, net.Rooms.Users.Select(u => u.Id));
        // 還沒斷線時後端又提一次也沒關係
        net.Rooms.Remove(troll);
        net.Tick(20);
        Assert.Contains(c, net.Kicked);
        Assert.Equal((NetState.Playing, 1), (other.State, net.Rooms.HumanCount));
        // 舊的座位憑證與用過的票證都進不來
        Assert.Equal(RejectReason.BadToken, net.Join("", "10.0.0.2", token, ticket: "搗蛋").Client.Rejection);
    }

    [Fact]
    public void The_same_account_on_another_device_takes_the_seat_and_the_first_one_stops_trying()
    {
        Guid me = Guid.NewGuid();
        var net = new Net(3, t => new(t == "友" ? Guid.NewGuid() : me, t, "ROOM"));
        NetClient friend = net.Join("", "10.0.0.9", ticket: "友").Client;
        (int c, NetClient pc) = net.Join("", "10.0.0.1", ticket: "我");
        ulong token = pc.Token;

        NetClient phone = net.Join("", "10.0.0.2", ticket: "我").Client;
        Assert.Equal((NetState.Rejected, RejectReason.Moved), (pc.State, pc.Rejection));
        Assert.Equal(NetState.Lobby, phone.State);
        Assert.Equal(["友", "我"], friend.Lobby!.Seats.Select(s => s.Name));
        net.Tick(20);
        Assert.Contains(c, net.Kicked);
        Assert.Equal(2, net.Rooms.HumanCount);

        // 先前那台睡著、醒來才重連也搶不回去；自己這台斷線重連照常
        Assert.NotEqual(token, phone.Token);
        NetClient again = net.Join("", "10.0.0.2", phone.Token, ticket: "我").Client;
        Assert.Equal((NetState.Lobby, phone.Token), (again.State, again.Token));
        Assert.NotEqual(NetState.Rejected, phone.State);
    }
}
