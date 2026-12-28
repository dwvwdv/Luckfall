using System.Runtime.CompilerServices;
using Luckfall.Client;
using Luckfall.Shared;

namespace Luckfall.Tests;

/// <summary>快捷喊話：送達、限速、越界、斷線與離開。</summary>
public class ShoutTests
{
    private static readonly HostConfig Config = new()
    {
        LobbyTicks = 60, ResultTicks = 60, Match = new() { CountdownTicks = 60, MatchTicks = 60 * 30 },
    };

    /// <summary>三個真人的對局，記下每個人畫面上出現過的喊話。</summary>
    private sealed class Room
    {
        public FakeNetwork Net { get; }
        public List<(int Connection, NetClient Client)> Players { get; }
        private readonly Dictionary<NetClient, List<Shout>> _heard = [];

        public Room(HostConfig? config = null)
        {
            Net = new(config ?? Config);
            Players = [.. Enumerable.Range(0, 3).Select(i => Net.Join($"P{i}"))];
            Net.Tick(5);
            foreach (var p in Players) p.Client.SetReady(true);
            Run(5);
            Assert.All(Players, p => Assert.NotNull(p.Client.Current));
        }

        public void Run(int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                Net.Tick();
                foreach (var (_, c) in Players)
                {
                    c.Step(Buttons.None);
                    Heard(c).AddRange(c.Said);
                }
            }
        }

