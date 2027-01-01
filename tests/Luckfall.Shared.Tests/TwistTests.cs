namespace Luckfall.Shared.Tests;

/// <summary>特別玩法要讓人感覺得到差別，但不能把電腦的強弱打亂。</summary>
public class TwistTests
{
    [Theory]
    [InlineData(Twist.Bags, 1.05)]
    [InlineData(Twist.Bombs, 1.15)] // 電腦要用到多出來的爆竹，不然和一般玩法一樣
    [InlineData(Twist.Both, 1.25)]
    [InlineData(Twist.Fireworks, 1.5)]
    [InlineData(Twist.Bowl, .9)]
    [InlineData(Twist.Night, .6)] // 看不遠自然少一點，但不能變成各走各的
    public void Twists_make_matches_livelier_and_keep_the_levels_in_order(Twist twist, double livelier)
    {
        int usual = Usual.Value;
        var (hits, luck) = Play(twist);
        Assert.True(hits > usual * livelier, $"命中 {hits}，一般 {usual}");
        Assert.True(luck[0] < luck[1] && luck[1] < luck[2], string.Join("、", luck));
    }

    [Fact]
    public void Fireworks_hand_everyone_a_new_trick_soon_after_the_last_one()
    {
        MatchConfig rules = Twist.Fireworks.Apply(new());
        var sim = new MatchSim(Maps.Courtyard, ["甲", "乙"], 5, rules);
        void Run(int ticks, Buttons first = Buttons.None) { for (int i = 0; i < ticks; i++) sim.Step([first, Buttons.None]); }
        Run(rules.CountdownTicks + rules.TrickRefillTicks - 1);
        Assert.All(sim.Players, p => Assert.Equal(Trick.None, p.Trick));
        Run(1);
        Assert.All(sim.Players, p => Assert.NotEqual(Trick.None, p.Trick));
        Run(1, Buttons.Bomb);
        Assert.Equal(Trick.None, sim.Players[0].Trick);
        Assert.NotEqual(Trick.None, sim.Bombs[0].Trick);
        Assert.NotEqual(Trick.None, sim.Players[1].Trick);
        Run(rules.TrickRefillTicks);
        Assert.NotEqual(Trick.None, sim.Players[0].Trick);
        Run(60 * MatchConfig.TickRate);
        Assert.DoesNotContain(sim.Events, e => e.Kind == EventKind.BagSpawned);
    }

    [Fact]
    public void Bots_bring_different_professions_every_match_without_leaving_the_least_used_out()
    {
        var rng = new DetRandom(1);
        var seen = new HashSet<Profession>();
        for (int m = 0; m < 40; m++)
        {
            Profession[] cast = Professions.Cast([Profession.Commoner, Profession.Commoner], new int[6], rng);
            Assert.Equal([Profession.Commoner, Profession.Commoner], cast[..2]);
            Assert.Equal(5, cast.Distinct().Count());
            seen.UnionWith(cast);
        }
        Assert.Equal(Professions.All.Count, seen.Count);
        // 分隊時先看自己這隊：每隊四個人都不重複
        int[] teams = [Teams.Red, Teams.Blue, Teams.Red, Teams.Blue, Teams.Red, Teams.Blue, Teams.Red, Teams.Blue];
        Profession[] sides = Professions.Cast([Profession.Commoner, Profession.Commoner], teams, rng);
        Assert.All([Teams.Red, Teams.Blue], t => Assert.Equal(4, sides.Where((_, i) => teams[i] == t).Distinct().Count()));
    }

    [Fact]
    public void Rotating_twists_go_through_all_of_them_and_never_repeat_back_to_back()
    {
        for (ulong seed = 0; seed < 50; seed++)
        {
            var order = new TwistOrder(new(seed));
            Twist[] played = [.. Enumerable.Range(0, 28).Select(_ => order.Next(Twist.Rotate))];
            Assert.All(played.Chunk(7), all => Assert.Equal(7, all.Distinct().Count()));
            Assert.All(played.Zip(played.Skip(1)), pair => Assert.NotEqual(pair.First, pair.Second));
            Assert.DoesNotContain(played, t => t is Twist.None or Twist.Rotate);
            Assert.Equal(Twist.Bags, order.Next(Twist.Bags));
        }
    }

    [Fact]
    public void Lots_ignore_what_everyone_picked()
    {
        var rng = new DetRandom(2);
        var first = new HashSet<Profession>();
        for (int m = 0; m < 60; m++)
        {
            Profession[] cast = Professions.Cast([.. new Profession[8].Select(_ => Profession.Commoner)], new int[8], rng, lots: true);
            Assert.Equal(8, cast.Distinct().Count());
            first.Add(cast[0]);
        }
        Assert.Equal(Professions.All.Count, first.Count);
    }

