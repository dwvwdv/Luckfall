using Luckfall.Shared;
using Xunit.Abstractions;

namespace Luckfall.Tests;

public class ProfessionTests(ITestOutputHelper output)
{
    private static readonly ArenaMap Flat = new("flat",
    [
        "##############################",
        "#............................#",
        "#............................#",
        "#............................#",
        "#............................#",
        "#.....P...........P..........#",
        "##############################",
    ]);

    /// <summary>玩家 0 在 x=100，玩家 1 在 x=400；沒有自然氣運。</summary>
    private static MatchSim Duel(Profession mine, Profession other = Profession.Commoner)
    {
        var sim = new MatchSim(Flat, ["A", "B"], 1, new() { CountdownTicks = 1 }, [mine, other]);
        sim.Step([]);
        Move(sim, 0, 100);
        Move(sim, 1, 400);
        return sim;
    }

    private static void Move(MatchSim sim, int id, float x) => sim.Players[id].Motion.Pos = new(x, 96);

    [Fact]
    public void Adept_detonates_every_own_bomb_at_once_and_only_when_there_is_one()
    {
        MatchSim sim = Duel(Profession.TalismanAdept);
        sim.Step([Buttons.Skill]);
        Assert.Equal(0, sim.Players[0].Motion.SkillCooldown);
        sim.Step([Buttons.Bomb, Buttons.Bomb]);
        Move(sim, 0, 200);
        sim.Step([Buttons.Skill]);
        Assert.DoesNotContain(sim.Events, e => e.Kind == EventKind.Exploded); // 對手有一瞬間能反應
        int waited = 0;
        while (sim.Events.All(e => e.Kind != EventKind.Exploded)) { sim.Step([]); waited++; }
        Assert.InRange(waited, 1, Professions.TalismanFuseTicks(1));
        Assert.Contains(sim.Events, e => e.Kind == EventKind.Exploded && e.PlayerId == 0);
        Assert.Equal(1, Assert.Single(sim.Bombs).OwnerId);
        Assert.True(sim.Players[0].Motion.SkillCooldown > 0);
    }

    /// <summary>對手越少，催符留的反應時間越長；隊友不算對手。</summary>
    [Theory]
    [InlineData(2, false, 12)]
    [InlineData(3, false, 9)]
    [InlineData(4, false, 6)]
    [InlineData(8, false, 6)]
    [InlineData(4, true, 9)]
    [InlineData(8, true, 6)]
    public void Talisman_fuse_depends_on_how_many_foes(int players, bool teamed, int ticks)
    {
        var sim = new MatchSim(Maps.Courtyard, [.. Enumerable.Range(0, players).Select(i => $"{i}")], 1, new() { CountdownTicks = 0 },
            [.. Enumerable.Repeat(Profession.TalismanAdept, players)], teamed ? [.. Enumerable.Range(0, players).Select(i => 1 + i % 2)] : null);
        while (sim.Phase != MatchPhase.Playing) sim.Step([]);
        sim.Step([Buttons.Bomb]);
        sim.Step([Buttons.Skill]);
        int waited = 1;
        while (sim.Events.All(e => e.Kind != EventKind.Exploded)) { sim.Step([]); waited++; }
        Assert.InRange(waited, ticks, ticks + 1);
    }

    /// <summary>冷卻快結束時早按一點也算，而且只發動一次。</summary>
    [Theory]
    [InlineData(Profession.FormationMaster, 4, 1)]
    [InlineData(Profession.FormationMaster, 5, 0)]
    [InlineData(Profession.FortuneTeller, 4, 1)]
    [InlineData(Profession.Commoner, 4, 1)]
    [InlineData(Profession.Commoner, 5, 0)]
    public void Skill_pressed_a_little_early_still_counts(Profession mine, int early, int casts)
    {
        MatchSim sim = Duel(mine);
        sim.Players[0].Motion.SkillCooldown = (ushort)(early + 1);
        int used = 0;
        sim.Step([Buttons.Skill]);
        for (int i = 0; i < 20; i++) { used += sim.Events.Count(e => e.Kind == EventKind.SkillUsed); sim.Step([]); }
        Assert.Equal(casts, used);
        Assert.Equal(casts > 0, sim.Players[0].Motion.SkillCooldown > 0);
    }

    /// <summary>僵直快結束時就按跳躍或技能，恢復的那一刻就動作，不必再按一次。</summary>
    [Theory]
    [InlineData(3, true)]
    [InlineData(6, false)]
    public void Keys_pressed_just_before_a_stun_ends_still_count(int left, bool counts)
    {
        MatchSim sim = Duel(Profession.Commoner);
        for (int i = 0; i < 5; i++) sim.Step([]);
        sim.Players[0].Motion.Stun = (byte)left;
        float ground = sim.Players[0].Motion.Pos.Y, top = ground;
        bool rolled = false;
        for (int i = 0; i < 15; i++)
        {
            sim.Step([i < 2 ? Buttons.Jump | Buttons.Skill : Buttons.None]);
            top = Math.Min(top, sim.Players[0].Motion.Pos.Y);
            rolled |= sim.Players[0].Motion.Roll > 0;
            if (i < left - 1) Assert.False(rolled || top < ground, $"第 {i} 格還在僵直");
        }
        Assert.Equal(counts, rolled);
        Assert.Equal(counts, top < ground - 5);
    }

