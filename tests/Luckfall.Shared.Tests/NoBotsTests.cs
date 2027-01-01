using Luckfall.Shared;

namespace Luckfall.Tests;

public class NoBotsTests
{
    private readonly Dictionary<int, NetClient> _clients = [];
    private readonly List<MatchReport> _reports = [];
    private readonly MatchHost _host;

    public NoBotsTests() => _host = Create(new() { MapIndex = 0, Match = new() { CountdownTicks = 5, MatchTicks = 40 * MatchConfig.TickRate }, IdleTicks = 30, ResultTicks = 60, Start = LobbyStart.HostReady });

    private MatchHost Create(HostConfig config) => new(config, 5)
    {
        Send = (c, packet, _) => _clients.GetValueOrDefault(c)?.Receive(packet), Kick = _ => { }, MatchEnded = _reports.Add,
    };

    private NetClient Join(MatchHost? host = null)
    {
        int c = _clients.Count + 1;
        var client = new NetClient($"客{c}", 0, Profession.Commoner) { Send = (p, _) => (host ?? _host).Receive(c, p) };
        _clients[c] = client;
        (host ?? _host).Connected(c);
        client.Connected();
        return client;
    }

    private void Tick(int n) { for (int i = 0; i < n; i++) { _host.Tick(); foreach (NetClient c in _clients.Values) c.Step(Buttons.None); } }

    private NetClient[] Start(int people, int series = 0)
    {
        NetClient[] all = [.. Enumerable.Range(0, people).Select(_ => Join())];
        all[0].SetRoom(all[0].Lobby!.Settings with { Bots = false, Series = series });
        foreach (NetClient c in all) c.SetReady(true);
        Tick(10);
        return all;
    }

    [Fact]
    public void Silent_host_does_not_hold_the_room_forever()
    {
        const int Wait = 50, Lobby = 90;
        MatchHost host = Create(new() { MapIndex = 0, Match = new() { CountdownTicks = 5 }, Start = LobbyStart.HostReady, HostWaitTicks = Wait, LobbyTicks = Lobby });
        NetClient boss = Join(host), guest = Join(host), late = Join(host);
        void Run(int n) { for (int i = 0; i < n; i++) { host.Tick(); foreach (NetClient c in _clients.Values) c.Step(Buttons.None); } }

        guest.SetReady(true);
        Run(Wait * 2);
        Assert.Equal(0, guest.Lobby!.SecondsLeft); // 還有別人沒準備，不算房主拖住

        late.SetReady(true);
        Run(Wait - 5);
        boss.Stir();
        Run(Wait - 5);
        Assert.Equal(0, guest.Lobby.SecondsLeft); // 房主有動靜就重算

        Run(10);
        Assert.Equal(Lobby / MatchConfig.TickRate, guest.Lobby.SecondsLeft); // 倒數從頭開始，不會一下就開局
        boss.Stir();
        Assert.Equal(0, guest.Lobby.SecondsLeft); // 倒數中回來也停得住
        Assert.Null(host.Sim);

        Run(Wait + Lobby + 5);
        Assert.NotNull(host.Sim);
    }

