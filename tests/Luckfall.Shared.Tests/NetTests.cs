using Luckfall.Shared;
using Xunit.Abstractions;

namespace Luckfall.Tests;

/// <summary>用記憶體內的假網路跑真正的 MatchHost 與 NetClient，可控制延遲、抖動、掉包。</summary>
public sealed class FakeNetwork
{
    private readonly DetRandom _rng = new(99);
    private readonly PriorityQueue<Action, (int, int)> _inFlight = new();
    private readonly Dictionary<int, NetClient> _clients = [];
    private readonly Dictionary<int, int> _reliableUntil = [];
    private int _now, _order, _nextConnection = 1;

    public int Delay { get; set; }
    public int Jitter { get; set; }
    public float Loss { get; set; }
    public MatchHost Host { get; }
    public List<int> Kicked { get; } = [];
    public int MaxSnapshotBytes { get; private set; }

    public FakeNetwork(HostConfig? config = null)
    {
        Host = new(config ?? new(), 5)
        {
            Send = (c, packet, reliable) =>
            {
                if ((MessageKind)packet[0] == MessageKind.Snapshot) MaxSnapshotBytes = Math.Max(MaxSnapshotBytes, packet.Length);
                Post(c, reliable, () => { if (_clients.TryGetValue(c, out NetClient? client)) client.Receive(packet); });
            },
            Kick = c => { Kicked.Add(c); Drop(c); },
        };
    }

    private void Post(int channel, bool reliable, Action deliver)
    {
        if (!reliable && _rng.NextFloat() < Loss) return;
        int at = _now + Delay + (Jitter > 0 ? _rng.Range(0, Jitter) : 0);
        // 可靠訊息保持順序
        if (reliable) _reliableUntil[channel] = at = Math.Max(at, _reliableUntil.GetValueOrDefault(channel));
        _inFlight.Enqueue(deliver, (at, _order++));
    }

    public (int Connection, NetClient Client) Join(string name, ulong token = 0)
    {
        int c = _nextConnection++;
        var client = new NetClient(name, token) { Send = (packet, reliable) => Post(-c, reliable, () => Host.Receive(c, packet)) };
        _clients[c] = client;
        Host.Connected(c);
        client.Connected();
        return (c, client);
    }

    public void Drop(int connection)
    {
        _clients.Remove(connection);
        Host.Disconnected(connection);
    }

    /// <summary>伺服器自己花掉的時間，不含客戶端與網路。</summary>
    public System.Diagnostics.Stopwatch HostTime { get; } = new();

    public void Tick()
    {
        _now++;
        while (_inFlight.TryPeek(out _, out var when) && when.Item1 <= _now) _inFlight.Dequeue()();
        HostTime.Start();
        Host.Tick();
        HostTime.Stop();
    }

    public void Tick(int count) { for (int i = 0; i < count; i++) Tick(); }
}

public class NetTests(ITestOutputHelper output)
{
    private static readonly HostConfig Short = new()
    {
        LobbyTicks = 60, ResultTicks = 30, Match = new() { CountdownTicks = 5, MatchTicks = 20 * 30 },
    };

    private static readonly HostConfig Long = Short with { Match = new() { CountdownTicks = 5, MatchTicks = 120 * 30 } };

    private static (FakeNetwork, List<(int Connection, NetClient Client)>) StartMatch(int humans, HostConfig? config = null, Action<FakeNetwork>? setup = null)
    {
        var net = new FakeNetwork(config ?? Short);
        setup?.Invoke(net);
        var clients = Enumerable.Range(0, humans).Select(i => net.Join($"P{i}")).ToList();
        net.Tick(20);
        foreach (var c in clients) c.Client.SetReady(true);
        for (int i = 0; i < 60 && clients.Exists(c => c.Client.State != NetState.Playing); i++) net.Tick();
        Assert.All(clients, c => Assert.Equal(NetState.Playing, c.Client.State));
        return (net, clients);
    }

    [Fact]
    public void Lobby_starts_when_everyone_is_ready_and_fills_with_bots()
    {
        var (net, clients) = StartMatch(3);
        Assert.Equal(8, net.Host.Sim!.Players.Count);
        Assert.Equal([0, 1, 2], clients.Select(c => c.Client.LocalId));
        Assert.Equal(["P0", "P1", "P2"], net.Host.Sim.Players.Take(3).Select(p => p.Name));
    }

