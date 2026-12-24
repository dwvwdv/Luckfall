using Luckfall.Shared;

namespace Luckfall.Tests;

public class WindTests
{
    private const int Height = 22;
    private static readonly ArenaMap Map = new("風",
    [
        "##########",
        .. Enumerable.Repeat("#........#", 6),
        .. Enumerable.Repeat("#..^^....#", Height - 8),
        "##########",
    ]);
    private const float Floor = (Height - 1) * ArenaMap.TileSize;

    private static float Peak(float x, int holdTicks, byte stun = 0)
    {
        var s = new MotionState { Pos = new(x, Floor), Facing = 1, OnGround = true };
        float top = Floor;
        for (int i = 0; i < 90; i++)
        {
            if (i == 5) s.Stun = stun;
            PlayerMotion.Step(ref s, i < holdTicks ? Buttons.Jump : Buttons.None, Map);
            top = MathF.Min(top, s.Pos.Y);
        }
        Assert.True(s.OnGround, "一定會落回地面");
        return Floor - top;
    }

    [Fact]
    public void Holding_jump_rides_the_wind_to_the_top()
    {
        Assert.InRange(Peak(4 * 16, 60), 14 * 16, 18 * 16);
        Assert.InRange(Peak(7 * 16, 60), 4 * 16, 5 * 16);
    }

    [Fact]
    public void Letting_go_or_being_stunned_ends_the_ride()
    {
        Assert.True(Peak(4 * 16, 12) < 9 * 16);
        Assert.True(Peak(4 * 16, 60, 40) < 9 * 16);
    }

    [Fact]
    public void Wind_does_not_catch_someone_who_is_falling()
    {
        var s = new MotionState { Pos = new(4 * 16, 9 * 16), Facing = 1, Vel = new(0, 60) };
        for (int i = 0; i < 40 && !s.OnGround; i++) PlayerMotion.Step(ref s, Buttons.Jump, Map);
        Assert.True(s.OnGround);
    }
}
