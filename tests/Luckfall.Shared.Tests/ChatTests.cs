using Luckfall.Shared;

namespace Luckfall.Tests;

/// <summary>打字聊天：各階段送達、清理內容、限速與不合法的封包。</summary>
public class ChatTests
{
    private static readonly HostConfig Config = new()
    {
        LobbyTicks = 60, ResultTicks = 90, Match = new() { CountdownTicks = 10, MatchTicks = 60 },
    };

    private static List<ChatLine> Heard(NetClient c) => [.. c.TakeChat()];

    [Fact]
    public void Everyone_hears_it_in_lobby_match_and_result()
    {
        var net = new FakeNetwork(Config);
        NetClient a = net.Join("甲").Client, b = net.Join("乙").Client;
        void Run(int ticks) { for (int i = 0; i < ticks; i++) { net.Tick(); a.Step(Buttons.None); b.Step(Buttons.None); } }
        Run(3);
        Assert.Equal(NetState.Lobby, a.State);
        b.Chat("  大家  好 ");
        Run(3);
        Assert.Equal([new("乙", 1, "大家 好")], Heard(a));
        Assert.Equal([new("乙", 1, "大家 好")], Heard(b)); // 自己也由伺服器轉送，順序才一致

        a.SetReady(true);
        b.SetReady(true);
        Run(5);
        Assert.Equal(NetState.Playing, a.State);
        a.Chat("小心後面");
        Run(3);
        Assert.Equal([new("甲", a.LocalId, "小心後面")], Heard(b));

        while (net.Host.Sim!.Phase != MatchPhase.Finished) Run(1);
        b.Chat("gg");
        Run(3);
        Assert.Equal("gg", Heard(a).Last().Text);
    }

    [Theory]
    [InlineData("一\n二\r\n三", "一 二 三")]
    [InlineData("a\u202Eb\u200B\u0007c", "ab c")]
    [InlineData("   \t ", "")]
    [InlineData(null, "")]
    [InlineData("e\u0301\u0301\u0301\u0301\u0301", "e\u0301\u0301")]
    public void Text_is_cleaned(string? raw, string expected) => Assert.Equal(expected, Chat.Clean(raw));

    [Fact]
    public void Long_text_is_cut_and_always_fits_in_a_packet()
    {
        foreach (string unit in new[] { "福", "a", "\U0001F9E7", "字 " })
        {
            string text = Chat.Clean(string.Concat(Enumerable.Repeat(unit, 300)));
            Assert.InRange(text.EnumerateRunes().Count(), Chat.MaxLength - 1, Chat.MaxLength);
            Assert.True(Wire.Chat(text).Length <= new GuardConfig().MaxPacketBytes);
            Assert.Equal(text, Chat.Clean(text));
        }
    }

    [Fact]
    public void Flooding_is_limited_per_person()
    {
        var net = new FakeNetwork(Config with { LobbyTicks = 9000 });
        var (spammer, _) = net.Join("甲");
        NetClient b = net.Join("乙").Client, c = net.Join("丙").Client;
        net.Tick(3);
        for (int i = 0; i < 300; i++) { net.Host.Receive(spammer, Wire.Chat("洗版")); net.Tick(); }
        Assert.InRange(Heard(b).Count, ChatLimit.Burst + 5, ChatLimit.Burst + 7); // 十秒
        c.Chat("別鬧");
        net.Tick(3);
        Assert.Contains(new("丙", 2, "別鬧"), Heard(b));
    }

    [Fact]
    public void Honest_client_limit_never_exceeds_the_server_limit()
    {
        ChatLimit mine = new(ChatLimit.ClientSeconds), host = new(ChatLimit.HostSeconds);
        for (int t = 0; t < 3000; t++)
        {
            mine.Advance(MatchConfig.Dt);
            host.Advance(MatchConfig.Dt);
            if (mine.TryUse()) Assert.True(host.TryUse());
        }
    }

    [Fact]
    public void Strangers_empty_lines_and_broken_packets_reach_nobody()
    {
        var net = new FakeNetwork(Config);
        var (a, _) = net.Join("甲");
        NetClient b = net.Join("乙").Client;
        net.Tick(3);
        net.Host.Receive(999, Wire.Chat("沒進房的人"));
        net.Host.Receive(a, Wire.Chat(" \n "));
        net.Host.Receive(a, [(byte)MessageKind.Chat]);
        net.Host.Receive(a, [(byte)MessageKind.Chat, 200, 65]);
        net.Tick(3);
        Assert.Empty(Heard(b));
        Assert.Equal(2, net.Host.BadPackets);
        Assert.Throws<InvalidDataException>(() => b.Receive([(byte)MessageKind.Chatted, 99, 0, 0]));
    }
}