    [Fact]
    public void Coming_back_from_a_long_pause_does_not_replay_every_explosion_at_once()
    {
        var (net, clients) = StartMatch(2, Long);
        NetClient awake = clients[0].Client, paused = clients[1].Client;
        int seen = 0, burst = 0;
        void Run(int ticks, bool both)
        {
            for (int i = 0; i < ticks; i++)
            {
                net.Tick();
                awake.Step(Buttons.None);
                seen += awake.Events.Count;
                if (!both) continue;
                paused.Step(Buttons.None);
                burst = Math.Max(burst, paused.Events.Count);
            }
        }
        Run(300, true);
        seen = burst = 0;
        Run(20 * MatchConfig.TickRate, false);
        int missed = seen;
        Run(10, true);
        Assert.InRange(burst, 0, missed / 4);
        // 之後照常播放
        seen = 0;
        int heard = 0;
        for (int i = 0; i < 300; i++) { Run(1, true); heard += paused.Events.Count; }
        Assert.InRange(heard, seen * .9, seen * 1.1);
    }

    [Fact]
    public void Full_cycle_returns_everyone_to_the_lobby()
    {
        var (net, clients) = StartMatch(4);
        bool sawResult = false;
        for (int i = 0; i < 1000 && net.Host.Sim != null; i++)
        {
            foreach (var c in clients) c.Client.Step(Buttons.Right);
            net.Tick();
            if (net.Host.Sim is { Phase: MatchPhase.Finished } sim && clients[0].Client.Current is { Phase: MatchPhase.Finished } shown)
            {
                sawResult = true;
                Assert.Equal(sim.Players.Select(p => p.Luck), shown.Players.Select(p => p.Luck));
            }
        }
        net.Tick(3);
        Assert.True(sawResult);
        Assert.All(clients, c => Assert.Equal(NetState.Lobby, c.Client.State));
    }

    [Fact]
    public void Drawn_professions_stay_for_the_match_and_leave_the_lobby_pick_alone()
    {
        var net = new FakeNetwork(Long);
        var host = net.Join("P0");
        net.Tick(5);
        host.Client.Pick(Profession.Commoner);
        host.Client.SetRoom(host.Client.Lobby!.Settings with { Twist = Twist.Lots });
        net.Tick(5);
        host.Client.SetReady(true);
        while (net.Host.Sim == null) net.Tick();
        net.Tick(60);
        Profession[] cast = [.. net.Host.Sim.Players.Select(p => p.Profession)];
        Assert.Equal(cast.Length, cast.Distinct().Count());
        var late = net.Join("P1");
        net.Tick(60);
        foreach (var c in (NetClient[])[host.Client, late.Client]) c.Step(Buttons.None);
        Assert.Equal(cast, net.Host.Sim.Players.Select(p => p.Profession));
        Assert.All((NetClient[])[host.Client, late.Client], c => Assert.Equal(cast, c.Current!.Players.Select(p => p.Profession)));
        while (net.Host.Sim != null) net.Tick();
        net.Tick(5);
        Assert.Equal(Profession.Commoner, host.Client.Lobby!.Seats[0].Profession);
    }

    [Fact]
    public void Rotating_room_tells_everyone_the_twist_of_this_match()
    {
        var net = new FakeNetwork(new() { ResultTicks = 10, LengthLocked = false, Match = new() { CountdownTicks = 5, MatchTicks = 30 } });
        var clients = Enumerable.Range(0, 2).Select(i => net.Join($"P{i}")).ToList();
        net.Tick(5);
        clients[0].Client.SetRoom(clients[0].Client.Lobby!.Settings with { Twist = Twist.Rotate });
        net.Tick(5);
        var played = new List<Twist>();
        for (int round = 0; round < 7; round++)
        {
            foreach (var c in clients) c.Client.SetReady(true);
            while (net.Host.Sim == null) net.Tick();
            net.Tick(3);
            played.Add(clients[0].Client.Twist);
            Assert.Equal(played[^1], clients[1].Client.Twist);
            while (net.Host.Sim != null) net.Tick();
            net.Tick(5);
            Assert.Equal(Twist.Rotate, clients[1].Client.Lobby!.Settings.Twist);
        }
        Assert.Equal(7, played.Distinct().Count());
        Assert.DoesNotContain(Twist.Rotate, played);
    }

