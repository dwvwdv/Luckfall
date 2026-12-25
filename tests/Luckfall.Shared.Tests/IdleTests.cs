using Luckfall.Shared;

namespace Luckfall.Tests;

/// <summary>連著線但沒在操作的人由電腦代打，一有按鍵就還手。</summary>
public class IdleTests
{
    private const int Idle = 90;

    private static (FakeNetwork Net, NetClient Me, int Connection) Start(int delay = 0, int idle = Idle)
    {
        var net = new FakeNetwork(new() { IdleTicks = idle, Match = new() { CountdownTicks = 5, MatchTicks = 240 * 30 } }) { Delay = delay };
        (int c, NetClient me) = net.Join("甲");
        net.Tick(10);
        me.SetReady(true);
        while (net.Host.Sim is not { Phase: MatchPhase.Playing }) { me.Step(Buttons.None); net.Tick(); }
        return (net, me, c);
    }

    private static void Run(FakeNetwork net, NetClient me, Buttons input, int ticks)
    {
        for (int i = 0; i < ticks; i++) { me.Step(input); net.Tick(); }
    }

    [Theory]
    [InlineData(Buttons.None)]
    [InlineData(Buttons.Right)] // 一直按住同一個方向也算沒在操作
    public void Unchanging_input_hands_over_to_a_bot(Buttons held)
    {
        var (net, me, _) = Start();
        Run(net, me, held, Idle - 5);
        Assert.False(me.Covered);
        Run(net, me, held, 10);
        Assert.True(me.Covered);
        PlayerState p = net.Host.Sim!.Players[0];
        var seen = new HashSet<Buttons>();
        for (int i = 0; i < 300; i++) { Run(net, me, held, 1); seen.Add(p.Motion.Prev); }
        Assert.True(me.Covered);
        Assert.True(seen.Count > 2, "電腦沒有在動");
        // 輸入仍照常確認，延遲數字與佇列不受影響
        Assert.InRange(me.PendingInputs, 0, 3);
    }

    [Fact]
    public void Default_wait_is_twenty_seconds_and_any_change_restarts_it()
    {
        var (net, me, _) = Start(idle: new HostConfig().IdleTicks);
        Run(net, me, Buttons.Right, 19 * MatchConfig.TickRate);
        Run(net, me, Buttons.Left, 19 * MatchConfig.TickRate);
        Assert.False(me.Covered);
        Run(net, me, Buttons.Left, 2 * MatchConfig.TickRate);
        Assert.True(me.Covered);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void First_key_works_at_once_even_if_the_bot_was_holding_it(int delay)
    {
        var (net, me, _) = Start(delay);
        PlayerState p = net.Host.Sim!.Players[0];
        Run(net, me, Buttons.None, Idle + 20);
        for (int round = 0; round < 5; round++)
        {
            // 站定而且本機也看到了，才分得出跳起來是誰按的
            for (int i = 0; i < 2000 && !(me.Covered && p.Motion is { OnGround: true, Stun: 0, Vel.Y: 0 }); i++) Run(net, me, Buttons.None, 1);
            Assert.True(me.Covered);
            if (delay == 0)
            {
                p.Motion.Prev = Buttons.Jump | Buttons.Bomb;
                Run(net, me, Buttons.Jump, 1);
                Assert.Equal(Buttons.Jump, p.Motion.Prev);
                Assert.False(p.Motion.OnGround, "第一下跳躍被吃掉");
                Assert.False(me.Covered);
            }
            else
            {
                // 按下的當格就由本機預測；伺服器收到的那一格立刻套用，不多排隊
                me.Step(Buttons.Jump);
                Assert.False(me.Covered);
                int waited = 0;
                do { net.Tick(); me.Step(Buttons.Jump); waited++; } while (p.Motion.Prev != Buttons.Jump && waited < 20);
                Assert.InRange(waited, 1, delay + 2);
            }
            Run(net, me, Buttons.Jump, 5);
            Assert.False(me.Covered);
            Run(net, me, Buttons.None, Idle + 10);
        }
    }

    [Fact]
    public void Tap_between_two_ticks_still_hands_back()
    {
        var (net, me, c) = Start();
        Run(net, me, Buttons.None, Idle + 20);
        PlayerState p = net.Host.Sim!.Players[0];
        Assert.True(me.Covered);
        // 序號要接近目前進度，離太遠的封包會被伺服器忽略；先確認電腦沒有剛好按著同一個鍵
        Assert.False(p.Motion.Prev.HasFlag(Buttons.Skill));
        net.Host.Receive(c, Wire.Input(300, [Buttons.None, Buttons.Skill, Buttons.None, Buttons.None, Buttons.None, Buttons.None, Buttons.None]));
        for (int i = 0; i < 5 && !p.Motion.Prev.HasFlag(Buttons.Skill); i++) net.Tick();
        Assert.True(p.Motion.Prev.HasFlag(Buttons.Skill));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(4)]
    public void Own_character_moves_smoothly_through_both_handovers(int delay)
    {
        var (net, me, _) = Start(delay);
        Vec2? last = null;
        float worst = 0;
        int switches = 0;
        bool covered = false;
        void Look()
        {
            if (me.Covered != covered) { covered = me.Covered; switches++; }
            Vec2 now = me.Current!.Players[me.LocalId].Pos;
            if (last is { } l) worst = Math.Max(worst, now.DistanceTo(l));
            last = now;
        }
        for (int round = 0; round < 12; round++)
        {
            for (int i = 0; i < Idle + 60; i++) { Run(net, me, Buttons.None, 1); Look(); }
            for (int i = 0; i < 40; i++) { Run(net, me, i % 20 < 10 ? Buttons.Left : Buttons.Right, 1); Look(); }
        }
        // 每回合恰好換過去、換回來各一次，不能來回閃
        Assert.Equal(24, switches);
        Assert.True(worst < 32, $"單格位移 {worst:F1}");
    }

    [Fact]
    public void Reconnecting_gives_the_player_control_again()
    {
        var (net, me, c) = Start();
        Run(net, me, Buttons.None, Idle + 20);
        net.Drop(c);
        NetClient back = net.Join("甲", me.Token).Client;
        net.Tick(3);
        Run(net, back, Buttons.None, 20);
        Assert.False(back.Covered);
        Run(net, back, Buttons.None, Idle);
        Assert.True(back.Covered);
    }

    [Fact]
    public void Bomb_as_the_first_key_is_drawn_at_once()
    {
        var (net, me, _) = Start(delay: 3);
        PlayerState p = net.Host.Sim!.Players[0];
        Run(net, me, Buttons.None, Idle + 20);
        for (int i = 0; i < 2000 && !(me.Covered && p.Motion.Stun == 0 && net.Host.Sim.Bombs.All(b => b.OwnerId != 0)); i++) Run(net, me, Buttons.None, 1);
        Run(net, me, Buttons.None, 5);
        int before = me.PredictedBombs.Shown;
        me.Step(Buttons.Bomb);
        Assert.False(me.Covered);
        Assert.Equal(before + 1, me.PredictedBombs.Shown);
    }
}