    [Fact]
    public void A_host_who_was_waited_for_last_time_gets_a_fresh_wait_after_the_match()
    {
        const int Wait = 50, Lobby = 90;
        MatchHost host = Create(new() { MapIndex = 0, Match = new() { CountdownTicks = 5, MatchTicks = 60 }, Start = LobbyStart.HostReady, HostWaitTicks = Wait, LobbyTicks = Lobby, ResultTicks = 40 });
        NetClient boss = Join(host), guest = Join(host);
        void Run(int n) { for (int i = 0; i < n; i++) { host.Tick(); foreach (NetClient c in _clients.Values) c.Step(Buttons.None); } }

        guest.SetReady(true);
        Run(Wait + Lobby + 5);
        Assert.NotNull(host.Sim);
        // 房主整局都在打，結算時朋友按了再來一局
        Run(80);
        Assert.Equal(MatchPhase.Finished, host.Sim!.Phase);
        guest.SetReady(true);
        Run(60);
        Assert.Null(host.Sim);
        Assert.Equal(0, guest.Lobby!.SecondsLeft);
        // 這一局重新等滿才倒數
        Run(Wait + 5);
        Assert.True(guest.Lobby.SecondsLeft > 0);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    public void Only_the_people_in_the_room_play(int people)
    {
        NetClient[] all = Start(people);
        Assert.All(all, c => Assert.Equal((NetState.Playing, people), (c.State, c.Current!.Players.Length)));
    }

    [Fact]
    public void Host_alone_waits_for_a_friend_even_when_ready()
    {
        NetClient host = Start(1)[0];
        Tick(40 * MatchConfig.TickRate);
        Assert.Equal((NetState.Lobby, 0), (host.State, host.Lobby!.SecondsLeft));
        NetClient friend = Join();
        friend.SetReady(true);
        Tick(5);
        Assert.Equal(2, friend.Current!.Players.Length);
    }

    [Fact]
    public void Teams_need_someone_on_both_sides()
    {
        NetClient a = Join(), b = Join();
        a.SetRoom(a.Lobby!.Settings with { Bots = false, Teamed = true });
        b.PickSide(Teams.Red);
        a.SetReady(true); b.SetReady(true);
        Tick(40 * MatchConfig.TickRate);
        Assert.Equal(NetState.Lobby, a.State);
        b.PickSide(Teams.Blue);
        b.SetReady(true);
        Tick(5);
        Assert.Equal([Teams.Red, Teams.Blue], a.Current!.Players.Select(p => p.Team));
    }

    [Fact]
    public void Leaving_or_idling_never_brings_in_a_bot()
    {
        NetClient[] all = Start(3);
        Tick(60);
        var before = _host.Sim!.Players.Select(p => p.Motion.Pos).ToArray();
        _host.Disconnected(3);
        _clients.Remove(3);
        Tick(10 * MatchConfig.TickRate);
        Assert.Equal(3, _host.Sim.Players.Count);
        // 沒有人按鍵，誰都不會自己動起來
        Assert.Equal(before, _host.Sim.Players.Select(p => p.Motion.Pos));
        Assert.False(all[0].Covered);
        Tick(30 * MatchConfig.TickRate);
        Assert.True(Assert.Single(_reports).Casual); // 不到 4 人不列入戰績
    }

    [Theory]
    [InlineData(5, false)]
    [InlineData(25, true)]
    public void Match_ends_early_only_when_the_others_stay_away(int away, bool early)
    {
        NetClient[] all = Start(2, series: 3);
        Tick(30);
        _host.Disconnected(2);
        _clients.Remove(2);
        Tick(away * MatchConfig.TickRate);
        Assert.Equal(early, _host.Sim!.TicksLeft < 10 * MatchConfig.TickRate);
        Assert.Equal([false, true], all[0].Current!.Players.Select(p => p.Away));
        if (!early)
        {
            var back = new NetClient("客2", all[1].Token, Profession.Commoner) { Send = (p, _) => _host.Receive(2, p) };
            _clients[2] = back;
            _host.Connected(2);
            back.Connected();
            Tick(10);
            Assert.DoesNotContain(all[0].Current!.Players, p => p.Away);
        }
        Tick(18 * MatchConfig.TickRate);
        Assert.Equal(early ? 1 : 0, _reports.Count);
        // 對手跑光的那局不算進系列賽，要重打
        if (early) Assert.Equal((0, 3), (all[0].Series.Rounds, all[0].Series.Games));
    }

    [Fact]
    public void Room_remembers_who_won_across_matches()
    {
        NetClient[] all = Start(2);
        Tick(60);
        _host.Sim!.Players[1].Luck += 50;
        Tick(39 * MatchConfig.TickRate + 10);
        Assert.Equal(MatchPhase.Finished, _host.Sim.Phase);
        Assert.Equal([0, 1], ((int[])[0, 1]).Select(all[0].Wins));
        Tick(80);
        Assert.Equal([0, 1], all[0].Lobby!.Seats.Select(s => s.Wins));
        foreach (NetClient c in all) c.SetReady(true);
        Tick(60);
        _host.Sim!.Players[1].Luck += 50;
        Tick(39 * MatchConfig.TickRate + 10);
        Assert.Equal(2, all[1].Wins(1));
    }

    [Fact]
    public void Someone_resting_watches_and_nobody_waits_for_them()
    {
        NetClient[] all = [Join(), Join(), Join()];
        all[0].SetRoom(all[0].Lobby!.Settings with { Bots = false });
        all[0].Rest(true); // 房主自己先看
        Tick(5);
        Assert.Equal([true, false, false], all[1].Lobby!.Seats.Select(s => s.Rest));
        all[1].SetReady(true);
        all[2].SetReady(true);
        Tick(10);
        Assert.Equal(["客2", "客3"], _host.Sim!.Players.Select(p => p.Name));
        Assert.Equal([true, false, false], all.Select(c => c.Watching));
        Tick(41 * MatchConfig.TickRate);
        // 下場的人都按了就開始，觀戰的人繼續看
        all[1].SetReady(true);
        all[2].SetReady(true);
        Tick(5);
        Assert.Equal(MatchPhase.Countdown, _host.Sim!.Phase);
        Assert.Equal(2, _host.Sim.Players.Count);
        Assert.True(all[0].Watching);
        Tick(41 * MatchConfig.TickRate);
        // 觀戰的人按「再來一局」就一起下場
        foreach (NetClient c in all) c.SetReady(true);
        Tick(5);
        Assert.Equal(3, _host.Sim!.Players.Count);
        Assert.False(all[0].Watching);
    }

    [Fact]
    public void Someone_resting_is_still_resting_after_reconnecting()
    {
        NetClient[] all = [Join(), Join()];
        all[1].Rest(true);
        all[0].SetReady(true);
        Tick(10);
        Assert.True(all[1].Watching);
        _host.Disconnected(2);
        _clients.Remove(2);
        Tick(30);
        var back = new NetClient("客2", all[1].Token, Profession.Commoner) { Send = (p, _) => _host.Receive(2, p) };
        _clients[2] = back;
        _host.Connected(2);
        back.Connected();
        Tick(10);
        Assert.Equal((NetState.Playing, true), (back.State, back.Watching)); // 有電腦可以接手，也不替他下場
        Assert.DoesNotContain(_host.Sim!.Players, p => p.Name == "客2");
    }

    [Fact]
    public void A_match_needs_enough_people_who_are_not_resting()
    {
        NetClient[] all = [Join(), Join()];
        all[0].Rest(true);
        Tick(5);
        // 有電腦時一個人下場就能打，全部的人都觀戰就不開
        all[1].Rest(true);
        Tick(5);
        all[0].Rest(false);
        all[0].SetReady(true);
        Tick(5);
        Assert.Equal(MatchSim.MaxPlayers, _host.Sim!.Players.Count);
        Assert.Equal([false, true], all.Select(c => c.Watching));
        Tick(41 * MatchConfig.TickRate + 80);
        all[0].Rest(true);
        Tick(120 * MatchConfig.TickRate);
        Assert.Equal((null, 0), (_host.Sim, all[0].Lobby!.SecondsLeft));
        // 沒有電腦時，一個人下場不夠
        all[0].SetRoom(all[0].Lobby!.Settings with { Bots = false });
        all[1].SetReady(true);
        Tick(120 * MatchConfig.TickRate);
        Assert.Null(_host.Sim);
        Assert.False(all[1].Lobby!.Seats[1].Rest);
    }

    [Fact]
    public void Coming_back_to_a_kept_seat_after_a_match_still_moves()
    {
        NetClient[] all = Start(2);
        // 打完一整局，輸入編號累積到一千多；回到大廳
        Tick(41 * MatchConfig.TickRate + 80);
        Assert.NotNull(all[0].Lobby);
        // 在大廳離開，朋友先和電腦開打，回來接手一個電腦
        ulong token = all[1].Token;
        _host.Disconnected(2);
        _clients.Remove(2);
        all[0].SetRoom(all[0].Lobby!.Settings with { Bots = true });
        Tick(5);
        all[0].SetReady(true);
        Tick(10 + 5);
        Assert.Equal(MatchPhase.Playing, _host.Sim!.Phase);
        var back = new NetClient("客2", token, Profession.Commoner) { Send = (p, _) => _host.Receive(3, p) };
        _clients[3] = back;
        _host.Connected(3);
        back.Connected();
        Tick(5);
        float from = _host.Sim.Players[back.LocalId].Motion.Pos.X;
        for (int i = 0; i < 30; i++) { _host.Tick(); all[0].Step(Buttons.None); back.Step(Buttons.Right); }
        Assert.True(_host.Sim.Players[back.LocalId].Motion.Pos.X > from + 20, "回來的人按了右卻沒有動");
    }

    [Fact]
    public void The_champion_stays_champion_after_leaving()
    {
        NetClient[] all = Start(2, series: 3);
        Tick(41 * MatchConfig.TickRate + 80);
        for (int round = 2; round <= 3; round++) { PlayRound(all, 50); Tick(80); }
        _host.Disconnected(2);
        _clients.Remove(2);
        Tick(MatchConfig.TickRate * 6 * 60); // 座位也不留了
        Assert.Equal("客2", all[0].Lobby!.Series!.Standings[0].Name);
        // 換人來打就是新的一輪
        NetClient late = Join();
        PlayRound([all[0], late], 0);
        Assert.Equal((1, 2), (late.Series.Rounds, late.Series.Standings.Length));
    }

    [Fact]
    public void Watching_the_whole_series_does_not_hand_out_the_crown()
    {
        NetClient[] all = [Join(), Join()];
        all[0].SetRoom(all[0].Lobby!.Settings with { Bots = true, Series = 3 });
        Tick(5);
        all[1].Rest(true);
        Tick(5);
        for (int round = 1; round <= 3; round++)
        {
            all[0].SetReady(true);
            Tick(60);
            Tick(39 * MatchConfig.TickRate + 10);
            Assert.Equal(MatchPhase.Finished, _host.Sim!.Phase);
            if (round < 3) Tick(80);
        }
        SeriesInfo over = all[0].Series;
        // 只有一個人真的打過，沒有贏過誰
        Assert.Equal((3, 1), (over.Rounds, over.Standings.Length));
        Assert.False(over.Crowns(over.Standings[0].Name));
    }

    /// <summary>從大廳打完一局，讓第二位多拿一些氣運，停在結算。</summary>
    private void PlayRound(NetClient[] all, int extra)
    {
        foreach (NetClient c in all) c.SetReady(true);
        Tick(60);
        _host.Sim!.Players[1].Luck += extra;
        Tick(39 * MatchConfig.TickRate + 10);
        Assert.Equal(MatchPhase.Finished, _host.Sim.Phase);
    }

    [Fact]
    public void Series_adds_up_luck_until_the_last_round_and_then_starts_over()
    {
        NetClient[] all = Start(2);
        Tick(41 * MatchConfig.TickRate + 80);
        Assert.Equal((0, 0), (all[0].Series.Games, all[0].Lobby!.Series!.Games));
        all[0].SetRoom(all[0].Lobby!.Settings with { Series = 3 });
        Tick(10);
        int total = 0;
        for (int round = 1; round <= 3; round++)
        {
            PlayRound(all, 50);
            total += _host.Sim!.Players[1].Luck;
            Assert.Equal((round, 3, ("客2", total)), (all[0].Series.Rounds, all[0].Series.Games, all[0].Series.Standings[0]));
            Assert.Equal(round == 3, all[1].Series.Crowns("客2"));
            // 分出總冠軍的那一局才告訴後端
            SeriesResult? told = _reports[^1].Series;
            if (round < 3) Assert.Null(told);
            else Assert.Equal((3, new SeriesScore("客2", total)), (told!.Games, told.Standings[0]));
            Tick(80);
            Assert.Equal((round, ("客2", total)), (all[0].Lobby!.Series!.Rounds, all[0].Lobby!.Series!.Standings[0]));
            // 換玩法或時間接著算；離線又回來分數還在
            if (round == 1) all[0].SetRoom(all[0].Lobby!.Settings with { Twist = Twist.Both });
            if (round == 2)
            {
                _host.Disconnected(2);
                _clients.Remove(2);
                Tick(30);
                Assert.Single(all[0].Lobby!.Seats);
                Assert.Equal(("客2", total), all[0].Lobby!.Series!.Standings[0]);
                var back = new NetClient("客2", all[1].Token, Profession.Commoner) { Send = (p, _) => _host.Receive(2, p) };
                _clients[2] = all[1] = back;
                _host.Connected(2);
                back.Connected();
            }
            Tick(10);
            Assert.Equal((round, ("客2", total)), (all[0].Lobby!.Series!.Rounds, all[0].Lobby!.Series!.Standings[0]));
        }
        SeriesInfo over = all[0].Lobby!.Series!;
        Assert.False(over.Crowns(over.Standings[1].Name));
        Assert.False((over with { Standings = [("客2", 9)] }).Crowns("客2"));
        Assert.False((over with { Standings = [("客2", 9), ("客", 9)] }).Crowns("客2"));
        // 再開局就是新的一輪
        PlayRound(all, 0);
        Assert.Equal((1, _host.Sim!.Players[1].Luck), (all[0].Series.Rounds, all[0].Series.Standings.Single(s => s.Name == "客2").Score));
        Tick(80);
        // 改成分隊，算法不同，重新算
        all[0].SetRoom(all[0].Lobby!.Settings with { Teamed = true });
        Tick(10);
        Assert.Equal(0, all[0].Lobby!.Series!.Rounds);
        Assert.All(all[0].Lobby!.Series!.Standings, s => Assert.Equal(0, s.Score));
        PlayRound(all, 50);
        Assert.Equal(_host.Sim!.Players.Select(p => p.Luck).OrderDescending(), all[0].Series.Standings.Select(s => s.Score));
    }

    [Fact]
    public void Nobody_wins_a_tie_and_a_team_wins_together()
    {
        MatchSim Sim(params int[] teams) => new(Maps.All[0], [.. teams.Select((_, i) => $"{i}")], 1, null, null, teams);
        MatchSim solo = Sim(0, 0, 0), team = Sim(1, 2, 2, 1);
        Assert.Empty(Teams.Winners(solo.Players));
        solo.Players[2].Luck++;
        Assert.Equal([2], Teams.Winners(solo.Players));
        Assert.Empty(Teams.Winners(team.Players));
        team.Players[1].Luck++;
        Assert.Equal([1, 2], Teams.Winners(team.Players));

        // 兩個人各 100 對一個人 100：總和差一倍，平均一樣
        MatchSim uneven = Sim(1, 1, 2);
        Assert.Empty(Teams.Winners(uneven.Players));
        uneven.Players[2].Luck += 2;
        Assert.Equal([2], Teams.Winners(uneven.Players));
        MatchSnapshot seen = MatchSnapshot.Capture(uneven, 0);
        Assert.Equal((100, 102), (seen.TeamLuck(Teams.Red), seen.TeamLuck(Teams.Blue)));
    }

    [Fact]
    public void Latecomer_watches_and_plays_the_next_match()
    {
        NetClient[] all = Start(2);
        Tick(60);
        NetClient late = Join();
        Tick(30);
        Assert.NotEqual(0ul, late.Token);
        Assert.Equal(2, all[0].Current!.Players.Length);
        Assert.Equal((NetState.Playing, true, true, 0), (late.State, late.Watching, late.Covered, late.LocalId));
        // 觀戰的人按什麼都不影響場上，畫面跟得上
        for (int i = 0; i < 30; i++) { _host.Tick(); foreach (NetClient c in _clients.Values) c.Step(c == late ? Buttons.Right | Buttons.Bomb : Buttons.None); }
        Assert.Empty(_host.Sim!.Bombs);
        Assert.Equal(_host.Sim.Players[0].Motion.Pos, late.Current!.Players[0].Pos);
        Tick(41 * MatchConfig.TickRate);
        foreach (NetClient c in (NetClient[])[.. all, late]) c.SetReady(true);
        Tick(10);
        Assert.All((NetClient[])[.. all, late], c => Assert.Equal((NetState.Playing, 3), (c.State, c.Current!.Players.Length)));
    }

    /// <summary>四人局坐滿真人，第五個朋友不必等整局打完才進得來。</summary>
    [Fact]
    public void Fifth_friend_watches_when_every_seat_is_a_person()
    {
        NetClient[] all = [.. Enumerable.Range(0, 4).Select(_ => Join())];
        all[0].SetRoom(all[0].Lobby!.Settings with { FillTo = 4 });
        foreach (NetClient c in all) c.SetReady(true);
        Tick(60);
        Assert.Equal((4, true, false), (_host.Sim!.Players.Count, _host.CanJoin, _host.CanPlayNow));
        NetClient late = Join();
        // 他跟著看的人離線後改由電腦代打，就換看下一個人
        _host.Disconnected(1);
        _clients.Remove(1);
        Tick(30);
        Assert.Equal((NetState.Playing, true, 1), (late.State, late.Watching, late.LocalId));
        Tick(41 * MatchConfig.TickRate);
        NetClient[] next = [.. all[1..], late];
        foreach (NetClient c in next) c.SetReady(true);
        Tick(10);
        Assert.All(next, c => Assert.Equal((NetState.Playing, false), (c.State, c.Watching)));
    }

    [Fact]
    public void Watcher_switches_who_to_follow()
    {
        NetClient[] all = Start(3);
        Tick(60);
        NetClient late = Join();
        Tick(5);
        void Press(Buttons key) { _host.Tick(); foreach (NetClient c in _clients.Values) c.Step(c == late ? key : Buttons.None); }
        List<int> seen = [];
        foreach (Buttons key in (Buttons[])[Buttons.Right, Buttons.Right, Buttons.Right, Buttons.Left])
        {
            // 按住不放只換一次
            for (int i = 0; i < 20; i++) Press(key);
            Assert.True(late.Watching);
            seen.Add(late.LocalId);
            Tick(1);
        }
        Assert.Equal([1, 2, 0, 2], seen);
        Tick(5);
        Assert.Equal(_host.Sim!.Players[2].Motion.Pos, late.Current!.Players[2].Pos);

        // 連按時伺服器不會每次都重送
        int before = late.MatchNumber;
        for (int i = 0; i < 20; i++) Press(i % 2 == 0 ? Buttons.Right : Buttons.None);
        Assert.InRange(late.MatchNumber - before, 1, 3);

        // 有下場的人不能用，指定不存在的人算壞封包
        int bad = _host.BadPackets, started = all[0].MatchNumber;
        _host.Receive(1, Wire.Watch(1));
        Tick(1);
        Assert.Equal((0, started, bad), (all[0].LocalId, all[0].MatchNumber, _host.BadPackets));
        _host.Receive(4, Wire.Watch(3));
        Assert.Equal(bad + 1, _host.BadPackets);
    }

    [Fact]
    public void Watcher_moves_on_when_the_followed_player_leaves()
    {
        Start(3);
        Tick(60);
        NetClient late = Join();
        Tick(5);
        _host.Disconnected(1);
        _clients.Remove(1);
        Tick(5);
        Assert.Equal((true, 1), (late.Watching, late.LocalId));
        // 觀戰的人不算在場，也不會讓對局撐下去
        _host.Disconnected(2);
        _clients.Remove(2);
        Tick(21 * MatchConfig.TickRate);
        Assert.True(_host.Sim!.TicksLeft < 10 * MatchConfig.TickRate);
    }

    [Fact]
    public void Public_rooms_always_have_bots()
    {
        MatchHost room = Create(new() { LengthLocked = true });
        NetClient a = Join(room);
        a.SetRoom(a.Lobby!.Settings with { Bots = false });
        a.SetRoom(a.Lobby!.Settings with { Series = 3 });
        a.Rest(true);
        Assert.False(a.Lobby!.Seats[0].Rest);
        Assert.Equal((true, 0), (a.Lobby.Settings.Bots, a.Lobby.Settings.Series));
    }

    [Fact]
    public void Bot_button_goes_through_every_choice()
    {
        var s = new RoomSettings(null, BotLevel.Easy, 300);
        Assert.Equal([(BotLevel.Normal, true), (BotLevel.Hard, true), (BotLevel.Hard, false), (BotLevel.Easy, true)],
            Enumerable.Range(0, 4).Select(_ => { s = s.NextBots(); return (s.BotLevel, s.Bots); }));
    }

    [Fact]
    public void Everyone_sees_the_title_and_pal_a_friend_has_in_the_lobby_and_the_match()
    {
        NetClient host = Join();
        int bomber = Titles.Worn.ToList().IndexOf(Titles.Bomber);
        var friend = new NetClient("客2", 0, Profession.Commoner, title: bomber, pal: 3, dye: 5, suits: 8) { Send = (p, _) => _host.Receive(2, p) };
        _clients[2] = friend;
        _host.Connected(2);
        friend.Connected();
        Assert.Equal([0, bomber], host.Lobby!.Seats.Select(s => s.Title));
        Assert.Equal([(0, 0), (5, 3)], host.Lobby.Seats.Select(s => (s.Dye, s.Pal)));
        Assert.Equal([0, 8], host.Lobby.Seats.Select(s => s.Suits));
        // 進房之後還能換
        friend.Dress(bomber, 7, 2, 0);
        Assert.Equal(0, host.Lobby.Seats[1].Suits);
        Assert.Equal((bomber, 7, 2), (host.Lobby.Seats[1].Title, host.Lobby.Seats[1].Pal, host.Lobby.Seats[1].Dye));
        friend.Dress(bomber, 3, 5, 9);
        host.SetRoom(host.Lobby.Settings with { FillTo = 4 });
        host.SetReady(true);
        friend.SetReady(true);
        Tick(10);
        // 電腦不戴稱號
        Assert.Equal(["", Titles.Bomber, "", ""], Enumerable.Range(0, 4).Select(host.TitleOf));
        Assert.Equal([0, 3, 0, 3], Enumerable.Range(0, 4).Select(host.PalOf)); // 後兩個是阿福與錢半仙
        Assert.Equal([0, 5, 0, 0], Enumerable.Range(0, 4).Select(host.DyeOf));
        Assert.Equal([0, 9, 0, 0], host.Suits);
        // 快照名單重送之後還在
        _host.Disconnected(2);
        Tick(5);
        Assert.Equal((Titles.Bomber, 3), (host.TitleOf(1), host.PalOf(1)));
    }

    [Theory]
    [InlineData(new int[0], new[] { 0, 1, 2, 3 })]
    [InlineData(new[] { 2 }, new[] { 1, 0, 2, 3 })]
    [InlineData(new[] { 3, 3, 0, 1 }, new[] { 2, 1, 3, 0 })]
    public void Everyone_gets_a_different_color_and_the_first_to_ask_gets_the_one_they_want(int[] wishes, int[] given) =>
        Assert.Equal(given, Dyeing.Share(wishes, 4));

    [Fact]
    public void Some_bots_bring_a_pal()
    {
        int[] pals = [.. BotTrait.Cast.Select(b => Pals.OfBot(b.Name))];
        Assert.Equal(3, pals.Count(p => p > 0));
        Assert.All(pals, p => Assert.InRange(p, 0, Pals.Names.Count - 1));
    }

    [Fact]
    public void Unknown_pal_is_refused()
    {
        _host.Connected(9);
        _host.Receive(9, Wire.Hello("客", 0, Profession.Commoner, pal: Pals.Names.Count));
        Assert.Equal(0, _host.HumanCount);
    }

    [Fact]
    public void Unknown_title_is_refused()
    {
        _host.Connected(9);
        _host.Receive(9, Wire.Hello("客", 0, Profession.Commoner, title: Titles.Worn.Count));
        Assert.Equal(0, _host.HumanCount);
    }
}
