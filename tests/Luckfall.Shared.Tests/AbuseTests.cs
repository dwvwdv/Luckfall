using Luckfall.Shared;
using Xunit.Abstractions;

namespace Luckfall.Tests;

/// <summary>惡意客戶端：不經過 NetClient，直接對伺服器邏輯送任意封包。</summary>
public class AbuseTests(ITestOutputHelper output)
{
    private sealed class Server
    {
        public readonly RoomDirectory Rooms;
        public readonly HashSet<int> Kicked = [];
        public readonly Dictionary<int, List<byte[]>> Sent = [];

        public Server(int maxRooms, HostConfig? config = null, Func<string, EntryPass?>? redeem = null) => Rooms = new(config ?? new(), maxRooms, 3)
        {
            Send = (c, packet, _) => (Sent.TryGetValue(c, out var list) ? list : Sent[c] = []).Add(packet),
            Kick = c => { Kicked.Add(c); Rooms!.Disconnected(c); },
            Redeem = redeem,
        };

        public void Hello(int c, string room = "", ulong token = 0, string ticket = "", string name = "客", string address = "")
        {
            Rooms.Connected(c, address);
            Rooms.Receive(c, Wire.Hello(name, token, Profession.Commoner, room, ticket));
        }

        public void Tick(int n = 1) { for (int i = 0; i < n; i++) Rooms.Tick(); }
        public int Count(int c, MessageKind kind) => Sent.GetValueOrDefault(c, []).Count(p => p[0] == (byte)kind);
        public MatchHost Host(string code) => Rooms.Rooms.Single(r => r.Code == code).Host;
    }

    private static readonly byte[] WrongVersion = [(byte)MessageKind.Hello, 1];

    [Fact]
    public void Refused_connection_cannot_stay_by_asking_again()
    {
        var s = new Server(1);
        s.Rooms.Connected(1);
        for (int i = 0; i < 20; i++) { s.Rooms.Receive(1, WrongVersion); s.Tick(5); }
        Assert.Contains(1, s.Kicked);
    }

    [Fact]
    public void Second_hello_after_a_full_room_cannot_skip_the_ticket()
    {
        var s = new Server(2, redeem: t => t == "" ? null : new(Guid.NewGuid(), t, "ROOM"));
        for (int c = 1; c <= 9; c++) s.Hello(c, ticket: $"票{c}");
        Assert.Equal(1, s.Count(9, MessageKind.Reject));
        s.Rooms.Disconnected(1);
        s.Rooms.Receive(9, Wire.Hello("假名", 0, Profession.Commoner));
        Assert.Equal(7, s.Rooms.HumanCount);
    }

    [Fact]
    public void Abandoned_matches_do_not_lock_everyone_out()
    {
        var s = new Server(10);
        // 一個人輪流開房、開局、離開，每間都會為了重連保留
        for (int c = 0; c < 10; c++)
        {
            s.Hello(c, $"R{c}");
            s.Rooms.Receive(c, Wire.Ready(true));
            s.Tick(45);
            s.Rooms.Disconnected(c);
        }
        s.Hello(100, "NEW");
        Assert.Equal(0, s.Count(100, MessageKind.Reject));
        Assert.Equal(10, s.Rooms.RoomCount);
    }

    [Fact]
    public void One_address_cannot_open_every_room()
    {
        var s = new Server(10);
        for (int c = 0; c < 8; c++) s.Hello(c, room: $"R{c}", address: "203.0.113.5");
        Assert.Equal(3, s.Rooms.RoomCount);
        Assert.Equal(1, s.Count(7, MessageKind.Reject));
        // 進別人的房、別的位址開房都不受影響
        s.Hello(20, room: "OTHER", address: "203.0.113.6");
        s.Hello(21, room: "OTHER", address: "203.0.113.5");
        Assert.Equal(2, s.Host("OTHER").HumanCount);
        // 離開後就能再開
        s.Rooms.Disconnected(0);
        s.Tick(RoomDirectory.ReclaimTicks);
        s.Hello(22, room: "AGAIN", address: "203.0.113.5");
        Assert.Equal(1, s.Host("AGAIN").HumanCount);
    }