        private List<Shout> Heard(NetClient c) => _heard.TryGetValue(c, out var list) ? list : _heard[c] = [];
        /// <summary>只看真人喊的，電腦偶爾也會插話。</summary>
        public IEnumerable<Shout> HeardBy(int i) => Heard(Players[i].Client).Where(s => s.PlayerId < 3);
    }

    [Fact]
    public void Everyone_sees_a_shout_once_during_countdown_and_play()
    {
        var room = new Room();
        Assert.Equal(MatchPhase.Countdown, room.Net.Host.Sim!.Phase);
        room.Players[0].Client.Say(0);
        room.Run(80);
        Assert.Equal(MatchPhase.Playing, room.Net.Host.Sim.Phase);
        room.Players[1].Client.Say(3);
        room.Run(5);
        for (int i = 0; i < 3; i++) Assert.Equal([new(0, 0), new(1, 3)], room.HeardBy(i));
    }

    [Fact]
    public void Own_shout_shows_on_the_next_step_despite_latency()
    {
        var room = new Room();
        room.Net.Delay = 10;
        NetClient me = room.Players[0].Client;
        me.Say(2);
        me.Step(Buttons.None);
        Assert.Equal([new(0, 2)], me.Said);
        me.Step(Buttons.None);
        Assert.Empty(me.Said);
        room.Run(9);
        Assert.Empty(room.HeardBy(1));
        room.Run(15);
        Assert.Equal([new(0, 2)], room.HeardBy(1));
        Assert.Empty(room.HeardBy(0)); // 伺服器不會再送一次給自己
    }

    [Fact]
    public void Client_drops_shouts_that_come_too_fast()
    {
        var room = new Room();
        for (int i = 0; i < Shouts.GapTicks * 2; i++) { room.Players[0].Client.Say(1); room.Run(1); }
        room.Run(3);
        for (int i = 0; i < 3; i++) Assert.Equal(2, room.HeardBy(i).Count());
    }

    [Fact]
    public void Server_limits_a_client_that_ignores_the_rules()
    {
        var room = new Room();
        for (int i = 0; i < Shouts.HostGapTicks * 3; i++)
        {
            for (int n = 0; n < 3; n++) room.Net.Host.Receive(room.Players[0].Connection, Wire.Say(1));
            room.Run(1);
        }
        room.Run(3);
        Assert.Equal(3, room.HeardBy(1).Count());
        // 別人的額度不受影響
        room.Players[2].Client.Say(3);
        room.Run(3);
        Assert.Contains(new(2, 3), room.HeardBy(1));
    }

    [Fact]
    public void Unknown_or_truncated_shouts_are_rejected_without_using_the_quota()
    {
        var room = new Room();
        int c = room.Players[0].Connection;
        room.Net.Host.Receive(c, [(byte)MessageKind.Say, (byte)Shouts.Lines.Count]);
        room.Net.Host.Receive(c, [(byte)MessageKind.Say, 255]);
        room.Net.Host.Receive(c, [(byte)MessageKind.Say]);
        Assert.Equal(3, room.Net.Host.BadPackets);
        room.Net.Host.Receive(c, Wire.Say(3));
        room.Run(3);
        Assert.Equal([new(0, 3)], room.HeardBy(1));
        Assert.All(Shouts.Lines, l => Assert.InRange(l.Length, 1, 4));
    }

    [Fact]
    public void Every_line_reaches_the_others()
    {
        var room = new Room();
        for (int line = 0; line < Shouts.Lines.Count; line++)
        {
            room.Players[0].Client.Say(line);
            room.Run(Shouts.GapTicks + 1);
            Assert.Contains(new(0, line), room.HeardBy(1));
        }
    }

    /// <summary>加了新的一句卻忘了配聲音，喊出來就會當掉。</summary>
    [Fact]
    public void Every_line_has_its_own_sound()
    {
        string audio = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", "assets", "audio"));
        Assert.Equal(Shouts.Lines.Count, Directory.GetFiles(audio, "shout_*.wav").Length);
        static string Here([CallerFilePath] string path = "") => path;
    }

    [Fact]
    public void Picked_lines_stay_four_different_ones()
    {
        Assert.Equal([0, 1, 2, 3], Shouts.Pick([]));
        Assert.Equal([0, 1, 2, 3], Shouts.Pick([4, 4, 5, 6]));
        Assert.Equal([0, 1, 2, 3], Shouts.Pick([4, 5, 6, Shouts.Lines.Count]));
        Assert.Equal([9, 5, 6, 7], Shouts.Pick([9, 5, 6, 7]));
        Assert.Equal([0, 8, 2, 3], Shouts.Put([0, 1, 2, 3], 1, 8));
        // 已經在別的位置就對調
        Assert.Equal([3, 1, 2, 0], Shouts.Put([0, 1, 2, 3], 0, 3));
        Assert.Equal([0, 1, 2, 3], Shouts.Put([0, 1, 2, 3], 2, 2));
    }

    [Fact]
    public void Client_ignores_a_shout_from_a_player_that_does_not_exist()
    {
        var room = new Room();
        NetClient me = room.Players[0].Client;
        me.Receive(Wire.Said(new(200, 0)));
        me.Step(Buttons.None);
        Assert.Empty(me.Said);
        Assert.Throws<InvalidDataException>(() => me.Receive([(byte)MessageKind.Said, 0, 99]));
    }

    [Fact]
    public void Lobby_and_result_screen_do_not_relay_shouts()
    {
        var net = new FakeNetwork(Config);
        var (a, _) = net.Join("甲");
        NetClient other = net.Join("乙").Client;
        net.Tick(3);
        net.Host.Receive(a, Wire.Say(0));
        net.Tick(3);
        Assert.Equal(NetState.Lobby, other.State);
        Assert.Empty(other.Said);

        var room = new Room(Config with { Match = new() { CountdownTicks = 5, MatchTicks = 60 } });
        while (room.Net.Host.Sim!.Phase != MatchPhase.Finished) room.Run(1);
        room.Net.Host.Receive(room.Players[0].Connection, Wire.Say(0));
        room.Run(5);
        Assert.Empty(room.HeardBy(1));
    }

    [Fact]
    public void Reconnecting_keeps_the_limit_and_both_directions_still_work()
    {
        var room = new Room();
        ulong token = room.Players[1].Client.Token;
        room.Players[1].Client.Say(0);
        room.Run(2);
        room.Net.Drop(room.Players[1].Connection);
        // 離線期間別人喊的不會補送
        room.Players[0].Client.Say(1);
        room.Run(5);
        room.Players[1] = room.Net.Join("P1", token);
        room.Run(5);
        Assert.Equal(1, room.Players[1].Client.LocalId);
        Assert.Empty(room.HeardBy(1));

        // 重連不能拿來繞過間隔
        room.Net.Host.Receive(room.Players[1].Connection, Wire.Say(3));
        room.Run(3);
        Assert.DoesNotContain(new(1, 3), room.HeardBy(0));
        room.Run(Shouts.GapTicks);
        room.Players[1].Client.Say(3);
        room.Players[0].Client.Say(2);
        room.Run(3);
        Assert.Contains(new(1, 3), room.HeardBy(0));
        Assert.Contains(new(0, 2), room.HeardBy(1));
    }

    [Fact]
    public void Someone_who_left_can_neither_shout_nor_disturb_the_others()
    {
        var room = new Room();
        int gone = room.Players[2].Connection;
        room.Net.Drop(gone);
        room.Players.RemoveAt(2);
        room.Net.Host.Receive(gone, Wire.Say(0));
        room.Players[0].Client.Say(1);
        // 由電腦代打的角色也不會替他說話
        room.Run(60 * 30);
        for (int i = 0; i < 2; i++) Assert.Equal([new(0, 1)], room.HeardBy(i));
        Assert.Equal(0, room.Net.Host.BadPackets);
    }

    [Fact]
    public void Bots_shout_now_and_then_but_never_change_the_match()
    {
        int total = 0;
        for (ulong seed = 1; seed <= 3; seed++)
        {
            LocalMatch Play() => new(Maps.All[0], 8, Profession.Commoner, BotLevel.Normal, seed, false, new() { MatchTicks = 120 * 30 });
            LocalMatch quiet = Play(), chatty = Play();
            int mine = 0, last = -1000;
            for (int t = 0; quiet.Current!.Phase != MatchPhase.Finished; t++)
            {
                chatty.Say(t % Shouts.Lines.Count);
                quiet.Step(Buttons.None);
                chatty.Step(Buttons.None);
                Assert.Equal(quiet.Events, chatty.Events);
                mine += chatty.Said.Count(s => s.PlayerId == 0);
                // 沒有真人按鍵時只剩電腦的
                if (quiet.Said.Count == 0) continue;
                Assert.DoesNotContain(quiet.Said, s => s.PlayerId == 0);
                Assert.True(t - last >= 8 * MatchConfig.TickRate);
                last = t;
                total++;
            }
            Assert.Equal(quiet.Current.Players.Select(p => (p.Luck, p.Pos)), chatty.Current!.Players.Select(p => (p.Luck, p.Pos)));
            Assert.True(mine > 60);
        }
        // 每分鐘平均不到四句，但不會完全沒聲音
        Assert.InRange(total / 6.0, .5, 4);
    }

    [Fact]
    public void Bots_pick_a_line_that_fits_what_happened()
    {
        HashSet<int> Said(int speaker, params GameEvent[] events)
        {
            HashSet<int> lines = [];
            for (ulong seed = 1; seed <= 600; seed++)
                if (new BotShouts(seed).React(events, id => id == speaker) is { } shout) lines.Add(shout.Line);
            return lines;
        }
        GameEvent Hit(int victim, int luck) => new(EventKind.PlayerHit, default, victim, 1, luck);
        string[] Words(HashSet<int> lines) => [.. lines.Order().Select(l => Shouts.Lines[l])];
        Assert.Equal(["還我氣運", "別跑"], Words(Said(2, Hit(2, 20))));
        Assert.Equal(["還我氣運", "不會吧", "饒了我吧"], Words(Said(2, Hit(2, 60))));
        Assert.Equal(["恭喜發財", "多謝", "來抓我啊"], Words(Said(1, Hit(2, 20))));
        Assert.Equal(["恭喜發財", "哈哈哈"], Words(Said(1, Hit(2, 20), Hit(3, 20))));
        Assert.Equal(["好險", "來抓我啊"], Words(Said(2, new GameEvent(EventKind.Warded, default, 2, 1))));
    }
}
