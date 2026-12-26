using Luckfall.Client;
using Luckfall.Shared;

namespace Luckfall.Tests;

/// <summary>看示範那一頁：規則或數值改了之後，每一段仍要演得出它說的事。</summary>
public class DemoTests
{
    public static TheoryData<string> Names => [.. Demo.Chapters.SelectMany(c => c.Demos).Select(d => d.Name)];

    private static Demo Find(string name) => Demo.Chapters.SelectMany(c => c.Demos).Single(d => d.Name == name);

    private static MatchSim Run(Demo demo, Action<MatchSim>? each = null)
    {
        MatchSim sim = demo.Begin();
        for (int i = 0; i < demo.Length; i++) { demo.Step(sim, i); each?.Invoke(sim); }
        return sim;
    }

    [Theory, MemberData(nameof(Names))]
    public void The_one_showing_never_gets_blown_up(string name) => Assert.Equal(0, Run(Find(name)).Players[0].HitsTaken);

    [Theory]
    [InlineData("符師", 2), InlineData("陣師", 1), InlineData("大爆竹", 2), InlineData("沖天炮", 2), InlineData("連珠炮", 2), InlineData("滾貨道", 1), InlineData("橫風", 1)]
    public void Foes_get_hit_when_the_words_say_so(string name, int foes) =>
        Assert.Equal(foes, Run(Find(name)).Players.Skip(1).Count(p => p.HitsTaken > 0));

    [Theory]
    [InlineData("大鼓"), InlineData("氣流"), InlineData("間歇泉")]
    public void Lifts_carry_the_one_showing_upstairs(string name)
    {
        PlayerState me = Run(Find(name)).Players[0];
        Assert.True(me.Motion.OnGround && me.Motion.Pos.Y < 8 * ArenaMap.TileSize, $"停在 {me.Motion.Pos}");
    }

    [Fact]
    public void The_formation_gathers_luck() => Assert.True(Run(Find("陣師")).Players[0].Luck > 100);

    [Fact]
    public void The_fortune_teller_really_blocks_a_blast()
    {
        bool blocked = false;
        Run(Find("算命師"), sim => blocked |= sim.Events.Any(e => e.Kind == EventKind.Warded));
        Assert.True(blocked);
    }

    [Fact]
    public void The_foe_wastes_a_firecracker_on_the_shadow()
    {
        bool fooled = false;
        Run(Find("皮影師"), sim => fooled |= sim.Events.Any(e => e.Kind == EventKind.DecoyGone && e.OtherId == 1));
        Assert.True(fooled);
    }

    [Fact]
    public void The_screen_falls_and_the_passage_leads_across()
    {
        Assert.NotEqual(0, Run(Find("屏風")).Fallen);
        Assert.True(Run(Find("洞口")).Players[0].Motion.Pos.X > 12 * ArenaMap.TileSize);
    }

    [Fact]
    public void Only_the_one_who_jumped_away_stays_up_when_the_clouds_scatter()
    {
        PlayerState[] players = [.. Run(Find("雲台")).Players];
        Assert.True(players[0].Motion.OnGround);
        Assert.Equal(9 * ArenaMap.TileSize, players[0].Motion.Pos.Y);
        Assert.Equal(13 * ArenaMap.TileSize, players[1].Motion.Pos.Y);
    }
}