    [Fact]
    public void Formation_gathers_luck_and_slows_only_others()
    {
        MatchSim sim = Duel(Profession.FormationMaster);
        Move(sim, 1, 150);
        sim.Step([Buttons.None, Buttons.Bomb]);
        while (sim.Orbs.Count == 0) sim.Step([]);
        while (sim.Players[1].Stunned || sim.Players[0].Stunned) sim.Step([]);
        for (int i = 0; i < 30; i++) sim.Step([]);
        Move(sim, 0, 260);
        Move(sim, 1, 420);
        sim.Step([Buttons.Skill]);
        ZoneState zone = Assert.Single(sim.Zones);
        Move(sim, 0, 330);
        Move(sim, 1, 215);
        for (int i = 0; i < 8; i++) sim.Step([Buttons.None, Buttons.Right]);
        Assert.Equal(PlayerMotion.RunSpeed * .6f, sim.Players[1].Motion.Vel.X, 1f);
        Move(sim, 0, 230);
        for (int i = 0; i < 6; i++) sim.Step([Buttons.Right, Buttons.None]);
        Assert.Equal(PlayerMotion.RunSpeed, sim.Players[0].Motion.Vel.X, 1f);
        for (int i = 0; i < Professions.ZoneTicks; i++) sim.Step([]);
        Assert.Empty(sim.Zones);
        Assert.Equal(200, sim.TotalLuck);
        Assert.NotNull(zone);
    }

    [Fact]
    public void Formation_pulls_loose_luck_toward_its_centre()
    {
        MatchSim sim = Duel(Profession.FormationMaster);
        sim.Step([Buttons.None, Buttons.Bomb]);
        while (sim.Orbs.Count == 0) sim.Step([]);
        Move(sim, 1, 60);
        for (int i = 0; i < 45; i++) sim.Step([]);
        float x = sim.Orbs.Average(o => o.Body.Pos.X);
        // 站在旁邊布陣後離開，避免直接撿走
        Move(sim, 0, x - 40);
        sim.Step([Buttons.Skill]);
        Vec2 centre = sim.Zones[0].Pos;
        Move(sim, 0, 60);
        int[] inside = [.. sim.Orbs.Where(o => o.Body.Pos.DistanceTo(centre) < 60).Select(o => o.Id)];
        Assert.NotEmpty(inside);
        for (int i = 0; i < 60; i++) sim.Step([]);
        Assert.All(sim.Orbs.Where(o => inside.Contains(o.Id)), o => Assert.True(o.Body.Pos.DistanceTo(centre) < 12));
    }

    [Fact]
    public void Ward_blocks_exactly_one_blast()
    {
        MatchSim sim = Duel(Profession.FortuneTeller);
        sim.Step([Buttons.Bomb]);
        while (sim.Bombs[0].Fuse > 5) sim.Step([]);
        sim.Step([Buttons.Skill]);
        while (sim.Bombs.Count > 0) sim.Step([]);
        Assert.Contains(sim.Events, e => e.Kind == EventKind.Warded);
        Assert.Equal(100, sim.Players[0].Luck);
        Assert.False(sim.Players[0].Stunned);
        Assert.Equal(0, sim.Players[0].Ward);
    }

    [Fact]
    public void Only_the_fortune_teller_sees_natural_luck_early()
    {
        var sim = new MatchSim(Maps.Courtyard, ["算", "凡"], 4, new() { CountdownTicks = 1 }, [Profession.FortuneTeller, Profession.Commoner]);
        int early = 0;
        for (int i = 0; i < 90 * 30; i++)
        {
            sim.Step([]);
            Vec2? teller = MatchSnapshot.Capture(sim, 0).PendingNatural, commoner = MatchSnapshot.Capture(sim, 1).PendingNatural;
            if (teller != null && commoner == null) early++;
            if (commoner != null) Assert.Equal(teller, commoner);
        }
        Assert.InRange(early, 5 * 30, 25 * 30);
    }

    [Fact]
    public void Commoner_rolls_carries_three_bombs_and_recovers_sooner()
    {
        MatchSim sim = Duel(Profession.Commoner, Profession.FormationMaster);
        float x = sim.Players[0].Motion.Pos.X;
        sim.Step([Buttons.Skill]);
        for (int i = 0; i < 8; i++) sim.Step([Buttons.Right]);
        Assert.True(sim.Players[0].Motion.Pos.X - x > 70 || sim.Players[0].Motion.Pos.X < x - 40);
        for (int i = 0; i < 40; i++) sim.Step([i % 2 == 0 ? Buttons.Bomb : Buttons.None]);
        Assert.Equal(3, sim.Bombs.Count);
        while (!sim.Players[0].Stunned) sim.Step([]);
        Assert.True(sim.Players[0].Motion.Stun < sim.Config.StunTicks);
    }

