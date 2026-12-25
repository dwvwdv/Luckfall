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

    /// <summary>放在氣流裡的爆竹會被吹到樓上；同一個位置的氣運留在原地。</summary>
    [Fact]
    public void Draft_lifts_firecrackers_but_not_luck()
    {
        ArenaMap map = Maps.Cliff;
        // 地面層的氣流，第 18、19 欄
        Vec2 floor = new(19 * ArenaMap.TileSize, (Maps.Cliff.Height - 2) * ArenaMap.TileSize - BombState.Radius);
        Body bomb = new() { Pos = floor }, luck = new() { Pos = floor };
        float top = floor.Y;
        for (int i = 0; i < new MatchConfig().BombFuseTicks; i++)
        {
            bomb.Step(map, BombState.Radius, BombState.Bounce, true);
            luck.Step(map, LuckOrb.Radius, .5f);
            Assert.False(map.SolidAt(bomb.Pos.X, bomb.Pos.Y));
            top = MathF.Min(top, bomb.Pos.Y);
        }
        Assert.InRange((floor.Y - top) / ArenaMap.TileSize, 20, 25);
        Assert.InRange(luck.Pos.Y, floor.Y - 2, floor.Y + 2);
    }

    /// <summary>被實心平台蓋住的短氣流搭上去只會撞頭。</summary>
    [Fact]
    public void Every_draft_leads_past_at_least_one_floor()
    {
        foreach (ArenaMap map in Maps.All)
            for (int x = 0; x < map.Width; x++)
                for (int y = 1; y < map.Height; y++)
                {
                    if (!map.WindAt(x, y) || map.At(x, y + 1) != Tile.Solid) continue;
                    int top = y;
                    while (map.At(x, top - 1) != Tile.Solid && (map.WindAt(x, top - 1) || map.WindAt(x, top - 2))) top--;
                    Assert.True(y - top >= 6, $"{map.Name} ({x},{y}) 的氣流只有 {y - top + 1} 格高");
                }
    }

    /// <summary>放下的人看到的預測軌跡要和伺服器一致，爆炸點才會對。</summary>
    [Fact]
    public void Predicted_firecracker_rides_the_draft_like_the_server()
    {
        var net = new FakeNetwork(new() { FillTo = 1, MapIndex = Maps.All.IndexOf(Maps.Cliff), LobbyTicks = 5, Match = new() { CountdownTicks = 5, MatchTicks = 60 * MatchConfig.TickRate } }) { Delay = 4 };
        NetClient me = net.Join("甲").Client;
        void Tick(Buttons input) { net.Tick(); me.Step(input); }
        while (me.Current?.Phase != MatchPhase.Playing) Tick(Buttons.None);
        net.Host.Sim!.Players[0].Motion.Pos = new(19 * ArenaMap.TileSize, (Maps.Cliff.Height - 2) * ArenaMap.TileSize);
        for (int i = 0; i < 40; i++) Tick(Buttons.None);
        Tick(Buttons.Bomb);
        Vec2 start = Assert.Single(me.Current!.Bombs).Pos, last = start;
        GameEvent? boom = null;
        for (int i = 0; i < 90 && boom == null; i++)
        {
            Tick(Buttons.None);
            boom = me.Events.Where(e => e.Kind == EventKind.Exploded).Cast<GameEvent?>().FirstOrDefault();
            if (me.Current.Bombs.Length == 0) continue;
            Vec2 now = Assert.Single(me.Current.Bombs).Pos;
            Assert.True(now.DistanceTo(last) < 16, $"跳了 {now.DistanceTo(last):F1}px");
            last = now;
        }
        Assert.NotNull(boom);
        Assert.True(start.Y - boom.Value.Pos.Y > 9 * ArenaMap.TileSize);
        Assert.True(boom.Value.Pos.DistanceTo(last) < 10, $"爆炸點差 {boom.Value.Pos.DistanceTo(last):F1}px");
    }
}
