namespace Luckfall.Shared.Tests;

public class MatchTapeTests
{
    private static (byte[] File, List<MatchSnapshot> States, List<GameEvent[]> Events) Record(int seconds = 40)
    {
        ArenaMap map = Maps.Courtyard;
        var nav = new NavGraph(map);
        Profession[] cast = [.. Enumerable.Range(0, 6).Select(i => (Profession)(i % Professions.All.Count))];
        var sim = new MatchSim(map, [.. cast.Select((_, i) => $"第{i}")], 77, new() { MatchTicks = seconds * MatchConfig.TickRate }, cast);
        BotBrain[] bots = [.. cast.Select((_, i) => new BotBrain(i, nav, (ulong)i + 5, BotLevel.Hard))];
        var puppeteer = new Puppeteer(nav, 3);
        PlayerCard[] cards = [.. sim.Players.Select(p => new PlayerCard(p.Name, p.Profession, Title: p.Id, Dye: p.Id))];
        var tape = new MatchTape.Recorder(new(2, Maps.All.IndexOf(map), cards), Weather.Rain);
        var (states, all) = (new List<MatchSnapshot>(), new List<GameEvent[]>());
        var inputs = new Buttons[6];
        while (sim.Phase != MatchPhase.Finished)
        {
            for (int i = 0; i < inputs.Length; i++) inputs[i] = bots[i].Think(sim);
            puppeteer.Drive(sim);
            sim.Step(inputs);
            // 打到一半有人接手電腦的座位
            if (sim.Tick == 300) cards = [.. cards.Select((c, i) => i == 4 ? c with { Name = "接手" } : c)];
            var now = MatchSnapshot.Capture(sim, 2);
            tape.Add(now, sim.Events, sim.Tick == 200 ? [new(1, 3)] : [], cards);
            states.Add(now);
            all.Add([.. sim.Events]);
        }
        return (tape.Finish(), states, all);
    }

    [Fact]
    public void Playing_a_tape_back_shows_the_same_match()
    {
        var (file, states, events) = Record();
        MatchTape tape = MatchTape.Load(file)!;
        Assert.Equal((2, Weather.Rain, "第2"), (tape.Info.LocalId, tape.Sky, tape.Info.Cards[2].Name));
        Assert.Equal(states.Count, tape.Frames.Count);
        for (int i = 0; i < states.Count; i++)
        {
            var (state, seen, said, cards) = tape.Frames[i];
            Assert.Equal((states[i].Tick, states[i].Phase, states[i].TicksLeft, states[i].SkillCooldown), (state.Tick, state.Phase, state.TicksLeft, state.SkillCooldown));
            Assert.Equal(states[i].Players.Select(p => (p.Luck, p.HitsLanded, p.HitsTaken, p.Stunned, p.Trick)), state.Players.Select(p => (p.Luck, p.HitsLanded, p.HitsTaken, p.Stunned, p.Trick)));
            Assert.All(states[i].Players.Zip(state.Players), p => Assert.True(p.First.Pos.DistanceTo(p.Second.Pos) < .1f));
            Assert.Equal((states[i].Bombs.Length, states[i].Orbs.Length, states[i].Decoys.Length), (state.Bombs.Length, state.Orbs.Length, state.Decoys.Length));
            Assert.Equal(events[i].Select(e => (e.Kind, e.PlayerId, e.OtherId)), seen.Select(e => (e.Kind, e.PlayerId, e.OtherId)));
            Assert.Equal(state.Tick >= 300 ? "接手" : "第4", state.Players[4].Name);
            Assert.Equal(state.Tick == 200 ? 1 : 0, said.Length);
        }
        // 五分鐘約 1 MB，留十二局才不佔地方
        Assert.True(file.Length < 40 * 6000, $"{file.Length}");
    }

    [Fact]
    public void A_damaged_or_older_tape_is_refused_or_cut_short_but_never_throws()
    {
        var (file, states, _) = Record(10);
        Assert.Null(MatchTape.Load([]));
        Assert.Null(MatchTape.Load([(byte)(Wire.Version - 1), .. file[1..]]));
        Assert.Null(MatchTape.Load(file[..3]));
        // 存到一半當機：前面錄好的還看得到
        Assert.InRange(MatchTape.Load(file[..(file.Length / 2)])!.Frames.Count, 1, states.Count - 1);
        var rng = new Random(4);
        for (int i = 0; i < 300; i++)
        {
            byte[] noisy = [.. file];
            for (int k = 0; k < 3; k++) noisy[rng.Next(1, noisy.Length)] = (byte)rng.Next(256);
            MatchTape.Load(noisy);
        }
    }

