using Luckfall.Shared;

namespace Luckfall.Tests;

public class GustTests
{
    private static readonly ArenaMap Right = Room('}'), Left = Room('{'), Calm = Room('.');
    private const float Floor = 6 * ArenaMap.TileSize, Start = 240;

    private static ArenaMap Room(char air) => new($"{air}", ["##############################", .. Enumerable.Repeat($"#{new string(air, 28)}#", 5), "##############################"]);

    private static MotionState After(ArenaMap map, Buttons input, int ticks = 30)
    {
        var s = new MotionState { Pos = new(Start, Floor), Facing = 1, OnGround = true };
        for (int i = 0; i < ticks; i++) PlayerMotion.Step(ref s, input, map);
        return s;
    }

    [Fact]
    public void Mirrored_maps_blow_symmetrically()
    {
        ArenaMap map = ArenaMap.Mirrored("鏡", "####", "#}P}", "####");
        Assert.Equal([0, 1, 1, 1, -1, -1, -1, 0], Enumerable.Range(0, 8).Select(x => map.GustAt(x, 1)));
    }

    [Fact]
    public void Standing_still_drifts_downwind_without_gaining_speed()
    {
        MotionState s = After(Right, Buttons.None);
        Assert.Equal(PlayerMotion.GustSpeed, s.Pos.X - Start, 1);
        Assert.Equal(0, s.Vel.X);
        Assert.Equal(-PlayerMotion.GustSpeed, After(Left, Buttons.None).Pos.X - Start, 1);
    }

    /// <summary>逆風一定走得動，否則會有人困在風裡。</summary>
    [Fact]
    public void Running_upwind_is_slower_but_still_moves()
    {
        float calm = After(Calm, Buttons.Right).Pos.X - Start, up = After(Left, Buttons.Right).Pos.X - Start, down = After(Right, Buttons.Right).Pos.X - Start;
        Assert.InRange(up, calm * .4f, calm * .7f);
        Assert.True(down > calm * 1.3f);
    }

    [Fact]
    public void Firecrackers_blow_away_but_luck_stays()
    {
        Body bomb = new() { Pos = new(Start, Floor - BombState.Radius) }, luck = new() { Pos = new(Start, Floor - LuckOrb.Radius) };
        for (int i = 0; i < 150; i++)
        {
            bomb.Step(Right, BombState.Radius, BombState.Bounce, true);
            luck.Step(Right, LuckOrb.Radius, .5f);
            Assert.False(Right.SolidAt(bomb.Pos.X, bomb.Pos.Y));
            if (i == 29) Assert.Equal(BombState.GustSpeed, bomb.Pos.X - Start, 1);
        }
        Assert.Equal(Start, luck.Pos.X);
        // 吹到牆邊就停下來
        Assert.InRange(bomb.Pos.X, 29 * ArenaMap.TileSize - 12, 29 * ArenaMap.TileSize - BombState.Radius);
    }
}
