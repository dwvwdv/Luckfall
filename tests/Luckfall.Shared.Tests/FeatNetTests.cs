using Luckfall.Shared;

namespace Luckfall.Tests;

public class FeatNetTests
{
    /// <summary>連線時只有延遲過的快照與事件，還是要認得出絕活，也不能憑空多算。</summary>
    [Theory]
    [InlineData("龍舟渡", 0, 0, 0)]
    [InlineData("染坊", 0, 0, 0)]
    [InlineData("龍舟渡", 3, 1, .05f)]
    [InlineData("染坊", 3, 1, .05f)]
    public void Client_sees_about_the_same_feats_as_the_server(string name, int delay, int jitter, float loss)
    {
        ArenaMap map = Maps.All.First(m => m.Name == name);
        var nav = new NavGraph(map);
        int server = 0, client = 0;
        // 絕活一局平均不到一次，局數太少時，職業或電腦小改一下就會不夠
        Parallel.For(1, 25, g =>
        {
            var net = new FakeNetwork(new()
            {
                FillTo = 4, MapIndex = Maps.All.IndexOf(map), LobbyTicks = 5, ResultTicks = 1, Match = new() { CountdownTicks = 5, MatchTicks = 300 * MatchConfig.TickRate },
            }) { Delay = delay, Jitter = jitter, Loss = loss };
            NetClient me = net.Join("甲").Client;
            while (me.Current?.Phase != MatchPhase.Playing) { net.Tick(); me.Step(Buttons.None); }
            var brain = new BotBrain(me.LocalId, nav, (ulong)g, BotLevel.Normal);
            Feat real = new(map, me.LocalId), seen = new(map, me.LocalId);
            while (me.Current!.Phase == MatchPhase.Playing && net.Host.Sim is { Phase: MatchPhase.Playing } sim)
            {
                Buttons input = brain.Think(sim);
                net.Tick();
                if (net.Host.Sim is { } now && real.Step(MatchSnapshot.Capture(now, me.LocalId), now.Events)) Interlocked.Increment(ref server);
                me.Step(input);
                if (seen.Step(me.Current, me.Events)) Interlocked.Increment(ref client);
            }
        });
        Assert.True(server >= 5, $"伺服器上只有 {server} 次，量不出來");
        Assert.InRange(client, server * .6, server * 1.4 + 1);
    }
}
