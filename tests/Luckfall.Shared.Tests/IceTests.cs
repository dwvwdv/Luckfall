using Luckfall.Shared;

namespace Luckfall.Tests;

public class IceTests
{
    private static readonly ArenaMap Ice = Room('~'), Ground = Room('#');
    private const float Floor = 5 * ArenaMap.TileSize;

    private static ArenaMap Room(char floor) => new($"{floor}", ["##############################", .. Enumerable.Repeat("#............................#", 4), $"#{new string(floor, 28)}#"]);

    private static MotionState Running() => new() { Pos = new(100, Floor), Vel = new(PlayerMotion.RunSpeed, 0), Facing = 1, OnGround = true };

    private static float Slide(ArenaMap map, byte stun = 0)
    {
        MotionState s = Running();
        s.Stun = stun;
        for (int i = 0; i < 25; i++) PlayerMotion.Step(ref s, Buttons.None, map);
        return s.Pos.X - 100;
    }

    [Fact]
    public void Ice_is_solid_and_marked()
    {
        Assert.Equal(Tile.Solid, Ice.At(4, 5));
        Assert.True(Ice.IceAt(4, 5));
        Assert.False(Ground.IceAt(4, 5));
        Assert.False(Ice.IceAt(-1, 5));
    }

    /// <summary>放開後還會滑一格多，但很快就停得下來。</summary>
    [Fact]
    public void Letting_go_slides_a_little_further_than_on_solid_ground()
    {
        Assert.InRange(Slide(Ground), 0, 8);
        Assert.InRange(Slide(Ice), 16, 28);
    }

    [Fact]
    public void Turning_around_takes_longer_but_top_speed_is_the_same()
    {
        MotionState ice = Running(), ground = Running();
        for (int i = 0; i < 6; i++) { PlayerMotion.Step(ref ice, Buttons.Left, Ice); PlayerMotion.Step(ref ground, Buttons.Left, Ground); }
        Assert.True(ice.Vel.X > ground.Vel.X + 50);
        for (int i = 0; i < 20; i++) PlayerMotion.Step(ref ice, Buttons.Left, Ice);
        Assert.Equal(-PlayerMotion.RunSpeed, ice.Vel.X);
    }

    [Fact]
    public void Stunned_players_slide_further() => Assert.True(Slide(Ice, 20) > Slide(Ground, 20) * 1.5f);

    /// <summary>落地後才算在冰上，跳躍途中的操控和平常一樣。</summary>
    [Fact]
    public void Air_control_is_unchanged()
    {
        MotionState ice = Running(), ground = Running();
        (ice.OnGround, ground.OnGround, ice.Pos, ground.Pos) = (false, false, new(100, Floor - 30), new(100, Floor - 30));
        for (int i = 0; i < 5; i++) { PlayerMotion.Step(ref ice, Buttons.Left, Ice); PlayerMotion.Step(ref ground, Buttons.Left, Ground); }
        Assert.Equal(ground.Pos, ice.Pos);
    }

    [Theory]
    [InlineData(BombState.Radius, BombState.Bounce)] [InlineData(LuckOrb.Radius, .4f)]
    public void Firecrackers_and_luck_slide_further_but_stop(float radius, float bounce)
    {
        (float far, float speed) = Thrown(Ice);
        Assert.True(far > Thrown(Ground).Far + 3 * ArenaMap.TileSize);
        Assert.True(MathF.Abs(speed) < 2);

        (float Far, float Speed) Thrown(ArenaMap map)
        {
            var body = new Body { Pos = new(60, Floor - 16), Vel = new(BombState.TossSpeed, -100) };
            for (int i = 0; i < 180; i++) body.Step(map, radius, bounce);
            return (body.Pos.X - 60, body.Vel.X);
        }
    }
}
