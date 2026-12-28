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
    public void Jumping_to_the_upper_cloud_beats_waiting_on_the_lower_one()
    {
        MatchSim sim = Run(Find("雲台"));
        Assert.Equal((5 * ArenaMap.TileSize, 13 * ArenaMap.TileSize), ((int)sim.Players[0].Motion.Pos.Y, (int)sim.Players[1].Motion.Pos.Y));
        Assert.All(sim.Players, p => Assert.True(p.Motion.OnGround));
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
    public void Practice_resets_foes_each_cycle_without_moving_the_player()
    {
        Demo demo = Find("算命師");
        MatchSim sim = demo.Begin();
        // 先讓玩家往左移動一段，並把對手打偏且弄暈
        for (int t = 0; t < 20; t++) demo.Step(sim, t, Buttons.Left);
        Vec2 playerPos = sim.Players[0].Motion.Pos;
        sim.Players[1].Motion.Pos = new(2 * ArenaMap.TileSize, 6 * ArenaMap.TileSize);
        sim.Players[1].Motion.Stun = 25;
        sim.Players[1].Luck = 10;

        // 走到下一個循環開始（tick == demo.Length），只重設對手，不動玩家
        for (int t = 20; t < demo.Length; t++) demo.Step(sim, t, Buttons.None);
        Vec2 beforeReset = sim.Players[0].Motion.Pos;
        Assert.True(beforeReset.X < playerPos.X + 1f);
        demo.Step(sim, demo.Length, Buttons.None);

        Vec2 expectedFoe = new(demo.Starts[1].X * ArenaMap.TileSize, demo.Starts[1].Floor * ArenaMap.TileSize);
        Assert.Equal(expectedFoe.X, sim.Players[1].Motion.Pos.X, 1);
        Assert.Equal(expectedFoe.Y, sim.Players[1].Motion.Pos.Y, 1);
        Assert.Equal(0, sim.Players[1].Motion.Stun);
        Assert.Equal(sim.Config.StartingLuck, sim.Players[1].Luck);
        Assert.Equal(beforeReset.X, sim.Players[0].Motion.Pos.X, 1);

        // 重設後的第二輪對手仍照劇本走到前面放爆竹
        bool foeBombed = false;
        for (int t = demo.Length + 1; t < demo.Length + 40; t++)
        {
            demo.Step(sim, t, Buttons.None);
            foeBombed |= sim.Bombs.Any(b => b.OwnerId == 1);
        }
        Assert.True(foeBombed);
    }

    [Theory]
    [InlineData("大爆竹", Trick.Big), InlineData("沖天炮", Trick.Rocket), InlineData("連珠炮", Trick.Scatter)]
    public void Practice_refills_trick_bombs_after_they_explode(string name, Trick trick)
    {
        Demo demo = Find(name);
        MatchSim sim = demo.Begin();
        Assert.Equal(trick, sim.Players[0].Trick);
        // 放出特殊爆竹後手上變空
        demo.Step(sim, 0, Buttons.Bomb);
        Assert.Equal(Trick.None, sim.Players[0].Trick);
        // 等爆竹爆完，練習模式會自動補回同一種特殊爆竹
        for (int t = 1; t <= sim.Config.BombFuseTicks + 10; t++) demo.Step(sim, t, Buttons.None);
        Assert.Equal(trick, sim.Players[0].Trick);
    }

    [Fact]
    public void Practice_keeps_shadow_puppeteer_able_to_cast_and_drives_decoys()
    {
        Demo demo = Find("皮影師");
        MatchSim sim = demo.Begin();
        var puppeteer = new Puppeteer(new NavGraph(sim.Map), 3);
        sim.Players[0].Luck = 0;

        demo.Step(sim, 0, Buttons.Skill, puppeteer);
        Assert.True(sim.Players[0].Luck >= Professions.DecoyCost);
        Assert.NotEmpty(sim.Decoys);

        Vec2 start = sim.Decoys[0].Body.Motion.Pos;
        for (int t = 1; t <= 20; t++) demo.Step(sim, t, Buttons.None, puppeteer);
        Assert.True(sim.Players[0].Luck >= Professions.DecoyCost);
        Assert.NotEmpty(sim.Decoys);
        Assert.NotEqual(start, sim.Decoys[0].Body.Motion.Pos);
    }

    [Theory]
    [InlineData("更夫"), InlineData("蠱師"), InlineData("木匠")]
    public void Practising_a_trade_over_and_over_keeps_working(string name)
    {
        Demo demo = Find(name);
        MatchSim sim = demo.Begin();
        int casts = 0, ready = 0;
        for (int t = 0; t < demo.Length * 12; t++)
        {
            // 一直想放：每次冷卻好就再按一次，還左右走動
            ready = sim.Players[0].Motion.SkillCooldown;
            Buttons walk = t / 40 % 2 == 0 ? Buttons.Right : Buttons.Left;
            demo.Step(sim, t, walk | (t % 2 == 0 ? Buttons.Skill : Buttons.None));
            if (sim.Players[0].Motion.SkillCooldown > ready) casts++;
            Assert.InRange(sim.Traps.Count, 0, Professions.MaxTraps);
            Assert.InRange(sim.Works.Count, 0, Professions.MaxWorks);
            Assert.All(sim.Players, p => Assert.False(sim.Ground.SolidAt(p.Motion.Pos.X, p.Motion.Pos.Y - 2), $"第 {t} 格，{p.Name} 卡在牆裡"));
        }
        Assert.InRange(casts, 4, 100);
    }

    [Fact]
    public void Practice_does_not_put_the_foe_back_inside_a_new_wall()
    {
        Demo demo = Find("木匠");
        MatchSim sim = demo.Begin();
        ref MotionState me = ref sim.Players[0].Motion;
        Vec2 home = new(demo.Starts[1].X * ArenaMap.TileSize, demo.Starts[1].Floor * ArenaMap.TileSize);
        sim.Players[1].Motion.Pos = home with { X = home.X + 5 * ArenaMap.TileSize };
        (me.Pos, me.Facing) = (home with { X = home.X - 22 }, 1);
        demo.Step(sim, 1, Buttons.Skill);
        Assert.True(sim.Ground.SolidAt(home.X, home.Y - 2));
        demo.Step(sim, demo.Length, Buttons.None);
        Assert.False(sim.Ground.SolidAt(sim.Players[1].Motion.Pos.X, sim.Players[1].Motion.Pos.Y - 2));
        // 牆收走之後的下一輪就會歸位
        for (int t = demo.Length + 1; t <= demo.Length * 2; t++) demo.Step(sim, t, Buttons.None);
        Assert.Equal(home.X, sim.Players[1].Motion.Pos.X, 1);
    }

    [Theory, MemberData(nameof(Names))]
    public void Practice_mode_steps_cleanly_for_every_demo(string name)
    {
        Demo demo = Find(name);
        MatchSim sim = demo.Begin();
        var puppeteer = new Puppeteer(new NavGraph(sim.Map), 3);
        for (int t = 0; t <= demo.Length + 10; t++) demo.Step(sim, t, t == 5 ? Buttons.Skill : Buttons.None, puppeteer);
        Assert.Equal(MatchPhase.Playing, sim.Phase);
    }
}