    [Fact]
    public void Lobby_changes_are_not_amplified_but_the_last_state_arrives()
    {
        var s = new Server(1);
        for (int c = 0; c < 8; c++) s.Hello(c);
        s.Tick(60);
        s.Sent.Clear();
        bool ready = false;
        // 八個人都用滿限流允許的每 tick 3 個
        for (int t = 0; t < 300; t++)
        {
            for (int i = 0; i < 3; i++) { ready = !ready; for (int c = 1; c < 8; c++) s.Rooms.Receive(c, Wire.Ready(ready)); }
            s.Tick();
        }
        int packets = s.Sent.Values.Sum(l => l.Count);
        output.WriteLine($"10 秒內送出 {packets} 個大廳封包、{s.Sent.Values.Sum(l => l.Sum(p => p.Length)) / 1024} KB");
        s.Rooms.Receive(1, Wire.Pick(Profession.FortuneTeller));
        s.Tick(10);
        LobbyInfo seen = Wire.ReadLobby(Wire.Open(s.Sent[0].Last()).Body);
        Assert.Equal((Profession.FortuneTeller, ready), (seen.Seats[1].Profession, seen.Seats[1].Ready));
        Assert.True(packets < 8 * 200, $"{packets} 個封包");
    }

    [Fact]
    public void Closing_a_room_drops_connections_it_was_still_refusing()
    {
        var s = new Server(2);
        for (int c = 0; c < 8; c++) { s.Hello(c, "A"); s.Rooms.Receive(c, Wire.Ready(true)); }
        s.Tick(5);
        for (int c = 0; c < 8; c++) s.Rooms.Disconnected(c);
        s.Tick(RoomDirectory.KeepEmptyTicks - 5);
        s.Hello(50, "A");
        s.Tick(60);
        Assert.Equal(0, s.Rooms.RoomCount);
        Assert.Contains(50, s.Kicked);
    }

    [Fact]
    public void Arena_names_and_chat_drop_invisible_letters_too()
    {
        ArenaDraft draft = ArenaDraft.Blank("\u3164");
        Assert.Equal("", draft.Name);
        draft.Name = "\u202e高\u2028\u3164台\u2e3b";
        Assert.Equal("高台", draft.Name);
        Assert.Equal("", Luckfall.Shared.Chat.Clean("\u3164\u2800"));
        Assert.Equal("來 一局", Luckfall.Shared.Chat.Clean("來\u2e3b 一局"));
    }

    [Fact]
    public void One_ipv6_network_counts_as_one_address()
    {
        var guard = new ConnectionGuard(new());
        Assert.Equal(new GuardConfig().MaxPerAddress, Enumerable.Range(1, 20).Count(i => guard.Accept(i, $"2001:db8:1:2::{i:x}")));
        Assert.True(guard.Accept(100, "2001:db8:1:3::1"));
        // 區網的 link-local 位址網段都一樣，仍要分開算
        Assert.Equal(20, Enumerable.Range(200, 20).Count(i => guard.Accept(i, $"fe80::{i:x}")));
        Assert.Equal(20, Enumerable.Range(300, 20).Count(i => guard.Accept(i, $"::ffff:10.0.0.{i - 299}")));
    }

    [Theory]
    [InlineData("\u200b \u200b", "無名氏")]
    [InlineData("小\u2028明\u2029", "小明")]
    [InlineData("\u3164\u2800\uffa0", "無名氏")]
    [InlineData("長\u2e3b\u2e3b名", "長名")]
    [InlineData("\U000e0041小\U000e0042明", "小明")]
    [InlineData("一二三四五六七 八", "一二三四五六七")]
    // 私用區的字在別人的畫面上是空白或方塊，附加符號疊太多會蓋到上下幾行
    [InlineData("\ue000\ue001\ue002", "無名氏")]
    [InlineData("小\uf8ff明", "小明")]
    [InlineData("a\u0336\u0336\u0336\u0336\u0336b", "a\u0336\u0336b")]
    public void Names_cannot_be_blank_or_break_lines(string raw, string expected) => Assert.Equal(expected, Wire.CleanName(raw));

