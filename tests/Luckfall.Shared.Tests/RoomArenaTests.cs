using Luckfall.Shared;

namespace Luckfall.Tests;

/// <summary>房主在自己開的房裡用自己做的場地。</summary>
public class RoomArenaTests
{
    private static readonly HostConfig Short = new() { Match = new() { CountdownTicks = 5, MatchTicks = 40 }, ResultTicks = 10, Start = LobbyStart.HostReady };
    private static readonly string Mine = Snowy("我家").ToCode(), Yours = ArenaDraft.From(3, "你家").ToCode();

    private static ArenaDraft Snowy(string name)
    {
        ArenaDraft draft = ArenaDraft.Blank(name);
        draft.Sky = Weather.Snow;
        return draft;
    }

    private readonly Dictionary<int, NetClient> _clients = [];
    private readonly List<MatchReport> _reports = [];
    private MatchHost _host = null!;

    private NetClient[] Open(HostConfig config, int people = 2)
    {
        _host = new(config, 5) { Send = (c, packet, _) => _clients[c].Receive(packet), Kick = _ => { }, MatchEnded = _reports.Add };
        return [.. Enumerable.Range(0, people).Select(_ => Join())];
    }

    private NetClient Join()
    {
        int c = _clients.Count + 1;
        var client = _clients[c] = new($"客{c}") { Send = (p, _) => _host.Receive(c, p) };
        _host.Connected(c);
        client.Connected();
        return client;
    }

    private void Tick(int n = 1) { for (int i = 0; i < n; i++) { _host.Tick(); foreach (NetClient c in _clients.Values) c.Step(Buttons.None); } }

    /// <summary>檢查在背景跑，所以要等真實時間；兩次送出之間另有間隔。</summary>
    /// <param name="pause">每個 tick 等幾毫秒。</param>
    private void Settle(Func<bool>? until = null, int pause = 10)
    {
        for (int i = 0; i < 400 && until?.Invoke() != true; i++) { Tick(); if (until != null || i % 10 == 0) Thread.Sleep(until != null ? pause : 1); }
    }

    private void Use(string code)
    {
        Tick(90);
        _clients[1].SetArena(code);
        Settle(() => _clients[1].Lobby!.Arena == code);
        Assert.Equal(code, _clients[1].Lobby!.Arena);
    }

    [Fact]
    public void Everyone_plays_on_the_hosts_own_arena_including_people_who_come_late()
    {
        NetClient[] all = Open(Short with { Match = new() { CountdownTicks = 5, MatchTicks = 200 } });
        all[1].SetReady(true);
        Use(Mine);
        Assert.Equal(Mine, all[1].Lobby!.Arena);
        Assert.All(all[1].Lobby!.Seats, s => Assert.False(s.Ready)); // 換場地要重新同意

        foreach (NetClient c in all) c.SetReady(true);
        Tick(5);
        NetClient late = Join();
        Tick(5);
        Assert.All([.. all, late], c => Assert.Equal((NetState.Playing, "我家"), (c.State, c.Map.Name)));
        Assert.Equal(ArenaDraft.FromCode(Mine)!.Rows, late.Map.Rows);
        // 畫的時候指定的天候，每個人看到的都一樣
        Assert.Equal(Weather.Snow, late.Map.Sky);
        Assert.Equal("我家", _host.Sim!.Map.Name);

        while (_reports.Count == 0) Tick();
        Assert.Equal((MatchReport.OwnArena, true), (_reports[0].Map, _reports[0].Casual));
        while (all[0].State != NetState.Lobby) Tick();
        Assert.Equal(Mine, all[0].Lobby!.Arena); // 下一局繼續用
    }

    /// <summary>結算時送來的場地給下一局用，不取消大家按過的「再來一局」；結算中看到的仍是剛打完的那張。</summary>
    /// <param name="rush">檢查還沒完成，大家就都按了。</param>
    [Theory, InlineData(false), InlineData(true)]
    public void Arena_sent_after_a_match_is_for_the_next_one(bool rush)
    {
        NetClient[] all = Open(Short with { ResultTicks = 3000 });
        Use(Mine);
        foreach (NetClient c in all) c.SetReady(true);
        while (_reports.Count == 0) Tick();
        Tick(90);
        all[0].SetArena(Yours);
        all[0].SetArena(""); // 結算時不能取消
        for (int i = 0; i < (rush ? 1 : 20); i++) { Tick(); Thread.Sleep(rush ? 0 : 10); }
        Assert.All(all, c => Assert.Equal((NetState.Playing, "我家"), (c.State, c.Map.Name)));
        Assert.Equal("我家", _host.Sim!.Map.Name);

        foreach (NetClient c in all) c.SetReady(true);
        Settle(() => _host.Sim?.Map.Name == "你家", pause: 33);
        Tick();
        Assert.Equal("你家", _host.Sim!.Map.Name);
        Assert.All(all, c => Assert.Equal((NetState.Playing, "你家"), (c.State, c.Map.Name)));
    }

