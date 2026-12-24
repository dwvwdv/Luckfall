using Luckfall.Shared;

namespace Luckfall.Tests;

public class BeltTests
{
    private static readonly ArenaMap Map = ArenaMap.Mirrored("滾貨道",
        "##########",
        "#.........",
        "#.........",
        "#.........",
        "#.........",
        "##>>>>>###",
        "##########");
    private const float Floor = 5 * ArenaMap.TileSize;

    private static MotionState At(float x) => new() { Pos = new(x, Floor), Facing = 1, OnGround = true };

    private static float RunFor(float x, Buttons held, int ticks = 30)
    {
        MotionState s = At(x);
        for (int i = 0; i < ticks; i++) PlayerMotion.Step(ref s, held, Map);
        return s.Pos.X - x;
    }

    [Fact]
    public void Mirrored_half_rolls_the_other_way()
    {
        Assert.Equal(1, Map.BeltAt(4, 5));
        Assert.Equal(-1, Map.BeltAt(Map.Width - 5, 5));
        Assert.Equal(0, Map.BeltAt(9, 5));
        Assert.Equal(Tile.Solid, Map.At(4, 5));
    }

    [Fact]
    public void Standing_players_are_carried_but_can_still_walk_against_it()
    {
        Assert.InRange(RunFor(40, Buttons.None), 50, 65);
        Assert.InRange(RunFor(100, Buttons.Left), -75, -40);
        Assert.True(RunFor(40, Buttons.Right, 15) > RunFor(150, Buttons.Right, 5) * 2);
    }

    [Fact]
    public void Jumping_leaves_the_belt_behind()
    {
        MotionState s = At(60);
        PlayerMotion.Step(ref s, Buttons.Jump, Map);
        float x = s.Pos.X;
        for (int i = 0; i < 10; i++) PlayerMotion.Step(ref s, Buttons.Jump, Map);
        Assert.False(s.OnGround);
        Assert.Equal(x, s.Pos.X, .01f);
    }

    /// <summary>爆竹與氣運都會滾到中央停下，兩側最多差一個 tick 的步距。</summary>
    [Theory]
    [InlineData(BombState.Radius)] [InlineData(LuckOrb.Radius)]
    public void Firecrackers_and_luck_roll_to_the_middle(float radius)
    {
        var left = new Body { Pos = new(40, Floor - 40) };
        var right = new Body { Pos = new(Map.PixelWidth - 40, Floor - 40) };
        for (int i = 0; i < 120; i++) { left.Step(Map, radius, .4f); right.Step(Map, radius, .4f); }
        Assert.InRange(left.Pos.X, 7 * ArenaMap.TileSize, 8 * ArenaMap.TileSize);
        Assert.Equal(left.Pos.X, Map.PixelWidth - right.Pos.X, 2.1f);
        Assert.Equal(Floor - radius, left.Pos.Y, 1f);
    }
}
