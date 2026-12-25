using Luckfall.Shared;
using Xunit.Abstractions;

namespace Luckfall.Tests;

/// <summary>
/// 四名玩家連線打完一局：每張場地的機關，客戶端預測的自己都要和伺服器一致。
/// 封包不抖動，否則伺服器晚收到按鍵也會產生修正；延遲只有一格，否則電腦搭不上氣流，去不了懸山山頂。
/// </summary>
public class ArenaNetTests(ITestOutputHelper output)
{
    private const int Delay = 1, Players = 4;
    public static TheoryData<int> MapIndexes => [.. Enumerable.Range(0, Maps.All.Count)];

    [Theory, MemberData(nameof(MapIndexes))]
    public void Four_players_predict_every_arena_like_the_server(int mapIndex)
    {
        var net = new FakeNetwork(new()
        {
            FillTo = Players, MapIndex = mapIndex, LobbyTicks = 5, Match = new() { CountdownTicks = 5, MatchTicks = 120 * MatchConfig.TickRate },
        }) { Delay = Delay };
        NetClient[] clients = [.. "甲乙丙丁".Select(name => net.Join($"{name}").Client)];
        ArenaMap map = Maps.All[mapIndex];
        var nav = new NavGraph(map);
        BotBrain[] drivers = [.. Enumerable.Range(0, Players).Select(i => new BotBrain(i, nav, (ulong)i + 3))];
        var disturbed = new int[Players];
        int gusty = 0, calm = 0, off = 0;
        float worst = 0;
        bool toppled = false;
        Vec2 worstAt = default;
        while (net.Host.Sim is not { Phase: MatchPhase.Finished })
        {
            net.Tick();
            for (int i = 0; i < Players; i++)
            {
                NetClient me = clients[i];
                MatchSim? sim = net.Host.Sim;
                bool playing = sim is { Phase: MatchPhase.Playing } && me.Current?.Phase == MatchPhase.Playing;
                me.Step(playing ? drivers[me.LocalId].Think(sim!) : Buttons.None);
                if (!playing) continue;
                toppled |= me.Current!.Fallen != 0;
                // 被炸或踩進別人的陣，伺服器才知道，修正是正常的
                PlayerState p = sim!.Players[me.LocalId];
                if (p.Motion.Stun > 0 || sim.Zones.Count > 0) disturbed[i] = 30;
                if (disturbed[i]-- > 0) continue;
                calm++;
                if (map.GustAt(ArenaMap.ToTile(p.Motion.Pos.X), ArenaMap.ToTile(p.Motion.Pos.Y - PlayerMotion.Height / 2)) != 0) gusty++;
                if (me.LastCorrection > 1) off++;
                if (me.LastCorrection > worst) (worst, worstAt) = (me.LastCorrection, p.Motion.Pos);
            }
        }
        output.WriteLine($"{map.Name}：平靜 {calm} 格，修正超過 1px {off} 格，最大 {worst:F1}px，在 ({worstAt.X / ArenaMap.TileSize:F0},{worstAt.Y / ArenaMap.TileSize:F0})");
        Assert.True(calm > 1000, $"能比對的時間太少：{calm}");
        Assert.True(off == 0, $"{map.Name} 有 {off} 格預測錯，最大 {worst:F1}px，在 {worstAt}");
        Assert.Equal(map.Screens.Count > 0, toppled);
        if (map == Maps.Cliff || map == Maps.Beacon) Assert.True(gusty > 500, $"沒什麼人走進橫風：{gusty}");
    }
}