    /// <summary>看不到的人連位置都不能出現在封包裡；隊友、榜首、被炸到的人與火光旁邊的人看得到，時辰到就全部看得到。</summary>
    [Fact]
    public void Night_leaves_unseen_players_out_of_the_packet()
    {
        MatchConfig rules = Twist.Night.Apply(new());
        MatchSim Start(int[]? teams = null)
        {
            var sim = new MatchSim(Maps.Courtyard, ["甲", "乙", "丙"], 5, rules, teams: teams);
            for (int i = 0; i <= rules.CountdownTicks; i++) sim.Step([]);
            Assert.Equal(MatchPhase.Playing, sim.Phase);
            for (int i = 0; i < 3; i++) sim.Players[i].Motion.Pos = new(100 + i * (rules.Sight + 20), 200);
            return sim;
        }
        bool Sees(MatchSim sim, int viewer, int who)
        {
            PlayerCard[] cards = [.. sim.Players.Select(p => new PlayerCard(p.Name, p.Profession))];
            Vec2 at = Wire.ReadSnapshot(Wire.Open(Wire.Snapshot(MatchSnapshot.Capture(sim, viewer), 0, sim.Players[viewer].Motion)).Body, cards).State.Players[who].Pos;
            Assert.True(Night.Hides(at) || at.DistanceTo(sim.Players[who].Motion.Pos) < 1);
            return !Night.Hides(at);
        }
        MatchSim dark = Start();
        Assert.True(Sees(dark, 0, 0));
        Assert.False(Sees(dark, 0, 1));
        dark.Players[1].Motion.Pos = new(100 + rules.Sight - 5, 200);
        Assert.True(Sees(dark, 0, 1));
        // 榜首戴著發光的皇冠
        dark.Players[2].Luck += 1;
        Assert.True(Sees(dark, 0, 2));
        dark.Players[1].Luck += 1;
        Assert.False(Sees(dark, 0, 2));
        dark.Players[2].Motion.Stun = 10;
        Assert.True(Sees(dark, 0, 2));

        MatchSim lit = Start();
        lit.Step([Buttons.None, Buttons.Bomb, Buttons.None]);
        Assert.NotEmpty(lit.Bombs);
        Assert.True(Sees(lit, 0, 1));

        // 隊友看得到的，自己也看得到
        MatchSim teamed = Start([Teams.Red, Teams.Red, Teams.Blue]);
        Assert.True(Sees(teamed, 0, 1));
        Assert.False(Sees(teamed, 0, 2));
        teamed.Players[1].Motion.Pos = new(100 + (rules.Sight + 20) * 2 - 60, 200);
        Assert.True(Sees(teamed, 0, 2));
    }

    /// <summary>看不到的人放技能、撿東西的事件不送給看不到他的人；和自己有關的、被炸到的照送，平常的玩法全部照送。</summary>
    [Fact]
    public void Night_keeps_unseen_players_doings_out_of_the_events()
    {
        MatchConfig rules = Twist.Night.Apply(new());
        var sim = new MatchSim(Maps.Courtyard, ["甲", "乙", "丙"], 5, rules);
        for (int i = 0; i <= rules.CountdownTicks; i++) sim.Step([]);
        for (int i = 0; i < 3; i++) sim.Players[i].Motion.Pos = new(100 + i * (rules.Sight + 20), 200);
        GameEvent skill = new(EventKind.SkillUsed, sim.Players[1].Motion.Pos, 1, -1, 0), picked = new(EventKind.LuckPicked, sim.Players[1].Motion.Pos, 1, -1, 1);
        Assert.False(Night.Shows(sim, 0, skill));
        Assert.False(Night.Shows(sim, 0, picked));
        Assert.True(Night.Shows(sim, 1, skill));
        // 踩到自己埋的蠱罐、被炸到，都要讓自己知道
        Assert.True(Night.Shows(sim, 0, new(EventKind.TrapSprung, sim.Players[1].Motion.Pos, 1, 0)));
        Assert.True(Night.Shows(sim, 0, new(EventKind.PlayerHit, sim.Players[1].Motion.Pos, 1, 2)));
        // 分身在看不到的地方消失，也不能聽出它在哪裡；本尊站在旁邊不算
        Assert.False(Night.Shows(sim, 0, new(EventKind.DecoyGone, new(100 + 2 * rules.Sight, 188), 1, -1)));
        Assert.True(Night.Shows(sim, 0, new(EventKind.DecoyGone, new(110, 188), 1, -1)));
        Assert.True(Night.Shows(sim, 0, new(EventKind.DecoyGone, new(100 + 2 * rules.Sight, 188), 1, 0)));
        sim.Players[1].Motion.Pos = new(100 + rules.Sight - 5, 200);
        Assert.True(Night.Shows(sim, 0, skill));
        Assert.False(Night.Shows(sim, 0, new(EventKind.DecoyGone, new(100 + 3 * rules.Sight, 188), 1, -1)));

        var day = new MatchSim(Maps.Courtyard, ["甲", "乙", "丙"], 5, new MatchConfig());
        for (int i = 0; i < 3; i++) day.Players[i].Motion.Pos = new(100 + i * 400, 200);
        Assert.True(Night.Shows(day, 0, skill));
    }