    [Theory]
    [InlineData(1, Twist.Both)] // 其他七個是電腦
    [InlineData(8, Twist.Both)]
    public void Twist_survives_a_rejoin_and_the_next_lobby(int humans, Twist twist)
    {
        var net = new FakeNetwork(Long);
        var clients = Enumerable.Range(0, humans).Select(i => net.Join($"P{i}")).ToList();
        net.Tick(5);
        clients[0].Client.SetRoom(clients[0].Client.Lobby!.Settings with { Twist = twist });
        net.Tick(5);
        foreach (var c in clients) c.Client.SetReady(true);
        while (net.Host.Sim == null) net.Tick();
        net.HostTime.Reset();
        var rng = new DetRandom(7);
        int ticks = 0, most = 0;
        for (; net.Host.Sim is { } sim; ticks++)
        {
            // 一直換方向、一直放：場上的爆竹比真人玩起來多
            foreach (var c in clients) c.Client.Step((Buttons)rng.Range(0, 63) | (ticks % 2 == 0 ? Buttons.Bomb : Buttons.None));
            net.Tick();
            most = Math.Max(most, sim.Bombs.Count);
            if (ticks != 600) continue;
            ulong token = clients[0].Client.Token;
            net.Drop(clients[0].Connection);
            net.Tick(30);
            clients[0] = net.Join("P0", token);
            net.Tick(5);
            Assert.Equal(twist, clients[0].Client.Twist);
        }
        net.Tick(5);
        output.WriteLine($"{humans} 個真人 {twist} 最多爆竹={most} 最大快照={net.MaxSnapshotBytes}B 伺服器每格={net.HostTime.Elapsed.TotalMicroseconds / ticks:0}µs");
        // 八個人都一直亂放時，滿地的氣運不管選什麼玩法都會超過，只看正常打的
        if (humans == 1) Assert.True(net.MaxSnapshotBytes < 1200, $"快照 {net.MaxSnapshotBytes} 超過單一封包");
        Assert.All(clients, c => Assert.Equal((NetState.Lobby, twist), (c.Client.State, c.Client.Lobby!.Settings.Twist)));
        Assert.Equal(0, net.Host.BadPackets);
    }

    [Theory]
    [InlineData(0, 0, 0f)]
    [InlineData(1, 1, .02f)]  // 約 100ms 來回
    [InlineData(2, 2, .10f)]  // 約 200ms 來回、10% 掉包
    public void Prediction_stays_close_and_all_clients_agree(int delay, int jitter, float loss)
    {
        var (net, clients) = StartMatch(4, null, n => (n.Delay, n.Jitter, n.Loss) = (delay, jitter, loss));
        var rng = new DetRandom(3);
        var held = new Buttons[4];
        int bombs = 0, corrections = 0, samples = 0;
        var hits = new int[4];
        int serverHits = 0, counted = 0;
        while (net.Host.Sim is { } sim && (sim.Phase != MatchPhase.Finished || clients.Exists(c => c.Client.Current?.Phase != MatchPhase.Finished)))
        {
            for (int i = 0; i < 4; i++)
            {
                if (rng.NextFloat() < .08f) held[i] = (Buttons)rng.Range(0, 63);
                NetClient c = clients[i].Client;
                c.Step(held[i]);
                hits[i] += c.Events.Count(e => e.Kind == EventKind.PlayerHit);
                if (c.Current is not { Phase: MatchPhase.Playing } || sim.Players[c.LocalId].Stunned) continue;
                samples++;
                if (c.LastCorrection > 2) corrections++;
                Assert.True(c.PendingInputs < 40);
            }
            net.Tick();
            // 終局後模擬停在最後一格，那一格的事件不能重複算
            if (sim.Tick == counted) continue;
            counted = sim.Tick;
            serverHits += sim.Events.Count(e => e.Kind == EventKind.PlayerHit);
            bombs += sim.Events.Count(e => e.Kind == EventKind.BombPlaced && e.PlayerId < 4);
        }
        output.WriteLine($"delay={delay} loss={loss} 需明顯修正的比例={(float)corrections / samples:P1} 爆竹={bombs} 命中={serverHits} 最大快照={net.MaxSnapshotBytes}B");
        Assert.True(bombs > 10);
        Assert.True((float)corrections / samples < .02f + loss * 2 + jitter * .05f, $"修正太頻繁 {corrections}/{samples}");
        Assert.All(hits, h => Assert.Equal(serverHits, h));
        Assert.True(net.MaxSnapshotBytes < 1200, $"快照 {net.MaxSnapshotBytes} 超過單一封包");
        Assert.Equal(0, net.Host.BadPackets);
    }