    [Fact]
    public void Arena_sent_after_a_match_is_dropped_when_the_host_leaves()
    {
        NetClient[] all = Open(Short with { ResultTicks = 100 });
        Use(Mine);
        foreach (NetClient c in all) c.SetReady(true);
        while (_reports.Count == 0) Tick();
        Tick(90);
        all[0].SetArena(Yours);
        _host.Disconnected(1);
        _clients.Remove(1);
        Settle(() => all[1].State == NetState.Lobby, pause: 20);
        Tick(5);
        Assert.Equal(Mine, all[1].Lobby!.Arena);
    }

    [Fact]
    public void Watchers_see_it_too()
    {
        NetClient[] all = Open(Short with { Bots = false, Match = new() { CountdownTicks = 5, MatchTicks = 200 } });
        Use(Mine);
        foreach (NetClient c in all) c.SetReady(true);
        Tick(5);
        NetClient late = Join();
        Tick(3);
        Assert.Equal((true, "我家"), (late.Watching, late.Map.Name));
    }

    [Fact]
    public void Picking_a_built_in_map_or_an_empty_code_goes_back()
    {
        NetClient host = Open(Short)[0];
        Use(Mine);
        host.SetRoom(host.Lobby!.Settings with { MapIndex = 2 });
        Tick();
        Assert.Equal(("", 2), (host.Lobby!.Arena, host.Lobby.MapIndex));
        Use(Yours);
        host.SetRoom(host.Lobby!.Settings with { MatchSeconds = 180 });
        Tick();
        Assert.Equal(Yours, host.Lobby!.Arena); // 改別的設定不影響場地
        host.SetArena("");
        Tick();
        Assert.Equal("", host.Lobby!.Arena);
    }

    /// <summary>檢查還沒完成就全員準備，會等結果，不會先用舊場地開打。</summary>
    [Fact]
    public void Match_waits_for_the_check()
    {
        NetClient[] all = Open(Short);
        Tick(90);
        all[0].SetArena(Mine);
        foreach (NetClient c in all) c.SetReady(true);
        Settle(() => all[0].Lobby!.Arena == Mine, pause: 33);
        Assert.Null(_host.Sim);
        Assert.All(all[0].Lobby!.Seats, s => Assert.False(s.Ready));
    }

    [Fact]
    public void Only_a_friends_room_host_may_and_only_with_a_playable_arena()
    {
        ArenaDraft broken = ArenaDraft.Blank("壞的");
        broken.Paint(1, broken.Height - 3, broken.Width - 2, broken.Height - 3, '.');
        NetClient[] all = Open(Short);
        Tick(90);
        all[1].SetArena(Mine);
        Settle();
        foreach (string bad in (string[])[broken.ToCode(), "LF1-亂寫", "x", new('A', Wire.MaxArenaCode)]) { Tick(90); all[0].SetArena(bad); Settle(); }
        Assert.Equal("", all[0].Lobby!.Arena);

        foreach (HostConfig closed in (HostConfig[])[Short with { Start = LobbyStart.Always, LobbyTicks = 9000 }, Short with { MapIndex = 1 }])
        {
            _clients.Clear();
            NetClient host = Open(closed)[0];
            Tick(90);
            host.SetArena(Mine);
            Settle();
            Assert.Equal("", host.Lobby!.Arena);
        }
    }

    /// <summary>伺服器的執行緒池被別的工作占滿時，檢查照樣進行。</summary>
    [Fact]
    public void Check_does_not_wait_for_a_busy_thread_pool()
    {
        var release = new ManualResetEventSlim();
        for (int i = 0; i < 200; i++) _ = Task.Run(release.Wait);
        try { Open(Short); Use(Mine); }
        finally { release.Set(); }
    }

    [Fact]
    public void Repeated_requests_are_ignored_for_a_while()
    {
        NetClient host = Open(Short)[0];
        Use(Mine);
        for (int i = 0; i < 20; i++) { host.SetArena(Yours); Tick(); Thread.Sleep(5); }
        Assert.Equal(Mine, host.Lobby!.Arena);
    }

    /// <summary>最大、最亂的場地也過得了伺服器的封包大小限制。</summary>
    [Fact]
    public void Largest_arena_passes_the_guard()
    {
        var rng = new DetRandom(4);
        ArenaDraft draft = ArenaDraft.From(Maps.All.Select((m, i) => (m.Width * m.Height, i)).Max().i, "一二三四五六七八");
        for (int y = 1; y < draft.Height - 1; y++)
            for (int x = 1; x < draft.Width / 2; x++) draft.Paint(x, y, x, y, ArenaDraft.Tiles[rng.Range(0, ArenaDraft.Tiles.Length - 1)]);
        byte[] packet = Wire.Arena(draft.ToCode());
        Assert.InRange(packet.Length, 600, new GuardConfig().MaxPacketBytes);

        var guard = new ConnectionGuard(new());
        Assert.True(guard.Accept(1, "1.2.3.4"));
        Assert.True(guard.Allow(1, packet.Length, out _));
        // 額度照大小扣，大封包灌不進比小封包更多的流量
        int more = 0;
        while (guard.Allow(1, packet.Length, out _)) more++;
        Assert.InRange(more, 1, new GuardConfig().PacketBurst / 3);
    }
}
