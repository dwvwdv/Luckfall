using Luckfall.Client;
using Luckfall.Shared;
using Xunit.Abstractions;

namespace Luckfall.Tests;

public class DodgeTests(ITestOutputHelper output)
{
    /// <summary>爆竹消失和爆炸的消息在連線時不會同一格到；單機、順暢與延遲的連線都要認得出來，也不能說閃過了卻被炸。</summary>
    [Theory]
    [InlineData(0, 0, 0f)]
    [InlineData(1, 1, .02f)]
    [InlineData(2, 2, .05f)]
    public void Close_calls_are_noticed_online_and_never_followed_by_a_hit(int delay, int jitter, float loss)
    {
        int dodges = 0, hits = 0, wrong = 0, counted = 0;
        for (int game = 0; game < 4; game++)
        {
            var net = new FakeNetwork(new() { FillTo = 4, LobbyTicks = 30, Match = new() { CountdownTicks = 5, MatchTicks = 120 * MatchConfig.TickRate } }) { Delay = delay, Jitter = jitter, Loss = loss };
            NetClient[] clients = [.. Enumerable.Range(0, 4).Select(i => net.Join($"P{i}").Client)];
            net.Tick(20);
            foreach (NetClient c in clients) c.SetReady(true);
            while (clients.Any(c => c.State != NetState.Playing)) net.Tick();
            ArenaMap map = net.Host.Sim!.Map;
            var nav = new NavGraph(map);
            BotBrain[] brains = [.. clients.Select((c, i) => new BotBrain(c.LocalId, nav, (ulong)(game * 10 + i + 1), BotLevel.Normal, BotTrait.Of(BotTrait.Cast[i].Name)))];
            DodgeWatch[] watches = [.. clients.Select(_ => new DodgeWatch(new()))];
            int[] last = [-99, -99, -99, -99];
            for (int tick = 0; net.Host.Sim is { } sim && sim.Phase != MatchPhase.Finished; tick++)
            {
                for (int i = 0; i < 4; i++)
                {
                    NetClient c = clients[i];
                    c.Step(brains[i].Think(sim));
                    if (c.Current is not { } now) continue;
                    if (watches[i].Advance(now.Ground(map), now, c.Events, c.LocalId)) (dodges, last[i]) = (dodges + 1, tick);
                    if (!c.Events.Any(e => e.Kind == EventKind.PlayerHit && e.PlayerId == c.LocalId)) continue;
                    hits++;
                    // 緊接著被另一顆炸到是有可能的，那一格會有新的爆炸
                    if (tick - last[i] <= 6 && !c.Events.Any(e => e.Kind == EventKind.Exploded)) wrong++;
                }
                net.Tick();
            }
            counted += watches.Sum(w => w.Count);
        }
        Assert.Equal(dodges, counted);
        output.WriteLine($"DODGE delay={delay} 閃過={dodges} 被炸={hits} 說閃過卻被同一顆炸={wrong}");
        Assert.InRange(dodges, 15, hits);
        Assert.Equal(0, wrong);
    }
}
