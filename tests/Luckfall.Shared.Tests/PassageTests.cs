using Luckfall.Shared;

namespace Luckfall.Tests;

public class PassageTests
{
    private static readonly ArenaMap Map = ArenaMap.Mirrored("密道",
        "############",
        "#...........",
        "#...........",
        "@...........",
        "@...........",
        "############",
        "############");
    private const float Floor = 5 * ArenaMap.TileSize;

    [Theory]
    [InlineData(Buttons.Left)] [InlineData(Buttons.Right)]
    public void Walking_into_a_mouth_comes_out_of_the_opposite_one(Buttons held)
    {
        float start = held == Buttons.Left ? 40 : Map.PixelWidth - 40;
        var s = new MotionState { Pos = new(start, Floor), Facing = 1, OnGround = true };
        int crossings = 0;
        for (int i = 0; i < 25; i++)
        {
            float x = s.Pos.X;
            PlayerMotion.Step(ref s, held, Map);
            if (MathF.Abs(s.Pos.X - x) <= ArenaMap.Teleport) continue;
            crossings++;
            Assert.True(MathF.Abs(s.Vel.X) > 100, "穿過去不該停下來");
        }
        Assert.Equal(1, crossings);
        Assert.Equal(held == Buttons.Left, s.Pos.X > Map.PixelWidth / 2);
        Assert.True(s.OnGround);
    }

    [Fact]
    public void Head_above_the_mouth_hits_the_wall()
    {
        var s = new MotionState { Pos = new(23, Floor - 20), Vel = new(-130, 0), Facing = -1 };
        PlayerMotion.Step(ref s, Buttons.Left, Map);
        Assert.Equal(16 + PlayerMotion.HalfWidth, s.Pos.X);
    }

    [Theory]
    [InlineData(BombState.Radius)] [InlineData(LuckOrb.Radius)]
    public void Firecrackers_and_luck_fly_through(float radius)
    {
        var b = new Body { Pos = new(40, Floor - 20), Vel = new(-170, 0) };
        for (int i = 0; i < 8; i++)
        {
            b.Step(Map, radius, .4f);
            Assert.False(Map.SolidAt(b.Pos.X, b.Pos.Y));
        }
        Assert.True(b.Pos.X > Map.PixelWidth / 2);
    }

    [Fact]
    public void Bots_know_the_shortcut()
    {
        var nav = new NavGraph(Maps.Grotto);
        int shortcuts = Enumerable.Range(0, nav.Count).Sum(n => nav.EdgesFrom(n).Count(e => MathF.Abs(nav.Feet(n).X - nav.Feet(e.To).X) > ArenaMap.Teleport));
        Assert.True(shortcuts >= 4, $"只有 {shortcuts} 條");
    }
}