    /// <summary>對手越少，凡人的僵直越短；隊友不算對手，別的職業不受影響。</summary>
    [Theory]
    [InlineData(2, false, 50)] [InlineData(3, false, 60)] [InlineData(4, false, 80)] [InlineData(8, false, 80)] [InlineData(4, true, 60)]
    public void Commoner_recovers_sooner_with_fewer_foes(int players, bool teams, int percent)
    {
        foreach (Profession job in new[] { Profession.Commoner, Profession.FormationMaster })
        {
            var sim = new MatchSim(Maps.Courtyard, [.. Enumerable.Range(0, players).Select(i => $"{i}")], 1, new() { CountdownTicks = 1 },
                [.. Enumerable.Repeat(job, players)], teams ? [.. Enumerable.Range(0, players).Select(i => i % 2 == 0 ? Teams.Red : Teams.Blue)] : null);
            sim.Step([]);
            for (int t = 0; !sim.Players[0].Stunned; t++)
            {
                Assert.True(t < 200);
                sim.Step([t == 0 ? Buttons.Bomb : Buttons.None]);
            }
            Assert.Equal(job == Profession.Commoner ? sim.Config.StunTicks * percent / 100 : sim.Config.StunTicks, sim.Players[0].Motion.Stun);
        }
    }

    [Theory]
    [InlineData(Profession.Commoner, true)] [InlineData(Profession.TalismanAdept, false)]
    public void Commoner_picks_up_from_further_away(Profession profession, bool reaches)
    {
        MatchSim sim = Duel(profession);
        // 讓對手自炸掉出氣運，再把其中一顆放到兩種撿取距離之間
        sim.Step([Buttons.None, Buttons.Bomb]);
        while (sim.Orbs.Count == 0) sim.Step([]);
        LuckOrb orb = sim.Orbs[0];
        int value = orb.Value;
        orb.PickupDelay = 0;
        orb.Body = new() { Pos = new(sim.Players[0].Motion.Pos.X + sim.Config.PickupRadius * 1.2f, 92) };
        sim.Step([]);
        Assert.Equal(reaches ? 100 + value : 100, sim.Players[0].Luck);
    }

    /// <summary>用大量 Bot 對局檢查沒有職業明顯過強。Bot 不等於真人，只用來抓離譜的數值。</summary>
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)] [InlineData(6)] [InlineData(7)] [InlineData(8)] [InlineData(11)] [InlineData(12)] [InlineData(13)] [InlineData(14)] [InlineData(15)] [InlineData(16)]
    public void No_profession_dominates_in_bot_matches(int mapIndex)
    {
        const int matches = 60;
        ArenaMap map = Maps.All[mapIndex];
        var nav = new NavGraph(map);
        // 先算好所有路徑，之後各執行緒只讀
        for (int n = 0; n < nav.Count; n++) nav.CostTo(0, n);
        var luck = new long[Professions.All.Count];
        var wins = new int[Professions.All.Count];
        var casts = new int[Professions.All.Count];
        Parallel.For(0, matches, m =>
        {
            Profession[] cast = [.. Enumerable.Range(0, 8).Select(i => (Profession)((i + m) % Professions.All.Count))];
            var sim = new MatchSim(map, [.. cast.Select((_, i) => $"{i}")], (ulong)m + 1000, null, cast);
            BotBrain[] bots = [.. Enumerable.Range(0, 8).Select(i => new BotBrain(i, nav, (ulong)(m * 50 + i)))];
            var puppeteer = new Puppeteer(nav, (ulong)m);
            var inputs = new Buttons[8];
            while (sim.Phase != MatchPhase.Finished)
            {
                for (int i = 0; i < 8; i++) inputs[i] = bots[i].Think(sim);
                puppeteer.Drive(sim);
                sim.Step(inputs);
                foreach (GameEvent e in sim.Events) if (e.Kind == EventKind.SkillUsed) Interlocked.Increment(ref casts[e.Amount]);
            }
            foreach (PlayerState p in sim.Players) Interlocked.Add(ref luck[(int)p.Profession], p.Luck);
            foreach (RankEntry r in sim.Ranking().Where(r => r.Rank == 1)) Interlocked.Increment(ref wins[(int)cast[r.PlayerId]]);
        });
        for (int i = 0; i < luck.Length; i++)
            output.WriteLine($"{map.Name} {Professions.All[i].Name} 平均氣運={luck[i] / (matches * 8f / Professions.All.Count):F0} 勝場={wins[i]}/{matches} 每場每人施放={casts[i] / (matches * 8f / Professions.All.Count):F1}");
        double average = luck.Average();
        Assert.All(luck, l => Assert.InRange(l / average, .75, 1.25));
        Assert.All(casts, c => Assert.True(c > matches));
    }
}