    [Fact]
    public void Hostile_packets_never_escape_or_disturb_another_room()
    {
        var s = new Server(6, new() { LobbyTicks = 60, ResultTicks = 20, Match = new() { CountdownTicks = 2, MatchTicks = 300 } });
        s.Hello(1, "VICTIM");
        s.Rooms.Receive(1, Wire.Ready(true));
        s.Tick();
        var rng = new Random(11);
        var live = new HashSet<int>();
        var tokens = new List<ulong> { 0 };
        int next = 10, victimTick = 0, starts = 1;
        for (int t = 0; t < 6000; t++)
        {
            if (live.Count < 24) { live.Add(next); s.Rooms.Connected(next++); }
            foreach (int c in live.ToArray())
            {
                byte[] p = rng.Next(9) switch
                {
                    0 => Wire.Hello("敵", tokens[rng.Next(tokens.Count)], (Profession)rng.Next(4), $"E{rng.Next(5)}"),
                    1 or 2 => Wire.Ready(rng.Next(3) > 0),
                    3 => Wire.Pick((Profession)rng.Next(6)),
                    4 => Wire.Room(new(rng.Next(3) == 0 ? null : rng.Next(6), (BotLevel)rng.Next(4), RoomSettings.Lengths[rng.Next(RoomSettings.Lengths.Count)], Teamed: rng.Next(2) == 0, Twist: (Twist)rng.Next(5))),
                    7 => [(byte)MessageKind.Side, (byte)rng.Next(4)],
                    5 => Wire.Input((uint)rng.NextInt64(rng.Next(2) == 0 ? 2000 : uint.MaxValue + 1L), [.. Enumerable.Range(0, rng.Next(9)).Select(_ => (Buttons)rng.Next(256))]),
                    _ => [(byte)rng.Next(1, 40), .. Enumerable.Range(0, rng.Next(40)).Select(_ => (byte)rng.Next(256))],
                };
                if (rng.Next(6) == 0) p = p[..rng.Next(p.Length + 1)];
                if (rng.Next(6) == 0) p = [.. p, 255, 0, 1];
                if (rng.Next(6) == 0 && p.Length > 0) p[rng.Next(p.Length)] = (byte)rng.Next(256);
                s.Rooms.Receive(c, p);
                if (s.Sent.TryGetValue(c, out var got) && got.Find(x => x[0] == (byte)MessageKind.Welcome) is { } w) tokens.Add(BitConverter.ToUInt64(w, 1));
                if (rng.Next(60) == 0) s.Rooms.Disconnected(c);
                else if (!s.Kicked.Contains(c)) continue;
                live.Remove(c);
            }
            foreach (int c in s.Sent.Keys.Where(c => c != 1).ToArray()) s.Sent.Remove(c);
            if (s.Host("VICTIM").Sim == null) s.Rooms.Receive(1, Wire.Ready(true));
            s.Tick();
            // 受害者的房間每 tick 都前進一格
            if (s.Host("VICTIM").Sim is { Phase: MatchPhase.Playing } sim) { Assert.True(sim.Tick == victimTick + 1 || sim.Tick <= 3); victimTick = sim.Tick; }
            if (s.Count(1, MessageKind.MatchStart) > 0) starts++;
            s.Sent.Remove(1);
        }
        output.WriteLine($"連線 {next - 10}、憑證 {tokens.Count}、壞封包 {s.Rooms.BadPackets}");
        Assert.True(starts > 5);
        Assert.True(tokens.Count > 100);
        Assert.Equal(1, s.Host("VICTIM").HumanCount);
    }

