using Luckfall.Shared;

namespace Luckfall.Tests;

/// <summary>大廳的等待室：大家走動的樣子由伺服器轉給其他人。</summary>
public class YardTests
{
    private readonly Dictionary<int, NetClient> _clients = [];
    private readonly List<(int Connection, bool Reliable, MessageKind Kind)> _sent = [];
    private readonly MatchHost _host;

    public YardTests() => _host = new(new() { MapIndex = 0, Match = new() { CountdownTicks = 5, MatchTicks = 60 }, Start = LobbyStart.HostReady }, 5)
    {
        Send = (c, packet, reliable) => { _sent.Add((c, reliable, (MessageKind)packet[0])); _clients.GetValueOrDefault(c)?.Receive(packet); },
        Kick = _ => { },
    };

    private NetClient Join()
    {
        int c = _clients.Count + 1;
        var client = new NetClient($"客{c}", 0, Profession.Commoner) { Send = (p, _) => _host.Receive(c, p) };
        _clients[c] = client;
        _host.Connected(c);
        client.Connected();
        return client;
    }

    private void Tick(int n) { for (int i = 0; i < n; i++) { _host.Tick(); foreach (NetClient c in _clients.Values) c.Step(Buttons.None); } }

    private static int IdOf(NetClient client) => client.Lobby!.Seats[client.Lobby.LocalSeat].Id;

    [Fact]
    public void Everyone_sees_where_the_others_walked()
    {
        NetClient a = Join(), b = Join();
        Tick(2);
        Assert.NotEqual(IdOf(a), IdOf(b));
        var walked = new Stroll(0, new(200.5f, 150.25f), new(-130, 40), -1, false);
        a.Stroll(walked);
        Tick(Yard.SendEvery);
        Stroll seen = Assert.Single(b.Yard);
        Assert.Equal(walked with { Id = IdOf(a) }, seen);
        Assert.Equal(seen, Assert.Single(a.Yard));
        // 位置走不可靠的通道，漏掉一個下一個就補上
        Assert.Contains(_sent, s => s is { Kind: MessageKind.Yard, Reliable: false });
    }

    [Fact]
    public void Someone_new_sees_where_the_others_stand()
    {
        NetClient a = Join();
        Tick(2);
        a.Stroll(new(0, new(120, 100), default, 1, true));
        Tick(10);
        NetClient late = Join();
        Tick(Yard.SendEvery);
        Assert.Equal(IdOf(a), Assert.Single(late.Yard).Id);
    }

    [Fact]
    public void Nothing_is_sent_while_nobody_moves()
    {
        Join();
        Join();
        Tick(30);
        // 有人進來時會送一次，之後沒人走動就不再送
        int sent = _sent.Count(s => s.Kind == MessageKind.Yard);
        Tick(30);
        Assert.Equal(sent, _sent.Count(s => s.Kind == MessageKind.Yard));
    }

    [Fact]
    public void Standing_host_still_counts_as_away()
    {
        const int Wait = 60;
        var host = new MatchHost(new() { MapIndex = 0, Start = LobbyStart.HostReady, HostWaitTicks = Wait, LobbyTicks = 10 * MatchConfig.TickRate }, 5)
        {
            Send = (c, packet, _) => _clients.GetValueOrDefault(c)?.Receive(packet), Kick = _ => { },
        };
        var boss = new NetClient("房主", 0, Profession.Commoner) { Send = (p, _) => host.Receive(1, p) };
        var guest = new NetClient("客人", 0, Profession.Commoner) { Send = (p, _) => host.Receive(2, p) };
        (_clients[1], _clients[2]) = (boss, guest);
        host.Connected(1); boss.Connected();
        host.Connected(2); guest.Connected();
        host.Tick();
        guest.SetReady(true);
        // 房主站在等待室裡，位置每秒重送一次
        for (int i = 0; i < Wait + 5; i++)
        {
            if (i % MatchConfig.TickRate == 0) boss.Stroll(new(0, new(100, 100), default, 1, true));
            host.Tick();
        }
        Assert.True(guest.Lobby!.SecondsLeft > 0);
    }

    [Fact]
    public void Wild_positions_stay_inside_the_yard()
    {
        NetClient a = Join(), b = Join();
        Tick(2);
        a.Stroll(new(0, new(float.NaN, 99999), new(float.PositiveInfinity, -99999), 5, true));
        Tick(Yard.SendEvery);
        Stroll seen = Assert.Single(b.Yard);
        Assert.InRange(seen.Pos.X, 0, Yard.Map.Width * ArenaMap.TileSize);
        Assert.InRange(seen.Pos.Y, 0, Yard.Map.Height * ArenaMap.TileSize);
        Assert.InRange(seen.Vel.X, -600, 600);
        Assert.InRange(seen.Vel.Y, -600, 600);
        Assert.Equal(1, seen.Facing);
    }

    [Fact]
    public void Walking_stops_when_the_match_starts_and_everyone_starts_over_after()
    {
        NetClient a = Join(), b = Join();
        Tick(2);
        a.Stroll(new(0, new(100, 100), default, 1, true));
        Tick(Yard.SendEvery);
        a.SetReady(true);
        b.SetReady(true);
        Tick(2);
        Assert.Equal(NetState.Playing, b.State);
        Assert.Empty(b.Yard);
        // 對局中送來的不理
        a.Stroll(new(0, new(50, 50), default, 1, true));
        int before = _sent.Count(s => s.Kind == MessageKind.Yard);
        Tick(5 * MatchConfig.TickRate);
        Assert.Equal(before, _sent.Count(s => s.Kind == MessageKind.Yard));
    }

    [Fact]
    public void Seat_number_stays_when_someone_earlier_leaves()
    {
        NetClient a = Join(), b = Join();
        Tick(2);
        int id = IdOf(b);
        _host.Disconnected(1);
        _clients.Remove(1);
        Tick(2);
        Assert.Equal(id, IdOf(b));
        Assert.Equal(0, b.Lobby!.LocalSeat);
        _ = a;
    }

    [Fact]
    public void Yard_has_room_for_everyone_and_the_mat_is_on_the_floor()
    {
        Assert.True(Yard.Map.PlayerSpawns.Count >= 4);
        // 出生點不在紅毯上，不然一進來就準備好了
        Assert.All(Yard.Map.PlayerSpawns, p => Assert.False(Yard.OnMat(p, true)));
        Assert.True(Yard.OnMat(new((Yard.MatLeft + Yard.MatRight) / 2, Yard.MatFloor), true));
        Assert.False(Yard.OnMat(new((Yard.MatLeft + Yard.MatRight) / 2, Yard.MatFloor), false));
        Assert.Equal(Tile.Solid, Yard.Map.At((int)(Yard.MatLeft / ArenaMap.TileSize), (int)(Yard.MatFloor / ArenaMap.TileSize)));
        Assert.Equal(Tile.Empty, Yard.Map.At((int)(Yard.MatLeft / ArenaMap.TileSize), (int)(Yard.MatFloor / ArenaMap.TileSize) - 1));
        // 站在出生點上不會掉下去，也不會卡在牆裡
        foreach (Vec2 spawn in Yard.Map.PlayerSpawns)
        {
            var s = new MotionState { Pos = spawn, Facing = 1 };
            for (int i = 0; i < 30; i++) PlayerMotion.Step(ref s, Buttons.None, Yard.Map);
            Assert.True(s.OnGround);
            Assert.Equal(spawn, s.Pos);
        }
    }
}