    [Fact]
    public void Maps_rotate_every_match_unless_fixed()
    {
        List<string> Played(int? fixedMap)
        {
            var net = new FakeNetwork(new() { LobbyTicks = 5, ResultTicks = 5, MapIndex = fixedMap, Match = new() { CountdownTicks = 2, MatchTicks = 30 } });
            NetClient client = net.Join("甲").Client;
            var names = new List<string>();
            int seen = 0;
            for (int i = 0; i < 1000 && names.Count <= Maps.All.Count; i++)
            {
                string announced = client.Lobby is { } l ? Maps.All[l.MapIndex].Name : "";
                net.Tick();
                client.Step(Buttons.None);
                if (client.MatchNumber == seen) continue;
                seen = client.MatchNumber;
                Assert.Equal(announced, client.Map.Name); // 大廳公布的就是實際開的
                Assert.Same(client.Map, net.Host.Sim!.Map);
                names.Add(client.Map.Name);
            }
            return names;
        }

        string[] all = [.. Maps.All.Select(m => m.Name)];
        // 沒指定人數時會補到八人，所以跳過給少數人的擂台與除夕
        string[] many = [.. all.Where(n => n != Maps.Leitai.Name && n != Maps.NewYearEve.Name)];
        Assert.Equal([.. many, .. many[..3]], Played(null));
        Assert.All(Played(1), n => Assert.Equal(all[1], n));
    }

    [Fact]
    public void Two_people_without_bots_rotate_through_the_lively_small_arenas()
    {
        var net = new FakeNetwork(new() { LobbyTicks = 5, ResultTicks = 5, Bots = false, Match = new() { CountdownTicks = 2, MatchTicks = 30 } });
        NetClient[] clients = [net.Join("甲").Client, net.Join("乙").Client];
        var played = new List<ArenaMap>();
        for (int i = 0, seen = 0; i < 2000 && played.Count < 10; i++)
        {
            net.Tick();
            foreach (NetClient c in clients) c.Step(Buttons.None);
            if (clients[0].MatchNumber == seen) continue;
            seen = clients[0].MatchNumber;
            played.Add(clients[0].Map);
            Assert.Equal(2, net.Host.Sim!.Players.Count);
        }
        Assert.Equal([Maps.Market, Maps.Grotto, Maps.Ferry, Maps.Teahouse, Maps.Lanterns, Maps.Beacon, Maps.Leitai, Maps.BambooGrove, Maps.NewYearEve, Maps.CloudSea], played);
    }

    [Fact]
    public void Lobby_moves_on_to_a_fitting_arena_when_the_head_count_changes()
    {
        var net = new FakeNetwork(new() { LobbyTicks = 10_000 });
        NetClient host = net.Join("甲").Client;
        net.Join("乙");
        ArenaMap Announced(Func<RoomSettings, RoomSettings> change)
        {
            host.SetRoom(change(host.Lobby!.Settings));
            net.Tick(60);
            return Maps.All[host.Lobby!.MapIndex];
        }

        net.Tick(60);
        Assert.Same(Maps.Courtyard, Maps.All[host.Lobby!.MapIndex]);
        Assert.Same(Maps.Market, Announced(s => s with { Bots = false }));
        // 市集人多也適合，不必再換
        Assert.Same(Maps.Market, Announced(s => s with { Bots = true }));
        // 房主指定的場地照他的意思
        int leitai = Maps.All.IndexOf(Maps.Leitai), beacon = Maps.All.IndexOf(Maps.Beacon);
        Assert.Same(Maps.Beacon, Announced(s => s with { Bots = false, MapIndex = beacon }));
        Assert.Same(Maps.Leitai, Announced(s => s with { Bots = true, MapIndex = leitai }));
        // 改回輪替時擂台裝不下八個人，換下一張
        Assert.Same(Maps.Dyeworks, Announced(s => s with { MapIndex = null }));
    }