    [Fact]
    public void Single_frame_step_clamps_to_tape_bounds()
    {
        Assert.Equal(0, MatchTape.Step(0, 0, 1));
        Assert.Equal(0, MatchTape.Step(0, 0, -1));
        Assert.Equal(0, MatchTape.Step(0, 1, 1));
        Assert.Equal(0, MatchTape.Step(0, 1, -1));
        Assert.Equal(1, MatchTape.Step(0, 10, 1));
        Assert.Equal(0, MatchTape.Step(0, 10, -1));
        Assert.Equal(9, MatchTape.Step(9, 10, 1));
        Assert.Equal(8, MatchTape.Step(9, 10, -1));
        Assert.Equal(4, MatchTape.Step(5, 10, -1));
        Assert.Equal(6, MatchTape.Step(5, 10, 1));
    }

    [Fact]
    public void Next_and_prev_blast_step_cleanly_through_all_hits_without_getting_stuck()
    {
        const int lead = 2 * MatchConfig.TickRate; // 60
        int[] blasts = [100, 300, 500];

        Assert.Equal(-1, MatchTape.NextBlast([], 0, lead));
        Assert.Equal(-1, MatchTape.PrevBlast([], 100, lead));

        // 連按下一炸：依序跳到 40 → 240 → 440 → 繞回 40
        int at = MatchTape.NextBlast(blasts, 0, lead);
        Assert.Equal(40, at);
        at = MatchTape.NextBlast(blasts, at, lead);
        Assert.Equal(240, at);
        at = MatchTape.NextBlast(blasts, at, lead);
        Assert.Equal(440, at);
        at = MatchTape.NextBlast(blasts, at, lead);
        Assert.Equal(40, at);

        // 連按上一炸：從最後一炸後面開始，440 → 240 → 40 → 繞回 440
        at = MatchTape.PrevBlast(blasts, 600, lead);
        Assert.Equal(440, at);
        at = MatchTape.PrevBlast(blasts, at, lead);
        Assert.Equal(240, at);
        at = MatchTape.PrevBlast(blasts, at, lead);
        Assert.Equal(40, at);
        at = MatchTape.PrevBlast(blasts, at, lead);
        Assert.Equal(440, at);

        // 跳到最後一炸（440）後正在播放，還沒演到炸中（500）時再按上一炸，仍要往前一炸而不是卡在同一炸
        Assert.Equal(240, MatchTape.PrevBlast(blasts, 440 + 15, lead));
        Assert.Equal(240, MatchTape.PrevBlast(blasts, 499, lead));
        // 已經看過 500 那一炸後再按上一炸，會先回到 440 重看那一炸
        Assert.Equal(440, MatchTape.PrevBlast(blasts, 520, lead));

        // 炸中時間早於 Lead 時起跳格不小於 0，連按也不卡在開頭
        int[] early = [30, 200];
        Assert.Equal(140, MatchTape.NextBlast(early, 0, lead));
        Assert.Equal(0, MatchTape.NextBlast(early, 140, lead));
        Assert.Equal(140, MatchTape.PrevBlast(early, 250, lead));
        Assert.Equal(0, MatchTape.PrevBlast(early, 140, lead));
        Assert.Equal(140, MatchTape.PrevBlast(early, 0, lead));

        // 兩炸隔不到 lead：起跳格 70 在第一炸 100 之前，上一炸仍要退到第一炸的起跳格，不能卡住
        int[] close = [100, 130];
        Assert.Equal(70, MatchTape.NextBlast(close, MatchTape.NextBlast(close, 0, lead), lead));
        Assert.Equal(40, MatchTape.PrevBlast(close, 70, lead));
        Assert.Equal(70, MatchTape.PrevBlast(close, 40, lead));
    }

    [Fact]
    public void BlastsOf_excludes_self_hits_and_matches_recorded_events()
    {
        var (file, _, _) = Record(20);
        MatchTape tape = MatchTape.Load(file)!;
        for (int p = 0; p < tape.Info.Cards.Length; p++)
        {
            int[] blasts = tape.BlastsOf(p);
            int[] expected = [.. Enumerable.Range(0, tape.Frames.Count)
                .Where(i => tape.Frames[i].Events.Any(e => e.Kind == EventKind.PlayerHit && e.OtherId == p && e.PlayerId != p))];
            Assert.Equal(expected, blasts);
        }
    }
}