    /// <summary>抱著就生財、跑得慢；被炸到就掉出來，剛被炸的人搶不回去；沒人撿就換地方。</summary>
    [Fact]
    public void Bowl_pays_its_holder_until_someone_blasts_it_loose()
    {
        MatchConfig rules = Twist.Bowl.Apply(new()) with { NaturalFirstDelayTicks = 99999, BagTicksPerPlayer = 0 };
        var sim = new MatchSim(Maps.Courtyard, ["甲", "乙"], 5, rules, [Profession.FortuneTeller, Profession.TalismanAdept]);
        void Run(int ticks, Buttons first = Buttons.None, Buttons second = Buttons.None) { for (int i = 0; i < ticks; i++) sim.Step([first, second]); }
        BowlView? Read() => Wire.ReadSnapshot(Wire.Open(Wire.Snapshot(MatchSnapshot.Capture(sim, 1), 0, sim.Players[1].Motion)).Body, [.. sim.Players.Select(p => new PlayerCard(p.Name, p.Profession))]).State.Bowl;
        Run(rules.CountdownTicks);
        Assert.Null(Read());
        // 兩個人先站遠一點，才知道是誰撿的
        sim.Players[0].Motion.Pos = new(60, 300);
        sim.Players[1].Motion.Pos = new(Maps.Courtyard.PixelWidth - 60, 300);
        Run(rules.BowlFirstDelayTicks + 1);
        Assert.Equal(-1, Read()!.Value.HolderId);
        Assert.True(Read()!.Value.Pos.DistanceTo(sim.Bowl!.Body.Pos) < 1);
        sim.Players[0].Motion.Pos = sim.Bowl.Body.Pos;
        Run(1);
        Assert.Equal(0, Read()!.Value.HolderId);
        int before = sim.Players[0].Luck;
        Run(rules.BowlPayTicks * 3, Buttons.Right);
        Assert.Equal(before + 3 * BowlState.Pay, sim.Players[0].Luck);
        Assert.Equal(BowlState.SpeedPercent, sim.Players[0].Motion.SpeedPercent);

        sim.Players[1].Motion.Pos = sim.Players[0].Motion.Pos;
        Run(1, Buttons.None, Buttons.Bomb);
        sim.Players[1].Motion.Pos = new(Maps.Courtyard.PixelWidth - 60, 300);
        while (sim.Bombs.Count > 0) { sim.Players[0].Motion.Pos = sim.Bombs[0].Body.Pos; Run(1); }
        Assert.True(sim.Players[0].Stunned);
        Assert.Equal(-1, sim.Bowl.HolderId);
        Vec2 fell = sim.Bowl.Body.Pos;
        sim.Players[0].Motion.Pos = new(60, 300);
        Run(rules.BowlIdleTicks + rules.DropPickupDelayTicks + 3);
        Assert.True(sim.Bowl is null || sim.Bowl.HolderId < 0);
        Run(2);
        Assert.NotNull(sim.Bowl);
        Assert.True(sim.Bowl.Idle < 10);
    }

    /// <summary>六個電腦、三種難度各兩個，數命中與各難度的氣運。</summary>
    /// <summary>一般玩法的命中數，每一列都拿來比，算一次就好。</summary>
    private static readonly Lazy<int> Usual = new(() => Play(Twist.None).Hits);

    private static (int Hits, int[] Luck) Play(Twist twist)
    {
        const int matches = 60, players = 6;
        var nav = new NavGraph(Maps.Courtyard);
        // 尋路快取不是執行緒安全的，先填滿
        for (int n = 0; n < nav.Count; n++) nav.CostTo(0, n);
        int hits = 0;
        var luck = new int[3];
        Parallel.For(0, matches, m =>
        {
            var sim = new MatchSim(Maps.Courtyard, [.. Enumerable.Range(0, players).Select(i => $"{i}")], (ulong)m + 52000,
                twist.Apply(new() { MatchTicks = 180 * MatchConfig.TickRate }), [.. Enumerable.Range(0, players).Select(i => (Profession)((i + m) % 4))]);
            BotBrain[] bots = [.. Enumerable.Range(0, players).Select(i => new BotBrain(i, nav, (ulong)(m * 91 + i), (BotLevel)((i + m) % 3)))];
            var inputs = new Buttons[players];
            while (sim.Phase != MatchPhase.Finished)
            {
                for (int i = 0; i < players; i++) inputs[i] = bots[i].Think(sim);
                sim.Step(inputs);
                Interlocked.Add(ref hits, sim.Events.Count(e => e.Kind == EventKind.PlayerHit));
            }
            for (int i = 0; i < players; i++) Interlocked.Add(ref luck[(i + m) % 3], sim.Players[i].Luck);
        });
        return (hits, luck);
    }
}