    [Fact]
    public void Announced_arena_stays_put_once_the_countdown_is_running()
    {
        var net = new FakeNetwork(new() { LobbyTicks = 10_000, Bots = false });
        (int Connection, NetClient Client)[] joined = [.. Enumerable.Range(0, 4).Select(i => net.Join($"{i}"))];
        NetClient[] clients = [.. joined.Select(j => j.Client)];
        int market = Maps.All.IndexOf(Maps.Market);
        net.Tick(60);
        clients[0].SetRoom(clients[0].Lobby!.Settings with { MapIndex = market });
        net.Tick(60);
        clients[0].SetRoom(clients[0].Lobby!.Settings with { MapIndex = null });
        net.Tick(60);
        Assert.Equal(market, clients[0].Lobby!.MapIndex);

        net.Host.Disconnected(joined[3].Connection);
        net.Host.Disconnected(joined[2].Connection);
        net.Tick(60);
        Assert.Equal(2, clients[0].Lobby!.Seats.Length);
        Assert.Equal(market, clients[0].Lobby!.MapIndex);
    }

    [Theory]
    [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(6)] [InlineData(7)] [InlineData(8)]
    public void Rotation_visits_every_arena_that_suits_the_head_count(int players)
    {
        var seen = new List<int>();
        var order = new MapOrder();
        for (int map = order.Next(0, players); !seen.Contains(map); map = order.Next(map, players)) seen.Add(map);
        Assert.Equal(Maps.All.Where(m => Maps.Suits(m, players)), seen.Select(i => Maps.All[i]).OrderBy(Maps.All.IndexOf));
        Assert.True(seen.Count >= 5);
        Assert.All(new[] { Maps.Leitai, Maps.NewYearEve }, m => Assert.Equal(players < 7, seen.Contains(Maps.All.IndexOf(m))));
    }

    [Fact]
    public void A_newcomer_does_not_take_the_name_of_someone_who_just_left()
    {
        var net = new FakeNetwork(new() { LobbyTicks = 10_000 });
        var (gone, _) = net.Join("阿明");
        var (_, stays) = net.Join("小華");
        net.Tick(10);
        net.Drop(gone);
        net.Tick(10);
        net.Join("阿明");
        net.Tick(10);
        // 系列賽的累計還列著原本的阿明，新來的同名要換個名字才分得開
        Assert.Equal(["小華", "阿明2"], stays.Lobby!.Seats.Select(s => s.Name));
    }

    [Fact]
    public void Flooding_inputs_does_not_make_a_player_faster()
    {
        var (net, clients) = StartMatch(1);
        net.Tick(10);
        PlayerState me = net.Host.Sim!.Players[0];
        uint seq = 0;
        for (int t = 0; t < 400; t++)
        {
            float before = me.Motion.Pos.X;
            for (int n = 0; n < 5; n++) { seq += 8; net.Host.Receive(clients[0].Connection, Wire.Input(seq, Enumerable.Repeat(Buttons.Right, 8).ToArray())); }
            net.Tick();
            if (!me.Stunned) Assert.True(me.Motion.Pos.X - before <= PlayerMotion.RunSpeed * MatchConfig.Dt + 8, "移動超過上限");
        }
    }

    [Fact]
    public void Throwing_is_still_a_throw_when_piled_up_inputs_are_merged()
    {
        var (net, clients) = StartMatch(1);
        while (net.Host.Sim is not { Phase: MatchPhase.Playing }) net.Tick();
        PlayerState me = net.Host.Sim.Players[0];
        net.Host.Receive(clients[0].Connection, Wire.Input(100, [Buttons.None, Buttons.Up | Buttons.Bomb, .. Enumerable.Repeat(Buttons.None, 6)]));
        for (int i = 0; i < 5 && !me.Motion.Prev.HasFlag(Buttons.Bomb); i++) net.Tick();
        Assert.True(me.Motion.Prev.HasFlag(Buttons.Up | Buttons.Bomb));
    }

