using Luckfall.Shared;

namespace Luckfall.Tests;

/// <summary>隔著延遲穿過密道：畫面上只能是小步移動或一次到對面，中間的位置都不該出現。</summary>
public class PassageNetTests
{
    private FakeNetwork _net = null!;
    private NetClient _me = null!;
    private ref MotionState OnServer => ref _net.Host.Sim!.Players[0].Motion;

    private void Start(int delay, int jitter, float fromWall)
    {
        int map = Maps.All.IndexOf(Maps.Grotto);
        _net = new(new() { FillTo = 1, MapIndex = map, LobbyTicks = 5, Match = new() { CountdownTicks = 5, MatchTicks = 60 * MatchConfig.TickRate } }) { Delay = delay, Jitter = jitter };
        _me = _net.Join("甲").Client;
        while (_me.Current?.Phase != MatchPhase.Playing) Tick(Buttons.None);
        // 搬到地面左側洞口旁，等客戶端跟上
        OnServer.Pos = new(ArenaMap.TileSize + fromWall, (Maps.Grotto.Height - 2) * ArenaMap.TileSize);
        OnServer.Vel = Vec2.Zero;
        for (int i = 0; i < 40; i++) Tick(Buttons.None);
        Assert.True(_me.Current!.Players[0].Pos.DistanceTo(OnServer.Pos) < .1f);
    }

    private void Tick(Buttons input) { _net.Tick(); _me.Step(input); }

    private static bool Crossed(Vec2 from, Vec2 to, string what)
    {
        float step = from.DistanceTo(to);
        Assert.True(step < 25 || step > Maps.Grotto.PixelWidth - 60, $"{what}滑到半路：{from} → {to}");
        return step >= 25;
    }

    [Theory]
    [InlineData(0, 0)] [InlineData(4, 0)] [InlineData(4, 3)]
    public void Own_character_arrives_in_one_step(int delay, int jitter)
    {
        Start(delay, jitter, 40);
        int crossings = 0;
        for (int i = 0; i < 40; i++)
        {
            Vec2 before = _me.Current!.Players[0].Pos;
            Tick(i < 20 ? Buttons.Left : Buttons.None);
            if (Crossed(before, _me.Current.Players[0].Pos, "自己")) crossings++;
        }
        Assert.Equal(1, crossings);
        Assert.True(_me.Current!.Players[0].Pos.DistanceTo(OnServer.Pos) < .1f);
    }

    [Theory]
    [InlineData(0, 0)] [InlineData(4, 0)] [InlineData(4, 3)]
    public void Own_firecracker_arrives_in_one_step(int delay, int jitter)
    {
        // 太近或太遠才會落在兩格高的洞口裡，中間的距離會飛過上緣
        Start(delay, jitter, 90);
        // 面向洞口再丟
        for (int i = 0; i < 2; i++) Tick(Buttons.Left);
        for (int i = 0; i < 15; i++) Tick(Buttons.None);
        Tick(Buttons.Bomb | Buttons.Up);
        int crossings = 0;
        Vec2? last = null;
        for (int i = 0; i < 70; i++)
        {
            Tick(Buttons.None);
            if (_me.Current!.Bombs.Length == 0) continue;
            Vec2 now = Assert.Single(_me.Current.Bombs).Pos;
            if (last is { } before && Crossed(before, now, "爆竹")) crossings++;
            last = now;
        }
        Assert.NotNull(last);
        Assert.Equal(1, crossings);
    }

    /// <summary>伺服器上的爆竹沒有照預測穿過去（例如放下時人已經被推開），畫面要改跟伺服器那顆。</summary>
    [Fact]
    public void Firecracker_that_diverges_at_the_mouth_follows_the_server()
    {
        Start(4, 0, 90);
        for (int i = 0; i < 2; i++) Tick(Buttons.Left);
        for (int i = 0; i < 15; i++) Tick(Buttons.None);
        Tick(Buttons.Bomb | Buttons.Up);
        for (int i = 0; i < 60 && _net.Host.Sim!.Bombs.Count == 0; i++) Tick(Buttons.None);
        _net.Host.Sim!.Bombs[0].Body.Vel = new(150, -200);
        Vec2? last = null;
        int jumps = 0;
        for (int i = 0; i < 70; i++)
        {
            Tick(Buttons.None);
            foreach (BombView b in _me.Current!.Bombs)
            {
                float step = last is { } before ? before.DistanceTo(b.Pos) : 0;
                // 更正時從對面一次跳回伺服器那顆的位置，不一定剛好是整張圖的寬度
                Assert.True(step < 25 || step > ArenaMap.Teleport, $"爆竹滑到半路：{last} → {b.Pos}");
                if (step >= 25) jumps++;
                last = b.Pos;
            }
        }
        Assert.InRange(jumps, 0, 2); // 先照預測過去，再更正回來
        Assert.True(last!.Value.X < Maps.Grotto.PixelWidth / 2, $"最後停在 {last}");
    }
}
