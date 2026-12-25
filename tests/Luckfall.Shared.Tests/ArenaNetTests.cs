using Luckfall.Shared;
using Xunit.Abstractions;

namespace Luckfall.Tests;

/// <summary>兩名玩家連線打完一局：每張場地的機關，客戶端預測的自己都要和伺服器一致。</summary>
public class ArenaNetTests(ITestOutputHelper output)
{
    private const int Delay = 3;
    public static TheoryData<int> MapIndexes => [.. Enumerable.Range(0, Maps.All.Count)];

    [Theory, MemberData(nameof(MapIndexes))]
    public void Two_players_predict_every_arena_like_the_server(int mapIndex)
    {
        var net = new FakeNetwork(new()
        {
            FillTo = 2, MapIndex = mapIndex, LobbyTicks = 5, Match = new() { CountdownTicks = 5, MatchTicks = 120 * MatchConfig.TickRate },
        }) { Delay = Delay, Jitter = 2 };
        NetClient[] clients = [net.Join("甲").Client, net.Join("乙").Client];
        ArenaMap map = Maps.All[mapIndex];
        var nav = new NavGraph(map);
        BotBrain[] drivers = [new(0, nav, 3), new(1, nav, 4)];
        var disturbed = new int[2];
        int calm = 0, off = 0;
        float worst = 0;
        Vec2 worstAt = default;
        while (net.Host.Sim is not { Phase: MatchPhase.Finished })
        {
            net.Tick();
            for (int i = 0; i < 2; i++)
            {
                NetClient me = clients[i];
                MatchSim? sim = net.Host.Sim;
                bool playing = sim is { Phase: MatchPhase.Playing } && me.Current?.Phase == MatchPhase.Playing;
                me.Step(playing ? drivers[me.LocalId].Think(sim!) : Buttons.None);
                if (!playing) continue;
                // 被炸或踩進別人的陣，伺服器才知道，修正是正常的
                PlayerState p = sim!.Players[me.LocalId];
                if (p.Motion.Stun > 0 || sim.Zones.Count > 0) disturbed[i] = 30;
                if (disturbed[i]-- > 0) continue;
                calm++;
                if (me.LastCorrection > 1) off++;
                if (me.LastCorrection > worst) (worst, worstAt) = (me.LastCorrection, p.Motion.Pos);
            }
        }
        output.WriteLine($"{map.Name}：平靜 {calm} 格，修正超過 1px {off} 格，最大 {worst:F1}px，在 ({worstAt.X / ArenaMap.TileSize:F0},{worstAt.Y / ArenaMap.TileSize:F0})");
        Assert.True(calm > 1000, $"能比對的時間太少：{calm}");
        Assert.True(off < calm / 200, $"{map.Name} 有 {off} 格預測錯");
        Assert.True(worst < ArenaMap.TileSize * 1.5f, $"{map.Name} 最大修正 {worst:F1}px");
    }
}