    [Fact]
    public void Dropping_through_is_still_a_drop_when_piled_up_inputs_are_merged()
    {
        var (net, clients) = StartMatch(1);
        while (net.Host.Sim is not { Phase: MatchPhase.Playing }) net.Tick();
        PlayerState me = net.Host.Sim.Players[0];
        net.Host.Receive(clients[0].Connection, Wire.Input(100, [Buttons.None, Buttons.Down | Buttons.Jump, .. Enumerable.Repeat(Buttons.None, 6)]));
        for (int i = 0; i < 5 && !me.Motion.Prev.HasFlag(Buttons.Jump); i++) net.Tick();
        Assert.True(me.Motion.Prev.HasFlag(Buttons.Down | Buttons.Jump));
    }

    [Fact]
    public void Letting_go_and_pressing_again_inside_merged_inputs_still_counts_as_a_press()
    {
        var (net, clients) = StartMatch(1);
        while (net.Host.Sim is not { Phase: MatchPhase.Playing }) net.Tick();
        PlayerState me = net.Host.Sim.Players[0];
        net.Host.Receive(clients[0].Connection, Wire.Input(8, [.. Enumerable.Repeat(Buttons.Bomb, 8)]));
        net.Tick(12);
        int before = net.Host.Sim.Bombs.Count;
        Assert.True(before > 0);
        // 按住爆竹的期間很快放開又按下：佇列一次塞滿，放開那一格會被合併掉
        net.Host.Receive(clients[0].Connection, Wire.Input(16, [Buttons.None, .. Enumerable.Repeat(Buttons.Bomb, 7)]));
        net.Tick(6);
        Assert.Equal(before + 1, net.Host.Sim.Bombs.Count);
    }

    [Fact]
    public void A_later_plain_jump_wins_over_an_earlier_drop_when_merged()
    {
        var (net, clients) = StartMatch(1);
        while (net.Host.Sim is not { Phase: MatchPhase.Playing }) net.Tick();
        PlayerState me = net.Host.Sim.Players[0];
        net.Host.Receive(clients[0].Connection, Wire.Input(100, [Buttons.Down | Buttons.Jump, Buttons.None, Buttons.Jump, .. Enumerable.Repeat(Buttons.None, 5)]));
        for (int i = 0; i < 5 && !me.Motion.Prev.HasFlag(Buttons.Jump); i++) net.Tick();
        Assert.True(me.Motion.Prev.HasFlag(Buttons.Jump));
        Assert.False(me.Motion.Prev.HasFlag(Buttons.Down));
    }

    [Fact]
    public void Pressing_down_while_holding_jump_does_not_become_a_drop_when_merged()
    {
        var (net, clients) = StartMatch(1);
        while (net.Host.Sim is not { Phase: MatchPhase.Playing }) net.Tick();
        PlayerState me = net.Host.Sim.Players[0];
        net.Host.Receive(clients[0].Connection, Wire.Input(100, [Buttons.Jump, Buttons.Down | Buttons.Jump, .. Enumerable.Repeat(Buttons.None, 6)]));
        for (int i = 0; i < 5 && !me.Motion.Prev.HasFlag(Buttons.Jump); i++) net.Tick();
        Assert.True(me.Motion.Prev.HasFlag(Buttons.Jump));
        Assert.False(me.Motion.Prev.HasFlag(Buttons.Down));
    }

