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
}
