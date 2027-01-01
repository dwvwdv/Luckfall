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
    public void Closing_empties_lobbies_but_lets_a_running_match_finish_once()
    {
        var lan = new Lan(5, new() { Match = new() { MatchTicks = 3 * MatchConfig.TickRate } });
        var (id, playing) = lan.Join("A");
        var (waiting, _) = lan.Join("B");
        playing.SetReady(true);
        lan.Tick(1);
        Assert.Equal(NetState.Playing, playing.State);

        NetClient idle = lan.Clients[waiting];
        lan.Rooms.Closing = true;
        ChatLine notice = Assert.Single(playing.TakeChat());
        Assert.Equal(ChatLine.Server, notice.Seat);
        Assert.Contains("打完這一局", notice.Text);
        lan.Tick(1);
        // 先說原因再斷線，才不會以為是網路問題
        Assert.Equal((NetState.Rejected, RejectReason.Closed), (idle.State, idle.Rejection));
        lan.Tick(MatchConfig.TickRate);
        Assert.Equal([waiting], lan.Kicked);
        Assert.Equal(RejectReason.Closed, lan.Join("C").Client.Rejection);
        // 斷線的人還回得來
        lan.Leave(id);
        NetClient back = lan.Join("A", playing.Token).Client;
        lan.Tick(30);
        Assert.Equal(NetState.Playing, back.State);
        lan.Tick(30 * MatchConfig.TickRate);
        Assert.Equal(0, lan.Rooms.RoomCount);
        Assert.Equal((1, RejectReason.Closed), (back.MatchNumber, back.Rejection));
        Assert.Contains("不會有下一局", Assert.Single(back.TakeChat()).Text);
    }

    [Fact]
    public void Friends_wait_for_the_host_before_the_countdown()
    {
        var lan = new Lan(1);
        (int hostId, NetClient host) = lan.Join();
        lan.Tick(100 * MatchConfig.TickRate);
        Assert.Equal((NetState.Lobby, 0), (host.State, host.Lobby!.SecondsLeft));
        NetClient b = lan.Join().Client, c = lan.Join().Client;
        b.SetReady(true);
        lan.Tick(100 * MatchConfig.TickRate);
        Assert.Equal((NetState.Lobby, 0), (b.State, b.Lobby!.SecondsLeft));

        host.SetReady(true);
        Assert.Equal(30, c.Lobby!.SecondsLeft);
        lan.Tick(20 * MatchConfig.TickRate);
        host.SetReady(false);
        host.SetReady(true);
        Assert.Equal(30, c.Lobby.SecondsLeft);
        // 房主離開後由已準備的下一位接手，重新給滿時間
        lan.Tick(20 * MatchConfig.TickRate);
        host.SetReady(false);
        lan.Leave(hostId);
        Assert.Equal(30, c.Lobby.SecondsLeft);
        lan.Tick(31 * MatchConfig.TickRate);
        Assert.Equal((NetState.Playing, NetState.Playing), (b.State, c.State));
    }

    [Fact]
    public void Host_who_switches_apps_in_the_lobby_finds_the_room_again()
    {
        var lan = new Lan(5);
        var (id, host) = lan.Join("A");
        host.SetRoom(host.Lobby!.Settings with { MatchSeconds = 180 });
        lan.Leave(id);
        lan.Tick(2 * 60 * MatchConfig.TickRate);
        // 朋友先到也進得來，但不必等不在的人
        NetClient friend = lan.Join("A").Client;
        Assert.Equal((180, 1), (friend.Lobby!.Settings.MatchSeconds, friend.Lobby.Seats.Length));

        NetClient back = lan.Join("A", host.Token).Client;
        Assert.Equal(host.Token, back.Token);
        Assert.Equal(["客1", "客2"], back.Lobby!.Seats.Select(s => s.Name));
        Assert.Equal((0, 0), (back.Lobby.LocalSeat, back.Lobby.HostSeat));
        Assert.Equal(1, lan.Rooms.RoomCount);
    }

    [Fact]
    public void Lobby_seats_are_kept_only_for_a_while_and_give_way_when_full()
    {
        var lan = new Lan(1, new() { LobbyKeepTicks = 60 * MatchConfig.TickRate });
        var (id, gone) = lan.Join();
        lan.Leave(id);
        lan.Tick(RoomDirectory.ReclaimTicks + 1);
        Assert.Equal((1, 0), (lan.Rooms.RoomCount, lan.Rooms.BusyRooms));
        // 不在的人不占名額，回來時已經滿了就進不來
        for (int i = 0; i < 8; i++) Assert.Equal(NetState.Lobby, lan.Join().Client.State);
        Assert.Equal(RejectReason.Full, lan.Join(token: gone.Token).Client.Rejection);
        foreach (int c in lan.Clients.Keys.ToArray()) lan.Leave(c);
        lan.Tick(59 * MatchConfig.TickRate);
        Assert.Equal(1, lan.Rooms.RoomCount);
        lan.Tick(2 * MatchConfig.TickRate);
        Assert.Equal(0, lan.Rooms.RoomCount);
    }

    [Fact]
    public void Returning_after_the_others_started_takes_over_a_bot()
    {
        var lan = new Lan(5);
        var (id, away) = lan.Join("A");
        NetClient friend = lan.Join("A").Client;
        lan.Leave(id);
        friend.SetReady(true);
        lan.Tick(1);
        Assert.Equal(NetState.Playing, friend.State);
        NetClient back = lan.Join("A", away.Token).Client;
        Assert.Equal((NetState.Playing, false), (back.State, back.Watching));
        Assert.NotEqual(friend.LocalId, back.LocalId);
    }

    [Fact]
    public void Silence_means_lost_sooner_after_the_app_was_suspended()
    {
        // 每秒 50 幀，回傳過了幾秒才判定斷線
        static double Until(SilenceWatch w, double from, bool expected)
        {
            for (int i = 1; i <= 1000; i++) if (w.Lost(from + i * .02, false, expected)) return i * .02;
            return double.PositiveInfinity;
        }
        SilenceWatch Heard() { var w = new SilenceWatch(); Assert.False(w.Lost(100, true, true)); return w; }
        Assert.InRange(Until(Heard(), 100, true), 3.9, 4.1);
        Assert.Equal(double.PositiveInfinity, Until(Heard(), 100, false));
        Assert.InRange(Until(Heard(), 130, true), .7, 1.1);
        Assert.InRange(Until(Heard(), 130, false), .7, 1.1);
        // 切出去一下子就回來，伺服器還在送
        SilenceWatch brief = Heard();
        Assert.False(brief.Lost(108, false, true));
        for (int i = 1; i <= 100; i++) Assert.False(brief.Lost(108 + i * .02, true, true));
        Assert.InRange(Until(brief, 110, true), 3.9, 4.1);
        // 只有停住時積下來的舊封包，連線其實已經關了
        SilenceWatch stale = Heard();
        Assert.False(stale.Lost(130, true, true));
        Assert.False(stale.Lost(130.02, true, true));
        Assert.InRange(Until(stale, 130.02, true), .7, 1.1);
    }

    [Fact]
    public void Public_rooms_count_down_on_their_own()
    {
        var lan = new Lan(2);
        NetClient a = lan.Join().Client;
        Assert.Equal(30, a.Lobby!.SecondsLeft);
        lan.Tick(31 * MatchConfig.TickRate);
        Assert.Equal(NetState.Playing, a.State);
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

    private static readonly RoomSettings Custom = new(2, BotLevel.Hard, 3 * 60, 5);

    [Fact]
    public void Lobby_and_settings_survive_a_round_trip()
    {
        foreach (RoomSettings s in (RoomSettings[])[Custom, new(null, BotLevel.Easy, 10 * 60), Custom with { Twist = Twist.Both }, Custom with { Series = 5 }, Custom with { Teamed = true, Redeal = true }])
        {
            var (kind, r) = Wire.Open(Wire.Room(s));
            Assert.Equal((MessageKind.Room, s), (kind, Wire.ReadRoom(r)));
        }
        var info = new LobbyInfo([new("甲", Profession.Commoner, true), new("乙", Profession.Commoner, false, Rest: true)], 12, 1, "ABC", Custom with { Series = 5 }, 1, 0, true, false, true, false, Series: new(3, 5, [("乙", 1234), ("甲", 0)]));
        byte[] packet = Wire.Lobby(info);
        LobbyInfo back = Wire.ReadLobby(Wire.Open(packet).Body);
        Assert.Equal(info.Seats, back.Seats);
        Assert.Equal(info, back with { Seats = info.Seats, Series = info.Series });
        Assert.Equal((3, 5), (back.Series!.Rounds, back.Series.Games));
        Assert.Equal(info.Series!.Standings, back.Series.Standings);
        Assert.Throws<InvalidDataException>(() => Wire.ReadRoom(Wire.Open(Wire.Room(Custom with { Twist = (Twist)Twists.All.Count })).Body));
        Assert.Throws<InvalidDataException>(() => Wire.ReadRoom(Wire.Open(Wire.Room(Custom with { Series = 4 })).Body));
        for (int n = 1; n < packet.Length; n++) Assert.ThrowsAny<IOException>(() => Wire.ReadLobby(Wire.Open(packet[..n]).Body));
        Assert.Throws<InvalidDataException>(() => Wire.ReadLobby(Wire.Open(Wire.Lobby(info with { HostSeat = 2 })).Body));
        Assert.Throws<InvalidDataException>(() => Wire.ReadLobby(Wire.Open(Wire.Lobby(info with { LocalSeat = 2 })).Body));
    }

    [Fact]
    public void Oldest_player_is_host_and_the_next_one_takes_over()
    {
        var lan = new Lan(2);
        (int c, NetClient a) = lan.Join("家");
        NetClient b = lan.Join("家").Client, third = lan.Join("家").Client;
        Assert.Equal([true, false, false], ((NetClient[])[a, b, third]).Select(x => x.Lobby!.IsHost));
        b.SetRoom(Custom);
        Assert.Equal(new(null, BotLevel.Normal, 5 * 60), a.Lobby!.Settings);
        a.SetRoom(Custom);
        Assert.Equal(Custom, b.Lobby!.Settings);

        lan.Leave(c);
        Assert.Equal([true, false], ((NetClient[])[b, third]).Select(x => x.Lobby!.IsHost));
        Assert.Equal(Custom, b.Lobby!.Settings);
        b.SetRoom(Custom with { MapIndex = 0 });
        Assert.Equal(0, third.Lobby!.Settings.MapIndex);
        Assert.Equal(0, lan.Rooms.BadPackets);
    }

    [Fact]
    public void Host_who_drops_mid_match_hands_over_and_gets_it_back_on_return()
    {
        var lan = new Lan(2, new() { ResultTicks = 5, Match = new() { CountdownTicks = 2, MatchTicks = 90 } });
        (int c, NetClient a) = lan.Join("家");
        NetClient b = lan.Join("家").Client;
        void Play()
        {
            a.SetReady(true);
            b.SetReady(true);
            lan.Tick(5);
            Assert.Equal(NetState.Playing, b.State);
        }
        Play();
        lan.Leave(c);
        (c, a) = lan.Join("", a.Token);
        lan.Tick(120);
        Assert.Equal((true, false), (a.Lobby!.IsHost, b.Lobby!.IsHost));
        Play();
        lan.Leave(c);
        lan.Tick(120);
        Assert.Equal((NetState.Lobby, true), (b.State, b.Lobby!.IsHost));
    }

    [Fact]
    public void Next_match_starts_at_once_when_everyone_wants_another()
    {
        var lan = new Lan(1, new() { ResultTicks = 200, Match = new() { CountdownTicks = 2, MatchTicks = 60 } });
        NetClient a = lan.Join().Client;
        NetClient b = lan.Join().Client, gone = lan.Join().Client;
        MatchHost host = lan.Rooms.Rooms.Single().Host;
        foreach (NetClient x in (NetClient[])[a, b, gone]) x.SetReady(true);
        lan.Tick(100);
        Assert.Equal(MatchPhase.Finished, host.Sim!.Phase);

        Assert.Equal([false, false, false, null], Enumerable.Range(0, 4).Select(b.WantsAgain));
        a.SetReady(true);
        a.SetReady(false); // 按了不能收回
        lan.Tick(20);
        Assert.Equal([true, false, false, null], Enumerable.Range(0, 4).Select(b.WantsAgain));
        Assert.Equal((MatchPhase.Finished, NetState.Playing), (host.Sim!.Phase, a.State)); // 還在等，也不會被踢出結算畫面
        b.SetReady(true);
        gone.SetReady(true);
        lan.Tick(3);
        Assert.NotEqual(MatchPhase.Finished, host.Sim!.Phase);
        Assert.Equal((2, 2), (a.MatchNumber, b.MatchNumber));
        Assert.Null(a.WantsAgain(0));

        // 有人沒按：時間到才回大廳，按過的人維持準備；離線的人不擋
        lan.Tick(100);
        a.SetReady(true);
        lan.Tick(201);
        Assert.Equal(NetState.Lobby, a.State);
        Assert.Equal([true, false, false], a.Lobby!.Seats.Select(s => s.Ready));
        Assert.Equal(0, lan.Rooms.BadPackets);
    }

    [Fact]
    public void Someone_who_left_does_not_hold_up_the_next_match()
    {
        var lan = new Lan(1, new() { ResultTicks = 200, Match = new() { CountdownTicks = 2, MatchTicks = 60 } });
        (int c, NetClient a) = lan.Join();
        NetClient b = lan.Join().Client;
        a.SetReady(true);
        b.SetReady(true);
        lan.Tick(100);
        lan.Leave(c);
        lan.Tick(1);
        Assert.Equal([null, false], ((int[])[0, 1]).Select(b.WantsAgain));
        NetClient late = lan.Join().Client; // 結算時才進來的人也不擋，而且趕得上下一局
        b.SetReady(true);
        lan.Tick(3);
        Assert.Equal((NetState.Playing, 2), (b.State, b.MatchNumber));
        Assert.Equal(NetState.Playing, late.State);
    }

    private static (Lan Lan, NetClient[] Players, MatchHost Host) Finished(HostConfig config, int people = 3)
    {
        var lan = new Lan(1, config with { ResultTicks = 200, Match = new() { CountdownTicks = 2, MatchTicks = 60 } });
        NetClient[] players = [.. Enumerable.Range(0, people).Select(_ => lan.Join().Client)];
        foreach (NetClient x in players) x.SetReady(true);
        lan.Tick(100);
        MatchHost host = lan.Rooms.Rooms.Single().Host;
        Assert.Equal(MatchPhase.Finished, host.Sim!.Phase);
        return (lan, players, host);
    }

    [Fact]
    public void The_most_voted_arena_is_played_next()
    {
        var (lan, players, host) = Finished(new());
        (int Map, int Votes)[] offered = [.. players[0].NextMaps];
        Assert.Equal(Ballot.Choices, offered.Select(o => o.Map).Distinct().Count());
        Assert.All(offered, o => Assert.Equal(0, o.Votes));
        Assert.DoesNotContain(players[0].Map, offered.Select(o => Maps.All[o.Map]));

        players[0].Vote(1);
        players[1].Vote(1);
        players[2].Vote(2);
        players[1].Vote(2); // 改投，只算最後一次
        lan.Tick(20);
        Assert.All(players, p => Assert.Equal([0, 1, 2], p.NextMaps.Select(o => o.Votes)));

        foreach (NetClient x in players) x.SetReady(true);
        lan.Tick(3);
        Assert.NotEqual(MatchPhase.Finished, host.Sim!.Phase);
        Assert.All(players, p => Assert.Same(Maps.All[offered[2].Map], p.Map));
        Assert.All(players, p => Assert.Empty(p.NextMaps)); // 上一次的候選不留到這一局
        Assert.Equal(0, lan.Rooms.BadPackets);
    }

    [Fact]
    public void Nobody_voting_keeps_the_usual_order_and_a_tie_goes_to_the_first()
    {
        var (lan, players, _) = Finished(new());
        int usual = players[0].NextMaps[0].Map;
        foreach (NetClient x in players) x.SetReady(true);
        lan.Tick(3);
        Assert.Same(Maps.All[usual], players[0].Map);

        Assert.Null(Ballot.Winner([0, 0, 0]));
        Assert.Null(Ballot.Winner([]));
        Assert.Equal(1, Ballot.Winner([0, 2, 2]));
    }

    [Fact]
    public void A_voted_arena_that_no_longer_suits_the_head_count_is_swapped()
    {
        var lan = new Lan(1, new() { Bots = false, ResultTicks = 200, Match = new() { CountdownTicks = 2, MatchTicks = 60 } });
        (int c, NetClient gone) = lan.Join();
        NetClient[] stay = [.. Enumerable.Range(0, 3).Select(_ => lan.Join().Client)];
        foreach (NetClient x in stay.Append(gone)) x.SetReady(true);
        lan.Tick(100);
        // 四個人時抽的候選，有一張三個人打不了
        int pick = Array.FindIndex(stay[0].NextMaps.ToArray(), o => !Maps.Suits(Maps.All[o.Map], 3));
        Assert.True(pick >= 0);
        foreach (NetClient x in stay) x.Vote(pick);
        lan.Leave(c);
        lan.Tick(5);
        foreach (NetClient x in stay) x.SetReady(true);
        lan.Tick(3);
        Assert.Equal(NetState.Playing, stay[0].State);
        Assert.True(Maps.Suits(stay[0].Map, 3));
    }

    [Fact]
    public void Votes_of_people_who_left_do_not_count()
    {
        var lan = new Lan(1, new() { ResultTicks = 200, Match = new() { CountdownTicks = 2, MatchTicks = 60 } });
        (int c, NetClient gone) = lan.Join();
        NetClient stays = lan.Join().Client;
        gone.SetReady(true);
        stays.SetReady(true);
        lan.Tick(100);
        gone.Vote(1);
        lan.Tick(5);
        Assert.Equal([0, 1, 0], stays.NextMaps.Select(o => o.Votes));
        lan.Leave(c);
        lan.Tick(5);
        Assert.Equal([0, 0, 0], stays.NextMaps.Select(o => o.Votes));
    }

    [Fact]
    public void A_fixed_arena_is_not_put_to_a_vote()
    {
        var (lan, players, _) = Finished(new() { MapIndex = 2 });
        Assert.Empty(players[0].NextMaps);
        players[0].Vote(1);
        foreach (NetClient x in players) x.SetReady(true);
        lan.Tick(3);
        Assert.Same(Maps.All[2], players[0].Map);
        Assert.Equal(0, lan.Rooms.BadPackets);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(8)]
    public void Every_offered_arena_suits_the_number_of_players(int people)
    {
        var rng = new DetRandom(5);
        for (int n = 0; n < 200; n++)
        {
            int current = n % Maps.All.Count;
            int next = new MapOrder(rng).Next(current, people);
            int[] drawn = Ballot.Draw(current, next, people, rng);
            Assert.Equal(Ballot.Choices, drawn.Distinct().Count());
            Assert.Equal(next, drawn[0]);
            Assert.All(drawn, i => Assert.True(i != current && Maps.Suits(Maps.All[i], people)));
        }
    }

    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(8)]
    public void A_shuffled_order_visits_every_suitable_arena_before_repeating(int people)
    {
        int[] fit = [.. Enumerable.Range(0, Maps.All.Count).Where(i => Maps.Suits(Maps.All[i], people))];
        var firsts = new HashSet<int>();
        for (ulong seed = 0; seed < 100; seed++)
        {
            var order = new MapOrder(new(seed));
            var seen = new List<int>();
            for (int at = -1; seen.Count < fit.Length;) seen.Add(at = order.Next(at, people));
            Assert.Equal(fit, seen.Order());
            firsts.Add(seen[0]);
        }
        Assert.Equal(fit.Length, firsts.Count); // 每一張都有機會當第一張
    }

    [Theory]
    [InlineData(2)]
    [InlineData(8)]
    public void Skipped_arenas_are_not_drawn_unless_nothing_else_is_left(int people)
    {
        string[] fit = [.. Maps.All.Where(m => Maps.Suits(m, people)).Select(m => m.Name)];
        HashSet<string> Drawn(IReadOnlySet<string> skip)
        {
            var order = new MapOrder(new(7));
            var seen = new HashSet<string>();
            for (int i = 0, at = -1; i < 40; i++) seen.Add(Maps.All[at = order.Next(at, people, skip)].Name);
            return seen;
        }
        Assert.Equal(fit[2..].Order(), Drawn(new HashSet<string>(fit[..2])).Order());
        Assert.Equal([fit[0]], Drawn(new HashSet<string>(fit[1..])));
        // 適合這個人數的都不想抽，就照常輪，不會卡住也不會抽到不適合的
        Assert.Equal(fit.Order(), Drawn(new HashSet<string>(fit)).Order());
    }

    [Fact]
    public void Rooms_do_not_all_open_on_the_same_arena()
    {
        var lan = new Lan(20, new());
        int[] first = [.. Enumerable.Range(0, 20).Select(i => { NetClient c = lan.Join($"房{i}").Client; lan.Tick(3); return c.Lobby!.MapIndex; })];
        Assert.True(first.Distinct().Count() > 5);
        Assert.All(first, m => Assert.True(Maps.Suits(Maps.All[m], MatchSim.MaxPlayers)));
    }

    [Fact]
    public void Ready_states_survive_a_round_trip_and_bad_ones_are_rejected()
    {
        (bool?, int)[] players = [(true, 3), (false, 0), (null, 255), (null, 1)];
        (int, int)[] ballot = [(4, 2), (0, 0)];
        byte[] packet = Wire.Again(players, ballot, SeriesInfo.None);
        var read = Wire.ReadAgain(Wire.Open(packet).Body);
        Assert.Equal(players, read.Players);
        Assert.Equal(ballot, read.Ballot);
        for (int n = 1; n < packet.Length; n++) Assert.ThrowsAny<IOException>(() => Wire.ReadAgain(Wire.Open(packet[..n]).Body));
        packet[^5] = (byte)Maps.All.Count; // 沒有這張場地
        Assert.Throws<InvalidDataException>(() => Wire.ReadAgain(Wire.Open(packet).Body));
        (packet[^5], packet[^10]) = (0, 3); // 沒有這種準備狀態
        Assert.Throws<InvalidDataException>(() => Wire.ReadAgain(Wire.Open(packet).Body));
        packet[1] = 9; // 太多人
        Assert.Throws<InvalidDataException>(() => Wire.ReadAgain(Wire.Open(packet).Body));
    }

    [Fact]
    public void Changing_a_setting_clears_ready_but_repeating_it_does_not()
    {
        var lan = new Lan(2);
        NetClient a = lan.Join("家").Client, b = lan.Join("家").Client;
        b.SetReady(true);
        a.SetRoom(a.Lobby!.Settings);
        Assert.True(a.Lobby!.Seats[1].Ready);
        a.SetRoom(Custom);
        Assert.False(b.Lobby!.Seats[1].Ready);
        a.SetReady(true);
        lan.Tick(5);
        Assert.Equal(NetState.Lobby, a.State);
        b.SetReady(true);
        lan.Tick(1);
        Assert.Equal(NetState.Playing, a.State);
    }

    [Fact]
    public void Match_uses_the_chosen_settings_and_keeps_them_for_the_next_one()
    {
        var lan = new Lan(2, new() { ResultTicks = 5, Match = new() { CountdownTicks = 2, StartingLuck = 77 } });
        NetClient a = lan.Join("家").Client;
        a.SetRoom(Custom);
        Assert.Equal(2, a.Lobby!.MapIndex);
        a.SetReady(true);
        lan.Tick(1);
        MatchSim sim = lan.Rooms.Rooms.Single().Host.Sim!;
        Assert.Same(Maps.All[2], sim.Map);
        Assert.Equal((3 * 60 * 30, 77), (sim.Config.MatchTicks, sim.Config.StartingLuck));
        // 對局中改設定無效
        a.SetRoom(Custom with { MapIndex = 0 });
        lan.Tick(2 + 3 * 60 * 30 + 10);
        Assert.Equal((NetState.Lobby, Custom, 2), (a.State, a.Lobby!.Settings, a.Lobby.MapIndex));
        a.SetRoom(Custom with { MapIndex = null });
        Assert.Equal(2, a.Lobby.MapIndex);
    }

    [Fact]
    public void Bad_settings_are_counted_and_change_nothing()
    {
        var lan = new Lan(2);
        (int c, NetClient a) = lan.Join("家");
        RoomSettings before = a.Lobby!.Settings;
        byte[][] bad =
        [
            Wire.Room(before with { MapIndex = Maps.All.Count }), Wire.Room(before with { BotLevel = (BotLevel)3 }),
            Wire.Room(before with { MatchSeconds = 0 }), Wire.Room(before with { MatchSeconds = 4 * 60 }), Wire.Room(before with { MatchSeconds = 65535 }),
            Wire.Room(before with { FillTo = 3 }), Wire.Room(before with { FillTo = 9 }),
            [(byte)MessageKind.Room], Wire.Room(Custom)[..4],
        ];
        foreach (byte[] packet in bad) lan.Rooms.Receive(c, packet);
        Assert.Equal(bad.Length, lan.Rooms.BadPackets);
        Assert.Equal(before, a.Lobby.Settings);

        var rng = new DetRandom(4);
        for (int i = 0; i < 5000; i++)
            lan.Rooms.Receive(c, [(byte)MessageKind.Room, .. Enumerable.Range(0, rng.Range(0, 9)).Select(_ => (byte)rng.Range(0, 255))]);
        Assert.Contains(a.Lobby.Settings.MatchSeconds, RoomSettings.Lengths);
        Assert.InRange(a.Lobby.Settings.FillTo, MatchSim.MinPlayers, MatchSim.MaxPlayers);
        Assert.Equal(NetState.Lobby, a.State);
    }

    [Fact]
    public void Public_rooms_keep_the_normal_length_but_a_lan_host_may_shorten_it()
    {
        NetClient stranger = new Lan(2).Join().Client;
        Assert.True(stranger.Lobby!.LengthLocked);
        stranger.SetRoom(Custom);
        Assert.Equal(5 * 60, stranger.Lobby.Settings.MatchSeconds);
        stranger.SetRoom(Custom with { MatchSeconds = 5 * 60 });
        Assert.Equal((true, 8, (int?)null), (stranger.Lobby.FillLocked, stranger.Lobby.Settings.FillTo, stranger.Lobby.Settings.MapIndex));
        stranger.SetRoom(Custom with { MatchSeconds = 5 * 60, FillTo = 8 });
        Assert.Equal((2, BotLevel.Hard), (stranger.Lobby.Settings.MapIndex, stranger.Lobby.Settings.BotLevel));

        NetClient lan = new Lan(1).Join().Client;
        Assert.False(lan.Lobby!.LengthLocked);
        lan.SetRoom(Custom);
        Assert.Equal(Custom, lan.Lobby.Settings);
    }

    [Fact]
    public void Values_fixed_by_the_server_stay_locked()
    {
        NetClient a = new Lan(1, new() { MapIndex = 1, Match = new() { MatchTicks = 20 * 30 } }).Join().Client;
        Assert.Equal((true, true, new RoomSettings(1, BotLevel.Normal, 20)), (a.Lobby!.MapLocked, a.Lobby.LengthLocked, a.Lobby.Settings));
        a.SetRoom(a.Lobby.Settings with { MapIndex = null });
        a.SetRoom(a.Lobby.Settings with { MatchSeconds = 3 * 60 });
        Assert.Equal(new(1, BotLevel.Normal, 20), a.Lobby.Settings);
        a.SetRoom(a.Lobby.Settings with { BotLevel = BotLevel.Easy });
        Assert.Equal(new(1, BotLevel.Easy, 20), a.Lobby.Settings);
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

    [Fact]
    public void An_abandoned_match_waits_three_minutes_but_not_when_the_server_is_closing()
    {
        var lan = new Lan(4);
        (int c, NetClient a) = lan.Join("家");
        a.SetReady(true);
        lan.Tick(5);
        lan.Leave(c);
        // 差一秒就滿三分鐘還回得去；只等兩分鐘的話，保留時間被改短也測不出來
        lan.Tick(179 * MatchConfig.TickRate);
        (int again, NetClient back) = lan.Join("", a.Token);
        Assert.Equal(NetState.Playing, back.State);
        lan.Leave(again);
        lan.Rooms.Closing = true;
        lan.Tick(RoomDirectory.KeepClosingTicks + 1);
        Assert.Equal(0, lan.Rooms.RoomCount);
    }

    [Theory]
    [InlineData(2, 6, 4)]
    [InlineData(4, 4, 0)]
    [InlineData(5, 4, 0)] // 真人比設定的多就全部上場
    public void Host_chooses_how_many_players_bots_fill_up_to(int humans, int fill, int bots)
    {
        var lan = new Lan(1);
        NetClient[] all = [.. Enumerable.Range(0, humans).Select(_ => lan.Join().Client)];
        all[0].SetRoom(all[0].Lobby!.Settings with { FillTo = fill });
        foreach (NetClient c in all) c.SetReady(true);
        lan.Tick(5);
        foreach (NetClient c in all) c.Step(Buttons.None);
        Assert.All(all, c => Assert.Equal((NetState.Playing, humans + bots), (c.State, c.Current!.Players.Length)));
        // 晚到的人只能接手電腦
        Assert.Equal(bots > 0 ? NetState.Playing : NetState.Rejected, lan.Join().Client.State);
    }

    [Fact]
    public void Fill_button_goes_through_every_choice()
    {
        (int Players, bool Teamed) now = (MatchSim.MaxPlayers, true);
        Assert.Equal([(4, false), (5, false), (6, false), (7, false), (8, false), (4, true), (6, true), (8, true)],
            Enumerable.Range(0, 8).Select(_ => now = RoomSettings.NextFill(now.Players, now.Teamed)));
        Assert.Equal((4, false), RoomSettings.NextFill(1, false));
    }

    [Fact]
    public void Length_button_goes_through_every_choice()
    {
        int seconds = new MatchConfig().MatchTicks / MatchConfig.TickRate;
        Assert.Equal(5 * 60, seconds);
        Assert.Equal([480, 600, 180, 300], RoomSettings.Lengths.Select(_ => seconds = RoomSettings.NextLength(seconds)));
        // 伺服器指定的其他長度也換得回清單裡
        Assert.Equal(180, RoomSettings.NextLength(60));
    }
}
