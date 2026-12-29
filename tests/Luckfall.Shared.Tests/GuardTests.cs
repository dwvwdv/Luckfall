using Luckfall.Shared;

namespace Luckfall.Tests;

public class GuardTests
{
    [Fact]
    public void One_address_cannot_hold_every_seat_but_others_still_get_in()
    {
        var guard = new ConnectionGuard(new());
        int most = new GuardConfig().MaxPerAddress;
        for (int c = 0; c < most; c++) Assert.True(guard.Accept(c, "1.1.1.1"));
        Assert.False(guard.Accept(100, "1.1.1.1"));
        Assert.True(guard.Accept(101, "2.2.2.2"));
        guard.Closed(0);
        Assert.True(guard.Accept(102, "1.1.1.1"));
    }

    [Fact]
    public void Reconnect_spam_is_blocked_until_the_window_passes()
    {
        var config = new GuardConfig();
        var guard = new ConnectionGuard(config);
        for (int c = 0; c < config.ConnectsPerWindow; c++) { Assert.True(guard.Accept(c, "x")); guard.Closed(c); }
        Assert.False(guard.Accept(100, "x"));
        for (int i = 0; i < config.ConnectWindowTicks; i++) guard.Tick();
        Assert.True(guard.Accept(101, "x"));
    }

    [Fact]
    public void Normal_play_with_jitter_is_never_dropped()
    {
        var guard = new ConnectionGuard(new());
        guard.Accept(1, "x");
        for (int tick = 0; tick < 3000; tick++)
        {
            // 每 tick 一個，但每 2 秒會有 1 秒卡住後一次湧入
            int phase = tick % 60, arrive = phase < 30 ? 0 : phase == 30 ? 31 : 1;
            for (int i = 0; i < arrive; i++) Assert.True(guard.Allow(1, 20, out _));
            guard.Tick();
        }
        Assert.Equal(0, guard.Dropped);
    }

    [Fact]
    public void Flooding_is_throttled_then_kicked_once()
    {
        var guard = new ConnectionGuard(new());
        guard.Accept(1, "x");
        int passed = 0, kicks = 0;
        for (int tick = 0; tick < 30; tick++)
        {
            for (int i = 0; i < 100; i++) { if (guard.Allow(1, 20, out bool kick)) passed++; if (kick) kicks++; }
            guard.Tick();
        }
        Assert.InRange(passed, 120, 220);
        Assert.Equal(1, kicks);
    }

    [Fact]
    public void Oversized_and_unknown_packets_are_dropped_and_the_largest_real_one_fits()
    {
        var guard = new ConnectionGuard(new());
        guard.Accept(1, "x");
        Assert.False(guard.Allow(1, 5000, out _));
        Assert.False(guard.Allow(2, 10, out _));
        byte[] hello = Wire.Hello(string.Concat(Enumerable.Repeat("𠮷", Wire.MaxNameLength)), ulong.MaxValue, Profession.Commoner, new string('號', 50), new string('x', TicketVerifier.MaxLength));
        Assert.True(guard.Allow(1, hello.Length, out _));
    }
}