    [Theory]
    [InlineData("honest")]
    [InlineData("skip")]     // 每次跳到允許的最遠序號
    [InlineData("stuff")]    // 一次塞滿整個視窗
    [InlineData("reverse")]  // 由新到舊
    [InlineData("burst")]    // 停一秒再一次補上
    public void Sequence_tricks_give_no_extra_distance_or_actions(string trick)
    {
        var config = new HostConfig { FillTo = 1, Match = new() { CountdownTicks = 1, MatchTicks = 100_000 } };
        (int Bombs, float Travel) Play(string how)
        {
            var s = new Server(2, config);
            s.Hello(1, "A");
            s.Rooms.Receive(1, Wire.Ready(true));
            s.Tick(3);
            MatchSim sim = s.Host("A").Sim!;
            uint seq = 0;
            int bombs = 0;
            float travel = 0;
            // 每兩格按一次放爆竹：放開再按才算一次
            Buttons Key(uint n) => Buttons.Right | (n % 2 == 0 ? Buttons.Bomb : 0);
            void Send(uint newest, int n) => s.Rooms.Receive(1, Wire.Input(newest, [.. Enumerable.Range(0, n).Select(i => Key(newest - (uint)(n - 1 - i)))]));
            for (int t = 0; t < 600; t++)
            {
                switch (how)
                {
                    case "honest": Send(++seq, 1); break;
                    case "skip": seq += 599; Send(seq, 2); Send(seq + 1, 1); break;
                    case "stuff": for (int i = 0; i < 3; i++) Send(seq += 8, 8); break;
                    case "reverse": seq += 24; for (uint i = 0; i < 3; i++) Send(seq - i * 8, 8); break;
                    case "burst": seq++; if (t % 30 == 29) for (uint i = 0; i < 30; i++) Send(seq - i, 1); break;
                }
                float x = sim.Players[0].Motion.Pos.X;
                s.Tick();
                float step = Math.Abs(sim.Players[0].Motion.Pos.X - x);
                if (!sim.Players[0].Stunned) Assert.True(step <= PlayerMotion.RunSpeed * MatchConfig.Dt + 8);
                travel += step;
                bombs += sim.Events.Count(e => e.Kind == EventKind.BombPlaced);
            }
            return (bombs, travel);
        }
        var (honest, got) = (Play("honest"), Play(trick));
        output.WriteLine($"{trick}: 爆竹 {got.Bombs}（正常 {honest.Bombs}）、移動 {got.Travel:F0}（正常 {honest.Travel:F0}）");
        Assert.True(got.Bombs <= honest.Bombs + 1);
    }

    [Fact]
    public void Snapshot_bytes_reveal_the_next_spawn_only_to_fortune_tellers()
    {
        var sim = new MatchSim(Maps.All[0], ["甲", "乙"], 7, new() { CountdownTicks = 1 }, [Profession.Commoner, Profession.FortuneTeller]);
        PlayerCard[] cards = [new("甲", Profession.Commoner), new("乙", Profession.FortuneTeller)];
        int early = 0;
        for (int t = 0; t < 3000; t++)
        {
            sim.Step([Buttons.None, Buttons.None]);
            Vec2?[] seen = [.. Enumerable.Range(0, 2).Select(i => Wire.ReadSnapshot(Wire.Open(Wire.Snapshot(MatchSnapshot.Capture(sim, i), 0, sim.Players[i].Motion)).Body, cards).State.PendingNatural)];
            Assert.Equal(sim.PendingNatural, seen[0]);
            if (seen[1] != null && seen[0] == null) early++;
        }
        Assert.True(early > 0);
    }

    [Fact]
    public void Random_lan_beacons_never_throw()
    {
        byte[] head = new LanBeacon(1, 7777, "", 1, false, true).Encode()[..^1];
        var rng = new Random(5);
        for (int i = 0; i < 50_000; i++)
        {
            byte[] tail = new byte[rng.Next(0, 110)];
            rng.NextBytes(tail);
            if (LanBeacon.Decode([.. head, .. tail]) is { } b) Assert.InRange(b.Host.EnumerateRunes().Count(), 1, Wire.MaxNameLength);
        }
    }
}