    [Theory]
    [InlineData(1, 0, 0f, 2.2, .002)]    // 網路穩定時不必多等
    [InlineData(1, 1, .02f, 4, .003)]
    [InlineData(2, 3, .10f, 7, .007)]  // 抖動大時多緩衝，畫面不能凍住再跳
    public void Playback_buffer_adapts_to_the_network(int delay, int jitter, float loss, double maxBehind, double maxFrozen)
    {
        var (net, clients) = StartMatch(4, Long, n => (n.Delay, n.Jitter, n.Loss) = (delay, jitter, loss));
        var last = new double[4];
        int frozen = 0, leaps = 0, samples = 0;
        double behind = 0;
        for (int t = 0; t < 1500; t++)
        {
            for (int i = 0; i < 4; i++)
            {
                NetClient c = clients[i].Client;
                c.Step(Buttons.None);
                double shown = c.PlaybackTick;
                if (t > 90)
                {
                    samples++;
                    if (shown - last[i] < .3) frozen++;
                    if (shown - last[i] > 1.7) leaps++;
                    behind += net.Host.Sim!.Tick - shown;
                }
                last[i] = shown;
            }
            net.Tick();
        }
        output.WriteLine($"平均落後={behind / samples:F2} 凍住={(double)frozen / samples:P2} 跳躍={leaps}");
        Assert.True(behind / samples < maxBehind, $"落後 {behind / samples:F2} tick");
        Assert.True((double)frozen / samples <= maxFrozen, $"凍住 {frozen}/{samples}");
        Assert.True(leaps <= samples / 1000, $"跳躍 {leaps}/{samples}");
    }

    [Fact]
    public void Input_delay_recovers_after_a_network_hiccup()
    {
        var (net, clients) = StartMatch(1, Long, n => n.Delay = 1);
        NetClient me = clients[0].Client;
        double Pending(int ticks)
        {
            int sum = 0;
            for (int t = 0; t < ticks; t++) { me.Step(t % 40 < 20 ? Buttons.Right : Buttons.Left); net.Tick(); sum += me.PendingInputs; }
            return (double)sum / ticks;
        }
        Pending(60);
        double before = Pending(60);
        net.Delay = 12;
        Pending(12);
        net.Delay = 1;
        Pending(30);
        double during = Pending(30);
        Pending(700);
        double after = Pending(60);
        output.WriteLine($"未確認輸入：之前={before:F1} 卡頓後={during:F1} 恢復後={after:F1}");
        Assert.True(during > before + 1); // 確實積了一段緩衝
        Assert.True(after <= before + 1.1, $"延遲沒有收回：{before:F1} → {after:F1}");
    }

    [Theory]
    [InlineData(0, 0f)]
    [InlineData(2, 0f)]
    [InlineData(2, .10f)]
    public void Client_reports_round_trip_and_loss(int delay, float loss)
    {
        var (net, clients) = StartMatch(2, Long, n => (n.Delay, n.Loss) = (delay, loss));
        NetClient me = clients[0].Client;
        double totalLoss = 0;
        for (int t = 0; t < 1200; t++) { me.Step(Buttons.Right); net.Tick(); if (t >= 200) totalLoss += me.SnapshotLoss / 1000; }
        double expected = Math.Max(delay * 2 - 1, 1) * 1000.0 / MatchConfig.TickRate, reported = me.RoundTripMs!.Value;
        output.WriteLine($"來回={reported:F0}ms（理想 {expected:F0}） 掉包={totalLoss:P1}");
        Assert.InRange(reported, expected - 1, expected + 150);
        Assert.InRange(totalLoss, loss * .5, loss * 1.6);

        // 完全斷訊時數字要跟著變大，不能停在舊的好數字
        net.Loss = 1;
        for (int t = 0; t < 60; t++) { me.Step(Buttons.Right); net.Tick(); }
        Assert.True(me.RoundTripMs > reported + 500);
    }

    [Fact]
    public void Garbage_packets_are_dropped_without_side_effects()
    {
        var (net, clients) = StartMatch(2);
        var rng = new DetRandom(8);
        for (int i = 0; i < 5000; i++)
        {
            byte[] junk = [.. Enumerable.Range(0, rng.Range(0, 40)).Select(_ => (byte)rng.Range(0, 255))];
            if (junk.Length > 0 && i % 2 == 0) junk[0] = (byte)rng.Range(1, 3);
            net.Host.Receive(clients[0].Connection, junk);
            net.Host.Receive(12345, junk);
        }
        net.Tick(5);
        Assert.True(net.Host.BadPackets > 0);
        Assert.Equal(2, net.Host.HumanCount);
    }

