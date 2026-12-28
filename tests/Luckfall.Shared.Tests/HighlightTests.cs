using Luckfall.Shared;

namespace Luckfall.Tests;

public class HighlightTests
{
    private readonly MatchSim _sim = new(Maps.All[0], ["甲", "乙", "丙", "丁"], 1);
    private readonly Highlight _best = new();
    private int _tick;

    private void Run(int ticks, params GameEvent[] first)
    {
        for (int i = 0; i < ticks; i++)
        {
            _sim.Step([]);
            _tick++;
            _best.Advance(MatchSnapshot.Capture(_sim, 0), i == 0 ? first : []);
        }
    }

    private static GameEvent Hit(int victim, int by, int amount) => new(EventKind.PlayerHit, default, victim, by, amount);

    [Fact]
    public void Keeps_the_run_that_scattered_the_most()
    {
        Run(100);
        Run(200, Hit(1, 0, 20), Hit(2, 0, 20));
        int start = _tick;
        Run(10, Hit(0, 3, 40));
        Run(10, Hit(1, 3, 10), Hit(2, 3, 30));
        Run(200);
        Run(200, Hit(1, 0, 25), Hit(2, 0, 20));
        Assert.Equal((3, 3, 80), (_best.PlayerId, _best.Victims, _best.Luck));
        // 從第一次炸中前 1.5 秒到最後一次炸中後 1 秒
        Assert.Equal(start + 1 - 45, _best.Clip[0].State.Tick);
        Assert.Equal(start + 11 + 30, _best.Clip[^1].State.Tick);
        Assert.Equal(Enumerable.Range(_best.Clip[0].State.Tick, _best.Clip.Count), _best.Clip.Select(f => f.State.Tick));
    }

    [Fact]
    public void Single_hits_self_hits_and_slow_runs_do_not_count()
    {
        Run(60);
        Run(40, Hit(0, 0, 50), Hit(1, 0, 90));
        Run(40, Hit(2, 0, 90));
        Assert.Empty(_best.Clip);
    }

    [Fact]
    public void Early_run_starts_from_the_first_snapshot()
    {
        Run(5);
        Run(10, Hit(1, 0, 20), Hit(2, 0, 20));
        Assert.Equal(1, _best.Clip[0].State.Tick);
        Assert.Equal(15, _best.Clip.Count);
    }

    /// <summary>一局打完通常都有東西可以重播，長度也不會拖太久。</summary>
    [Fact]
    public void Real_matches_have_something_to_show()
    {
        var nav = new NavGraph(Maps.All[0]);
        int shown = 0;
        for (int seed = 1; seed <= 6; seed++)
        {
            var sim = new MatchSim(Maps.All[0], ["甲", "乙", "丙", "丁"], (ulong)seed);
            BotBrain[] bots = [.. Enumerable.Range(0, 4).Select(i => new BotBrain(i, nav, (ulong)(seed * 10 + i)))];
            var best = new Highlight();
            while (sim.Phase != MatchPhase.Finished)
            {
                sim.Step([.. bots.Select(b => b.Think(sim))]);
                best.Advance(MatchSnapshot.Capture(sim, 0), sim.Events);
            }
            if (best.Victims == 0) continue;
            Assert.True(best.Victims >= 2);
            Assert.InRange(best.Clip.Count, 60, 180);
            shown++;
        }
        // 兩百局裡有一兩局從頭到尾沒有人一次炸中兩個
        Assert.InRange(shown, 5, 6);
    }
}
