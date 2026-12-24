using Luckfall.Shared;

namespace Luckfall.Tests;

public class RoomTests
{
    private sealed class Lan
    {
        public readonly Dictionary<int, NetClient> Clients = [];
        public readonly List<int> Kicked = [];
        public readonly RoomDirectory Rooms;
        private int _next = 1;

        public Lan(int maxRooms, HostConfig? config = null) => Rooms = new(config ?? new(), maxRooms, 3)
        {
            Send = (c, packet, _) => { if (Clients.TryGetValue(c, out NetClient? client)) client.Receive(packet); },
            Kick = c => { Kicked.Add(c); Clients.Remove(c); Rooms!.Disconnected(c); },
        };

        public (int Connection, NetClient Client) Join(string room = "", ulong token = 0)
        {
            int c = _next++;
            var client = new NetClient($"客{c}", token, Profession.Commoner, room) { Send = (p, _) => Rooms.Receive(c, p) };
            Clients[c] = client;
            Rooms.Connected(c);
            client.Connected();
            return (c, client);
        }

        public void Leave(int connection) { Clients.Remove(connection); Rooms.Disconnected(connection); }
        public void Tick(int n) { for (int i = 0; i < n; i++) Rooms.Tick(); }
    }

    [Fact]
    public void Quick_match_fills_one_room_before_opening_another()
    {
        var lan = new Lan(3);
        List<NetClient> all = [.. Enumerable.Range(0, 9).Select(_ => lan.Join().Client)];
        Assert.Equal(2, lan.Rooms.RoomCount);
        Assert.Single(all.Take(8).Select(c => c.Lobby!.Room).Distinct());
        Assert.NotEqual(all[0].Lobby!.Room, all[8].Lobby!.Room);
    }

    [Fact]
    public void Same_code_meets_in_one_room_and_strangers_stay_out()
    {
        var lan = new Lan(5);
        NetClient a = lan.Join("abc").Client, stranger = lan.Join().Client, b = lan.Join(" ABC!").Client;
        Assert.Equal("ABC", a.Lobby!.Room);
        Assert.Equal(["客1", "客3"], a.Lobby.Seats.Select(s => s.Name));
        Assert.Equal("ABC", b.Lobby!.Room);
        Assert.Single(stranger.Lobby!.Seats);
        // 公開房也能用畫面上的房號找到
        Assert.Equal(stranger.Lobby.Room, lan.Join(stranger.Lobby.Room).Client.Lobby!.Room);
    }

    [Fact]
    public void Lan_host_with_a_single_room_ignores_codes()
    {
        var lan = new Lan(1);
        lan.Join();
        Assert.Equal(2, lan.Join("別間").Client.Lobby!.Seats.Length);
    }

    [Fact]
    public void Rooms_run_independently()
    {
        var lan = new Lan(2);
        NetClient a = lan.Join("A").Client, b = lan.Join("B").Client;
        a.SetReady(true);
        lan.Tick(5);
        Assert.Equal(NetState.Playing, a.State);
        Assert.Equal(NetState.Lobby, b.State);
    }

    [Fact]
    public void Server_out_of_rooms_or_wrong_version_is_refused_and_disconnected()
    {
        var lan = new Lan(2);
        lan.Join("A");
        lan.Join("B");
        (int c, NetClient full) = lan.Join("C");
        Assert.Equal((NetState.Rejected, RejectReason.Full), (full.State, full.Rejection));
        var old = new NetClient("舊", 0) { Send = (_, _) => { } };
        lan.Clients[99] = old;
        lan.Rooms.Connected(99);
        lan.Rooms.Receive(99, Wire.Write(MessageKind.Hello, w => w.Write((byte)1)));
        Assert.Equal(RejectReason.WrongVersion, old.Rejection);
        lan.Tick(20);
        Assert.Contains(c, lan.Kicked);
        Assert.Contains(99, lan.Kicked);
        Assert.Equal(2, lan.Rooms.RoomCount);
    }

    [Fact]
    public void Silent_and_garbage_connections_never_open_a_room()
    {
        var lan = new Lan(1);
        lan.Rooms.Connected(1);
        lan.Rooms.Receive(1, []);
        lan.Rooms.Receive(1, [1, Wire.Version, 5]);
        lan.Rooms.Receive(1, [(byte)MessageKind.Ready, 1]);
        Assert.Equal(2, lan.Rooms.BadPackets);
        lan.Tick(5 * MatchConfig.TickRate);
        Assert.Equal([1], lan.Kicked);
        Assert.Equal(0, lan.Rooms.RoomCount);
    }

    [Fact]
    public void Dropped_player_finds_the_same_room_again_then_empty_rooms_close()
    {
        var lan = new Lan(4);
        (int c, NetClient a) = lan.Join("家");
        lan.Join(); // 另一間公開房
        a.SetReady(true);
        lan.Tick(5);
        int seat = a.LocalId;
        lan.Leave(c);
        lan.Tick(100);
        (int again, NetClient back) = lan.Join("", a.Token); // 沒填房號，只靠憑證
        Assert.Equal((NetState.Playing, seat), (back.State, back.LocalId));
        lan.Leave(again);
        lan.Tick(RoomDirectory.KeepEmptyTicks + 1);
        Assert.Equal(1, lan.Rooms.RoomCount);
    }
}
