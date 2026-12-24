using Luckfall.Shared;
using Xunit.Abstractions;

namespace Luckfall.Tests;

/// <summary>伺服器才知道的位移（被炸、傳送、換局）傳到時，自己角色在畫面上怎麼移動。</summary>
public class CorrectionTests(ITestOutputHelper output)
{
    private readonly FakeNetwork _net = new(new()
    {
        FillTo = 1, MapIndex = 0, LobbyTicks = 5, ResultTicks = 1, Match = new() { CountdownTicks = 5, MatchTicks = 10 * MatchConfig.TickRate },
    }) { Delay = 4 };
    private NetClient _me = null!;

    private ref MotionState OnServer => ref _net.Host.Sim!.Players[0].Motion;
    private Vec2 Shown => _me.Current!.Players[0].Pos;

    /// <summary>來回約 250 ms，朝場地中央一直跑，直到伺服器也看得到在跑。</summary>
    private Buttons StartRunning()
    {
        _me = _net.Join("甲").Client;
        while (_me.Current?.Phase != MatchPhase.Playing) Tick(Buttons.None);
        Buttons run = _me.Current.Players[0].Facing > 0 ? Buttons.Right : Buttons.Left;
        for (int i = 0; i < 20; i++) Tick(run);
        Assert.True(MathF.Abs(OnServer.Vel.X) > 100);
        return run;
    }

    /// <summary>走一格，回傳畫面上移動了多遠。</summary>
    private float Tick(Buttons input)
    {
        Vec2? before = _me.Current?.Players[0].Pos;
        _net.Tick();
        _me.Step(input);
        return before is { } b && _me.Current != null ? Shown.DistanceTo(b) : 0;
    }

    /// <summary>和真正的爆炸一樣改掉伺服器上的速度與僵直，方向與跑步相反。</summary>
    private void Blast()
    {
        MatchConfig rules = _net.Host.Sim!.Config;
        OnServer.Stun = (byte)rules.StunTicks;
        OnServer.Vel = new(-OnServer.Facing * rules.KnockbackSpeed, -rules.KnockbackSpeed * .9f);
        OnServer.OnGround = false;
    }

    [Fact]
    public void Late_knockback_glides_instead_of_jumping()
    {
        Buttons run = StartRunning();
        Blast();
        float correction = 0, step = 0;
        int ticks = 0;
        while (OnServer.Stun > 0)
        {
            step = Math.Max(step, Tick(run));
            correction = Math.Max(correction, _me.LastCorrection);
            ticks++;
        }
        output.WriteLine($"修正={correction:F0}px 每格最多={step:F1}px 共 {ticks} 格");
        Assert.True(correction > 60, $"這個情境應該要有大修正，實際 {correction:F0}");
        Assert.InRange(step, 5, 20);

        // 僵直結束時已經跟上，之後停下來兩邊完全一致
        for (int i = 0; i < 30; i++) Tick(Buttons.None);
        Assert.True(Shown.DistanceTo(OnServer.Pos) < .1f, $"沒有收斂：{Shown} / {OnServer.Pos}");
    }

    [Fact]
    public void Own_input_still_moves_the_character_on_the_same_tick()
    {
        StartRunning();
        for (int i = 0; i < 30; i++) Tick(Buttons.None);
        Vec2 before = Shown;
        Tick(Buttons.Jump);
        Assert.Equal(before.Y + (-PlayerMotion.JumpSpeed + PlayerMotion.Gravity * MatchConfig.Dt) * MatchConfig.Dt, Shown.Y, .01f);
    }

    [Fact]
    public void Real_teleport_lands_immediately()
    {
        StartRunning();
        for (int i = 0; i < 30; i++) Tick(Buttons.None);
        // 搬回剛跑過的地方。比被炸的誤差還小，只看誤差大小是分不出來的
        OnServer.Pos += new Vec2(-OnServer.Facing * 60, 0);
        float step = 0;
        for (int i = 0; i < 10 && step == 0; i++) step = Tick(Buttons.None);
        Assert.Equal(60, step, .1f);
        for (int i = 0; i < 5; i++) Assert.Equal(0, Tick(Buttons.None), .1f);
        Assert.True(Shown.DistanceTo(OnServer.Pos) < .1f);
    }

    [Fact]
    public void New_match_starts_exactly_at_the_spawn()
    {
        Buttons run = StartRunning();
        while (_net.Host.Sim!.TicksLeft > 5) Tick(run);
        Blast();
        while (_me.MatchNumber < 2) Tick(run);
        while (_me.Current == null) Tick(run);
        Assert.Contains(_me.Map.PlayerSpawns, s => s.DistanceTo(Shown) < .1f);
    }
}
