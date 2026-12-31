using Luckfall.Client;

namespace Luckfall.Shared.Tests;

public class RipplesTests
{
    private const int S = ArenaMap.TileSize;

    /// <summary>場地裡第一片露天水面最左邊的一格。</summary>
    private static (int X, int Y) Pool(ArenaMap map)
    {
        for (int y = 1; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
                if (map.WaterAt(x, y) && !map.WaterAt(x, y - 1) && map.At(x, y - 1) == Tile.Empty && map.At(x + 4, y - 1) == Tile.Empty) return (x, y);
        throw new InvalidOperationException("沒有水面");
    }

    [Fact]
    public void Wave_travels_outward_then_settles()
    {
        ArenaMap map = Maps.All.First(m => m.Name == "龍舟渡");
        (int x, int y) = Pool(map);
        float at = (x + 1) * S, away = at + 85;
        var ripples = new Ripples(map);
        ripples.Stir(new(at, y * S + 2), 6);
        Assert.True(ripples.Lift(y, at) < -5);
        Assert.Equal(0, ripples.Lift(y, away), .01f);
        for (int i = 0; i < 30; i++) ripples.Update(1f / 30);
        Assert.True(ripples.Lift(y, away) < -.8f);
        for (int i = 0; i < 30; i++) ripples.Update(1f / 30);
        Assert.Equal(0, ripples.Lift(y, away));
    }

    /// <summary>平台底下看不到水面，炸不出浪。</summary>
    [Fact]
    public void Water_under_a_platform_does_not_splash()
    {
        ArenaMap map = Maps.All.First(m => m.Name == "龍舟渡");
        (int x, int y) = Enumerable.Range(1, map.Height - 1).SelectMany(y => Enumerable.Range(0, map.Width).Select(x => (x, y)))
            .First(t => map.WaterAt(t.x, t.y) && !map.WaterAt(t.x, t.y - 1) && map.At(t.x, t.y - 1) == Tile.OneWay);
        Assert.Null(new Ripples(map).Blast(new(x * S + 8, y * S + 6)));
    }

    [Fact]
    public void Jet_rises_then_falls_back()
    {
        ArenaMap map = Maps.All.First(m => m.Name == "龍舟渡");
        (int x, int y) = Pool(map);
        var ripples = new Ripples(map);
        ripples.Stir(new((x + 1) * S, y * S + 2), 0, 1);
        for (int i = 0; i < 5; i++) ripples.Update(1f / 30);
        Assert.True(ripples.Lift(y, (x + 1) * S) < -50);
        Assert.True(ripples.Lift(y, (x + 4) * S) > -1);
        for (int i = 0; i < 15; i++) ripples.Update(1f / 30);
        Assert.Equal(0, ripples.Lift(y, (x + 1) * S));
    }

    [Fact]
    public void Wave_stays_in_its_own_pool()
    {
        ArenaMap map = Maps.All.First(m => m.Name == "溫泉");
        (int x, int y) = Pool(map);
        int end = x;
        while (map.WaterAt(end, y)) end++;
        var ripples = new Ripples(map);
        ripples.Stir(new(end * S - 4, y * S + 2), 6);
        Assert.NotEqual(0, ripples.Lift(y, end * S - 4));
        Assert.Equal(0, ripples.Lift(y, end * S + 4));
        Assert.Equal(0, ripples.Lift(y - 1, end * S - 4));
    }

    /// <summary>木匠在水面上方蓋的牆擋得住爆炸。</summary>
    [Fact]
    public void Carpentry_wall_shields_the_surface()
    {
        ArenaMap map = Maps.All.First(m => m.Name == "龍舟渡");
        (int x, int y) = Pool(map);
        while (Enumerable.Range(1, 6).Any(i => map.At(x, y - i) != Tile.Empty)) x++;
        var ripples = new Ripples(map);
        Assert.NotNull(ripples.Blast(new(x * S + 8, y * S - 56)));
        ripples.Ground = WorkSite.Apply(map, [new(WorkKind.Wall, x, y - WorkSite.WallRows, 7)]);
        Assert.Null(ripples.Blast(new(x * S + 8, y * S - 56)));
    }

    [Fact]
    public void Only_blasts_near_the_surface_stir_it()
    {
        ArenaMap map = Maps.All.First(m => m.Name == "龍舟渡");
        (int x, int y) = Pool(map);
        while (Enumerable.Range(1, 6).Any(i => map.At(x, y - i) != Tile.Empty)) x++;
        var ripples = new Ripples(map);
        Assert.True(ripples.Blast(new(x * S + 8, y * S + 6))!.Value.Force > .9f);
        Assert.InRange(ripples.Blast(new(x * S + 8, y * S - 30))!.Value.Force, .2f, .6f);
        Assert.Null(ripples.Blast(new(x * S + 8, y * S - 80)));
    }
}
