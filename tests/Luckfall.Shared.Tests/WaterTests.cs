using Luckfall.Shared;

namespace Luckfall.Tests;

public class WaterTests
{
    private static readonly ArenaMap Pool = Room("wwwPwwwwLw"), Dry = Room("..........");
    private const float Floor = 13 * ArenaMap.TileSize;

    /// <summary>三格深，和龍舟渡一樣。</summary>
    private static ArenaMap Room(string bed) => new("池",
    [
        "############",
        .. Enumerable.Repeat("#..........#", 9),
        .. Enumerable.Repeat($"#{new string(bed[0], 10)}#", 2),
        $"#{bed}#",
        "############",
    ]);

    private static MotionState Standing() => new() { Pos = new(40, Floor), Facing = 1, OnGround = true };

    private static float Peak(ArenaMap map)
    {
        MotionState s = Standing();
        float top = Floor;
        for (int i = 0; i < 90; i++)
        {
            PlayerMotion.Step(ref s, Buttons.Jump, map);
            top = MathF.Min(top, s.Pos.Y);
        }
        Assert.True(s.OnGround, "一定會落回水底");
        return (Floor - top) / ArenaMap.TileSize;
    }

    [Fact]
    public void Water_is_not_solid_and_covers_spawns_inside_it()
    {
        Assert.Equal(Tile.Empty, Pool.At(2, 12));
        foreach (int x in Enumerable.Range(1, 10)) Assert.True(Pool.WaterAt(x, 12));
        Assert.False(Pool.WaterAt(2, 9));
        Assert.False(Pool.WaterAt(-1, 12));
    }

    [Fact]
    public void Jumping_from_the_bed_goes_higher_than_on_land()
    {
        Assert.InRange(Peak(Pool) - Peak(Dry), 1, 2.5f);
    }

    [Fact]
    public void Running_and_sinking_are_slower_in_water()
    {
        MotionState s = Standing();
        for (int i = 0; i < 20; i++) PlayerMotion.Step(ref s, Buttons.Right, Pool);
        Assert.Equal(PlayerMotion.RunSpeed * PlayerMotion.WaterRun, s.Vel.X, 1);

        s = new() { Pos = new(40, 5 * ArenaMap.TileSize), Facing = 1 };
        float fastest = 0;
        for (int soaked = 0; !s.OnGround;)
        {
            if (Pool.WaterAt(ArenaMap.ToTile(s.Pos.X), ArenaMap.ToTile(s.Pos.Y - PlayerMotion.Height / 2))) soaked++;
            PlayerMotion.Step(ref s, Buttons.None, Pool);
            if (soaked > 0) fastest = MathF.Max(fastest, s.Vel.Y);
        }
        Assert.InRange(fastest, 1, PlayerMotion.WaterFall);
    }
}