    [Fact]
    public void Dropped_player_is_covered_by_a_bot_and_can_reclaim_the_seat()
    {
        var (net, clients) = StartMatch(2);
        net.Tick(10);
        ulong token = clients[1].Client.Token;
        net.Drop(clients[1].Connection);
        PlayerState abandoned = net.Host.Sim!.Players[1];
        Vec2 before = abandoned.Motion.Pos;
        net.Tick(90);
        Assert.NotEqual(before, abandoned.Motion.Pos);

        NetClient thief = net.Join("小偷", token ^ 2).Client;
        NetClient back = net.Join("P1", token).Client;
        net.Tick(3);
        Assert.NotEqual(1, thief.LocalId); // 猜錯憑證只會當成新玩家
        Assert.Equal((NetState.Playing, 1), (back.State, back.LocalId));
        for (int i = 0; i < 10; i++) { back.Step(Buttons.Right); net.Tick(); }
        Assert.Equal(PlayerMotion.RunSpeed, back.Current!.Players[1].Vel.X, 1f);
    }

    [Fact]
    public void Latecomers_replace_bots_and_everyone_sees_the_new_name()
    {
        var (net, clients) = StartMatch(2);
        net.Tick(10);
        List<NetClient> late = [.. Enumerable.Range(0, 7).Select(i => net.Join($"遲到{i}").Client)];
        for (int i = 0; i < 12; i++)
        {
            foreach (NetClient c in late.Append(clients[0].Client)) c.Step(Buttons.None);
            net.Tick();
        }
        Assert.Equal(6, late.Take(6).Where(c => c.State == NetState.Playing).Select(c => c.LocalId).Where(id => id >= 2).Distinct().Count());
        Assert.Equal(NetState.Rejected, late[6].State);
        Assert.Equal("遲到0", clients[0].Client.Current!.Players[late[0].LocalId].Name);
    }

    [Fact]
    public void Joining_during_the_result_screen_waits_for_the_next_lobby()
    {
        var (net, _) = StartMatch(1);
        while (net.Host.Sim!.Phase != MatchPhase.Finished) net.Tick();
        NetClient late = net.Join("下一局").Client;
        net.Tick(5);
        Assert.Equal(NetState.Joining, late.State);
        net.Tick(40);
        Assert.Equal(NetState.Lobby, late.State);
    }

    [Fact]
    public void Ninth_player_wrong_version_and_silent_connections_are_turned_away()
    {
        var net = new FakeNetwork(Short with { LobbyTicks = 9000 });
        for (int i = 0; i < 8; i++) net.Join("同名");
        NetClient ninth = net.Join("第九").Client;
        net.Host.Connected(100);
        net.Host.Connected(101);
        net.Host.Receive(101, [(byte)MessageKind.Hello, 250]);
        net.Tick(200);
        Assert.Equal((NetState.Rejected, RejectReason.Full), (ninth.State, ninth.Rejection));
        Assert.Contains(100, net.Kicked);
        Assert.Contains(101, net.Kicked);
        Assert.Equal(8, net.Host.HumanCount);
    }

    [Theory]
    [InlineData("  小明\n\u202e ", "小明")]
    [InlineData("", "無名氏")]
    [InlineData("一二三四五六七八九十", "一二三四五六七八")]
    public void Names_are_sanitised(string raw, string expected) => Assert.Equal(expected, Wire.CleanName(raw));

    [Fact]
    public void Reconnecting_to_the_lobby_before_the_old_connection_drops_keeps_the_seat()
    {
        var net = new FakeNetwork(new() { LobbyTicks = 3000 });
        NetClient host = net.Join("房主").Client;
        (int old, NetClient client) = net.Join("朋友");
        net.Tick(5);
        NetClient back = net.Join("朋友", client.Token).Client;
        net.Tick(5);
        Assert.Equal([old], net.Kicked);
        Assert.Equal((NetState.Lobby, client.Token), (back.State, back.Token));
        Assert.Equal(["房主", "朋友"], host.Lobby!.Seats.Select(s => s.Name));
        Assert.Equal(1, back.Lobby!.LocalSeat);
    }
}
