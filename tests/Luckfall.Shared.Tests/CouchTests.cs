using Luckfall.Client;
using Luckfall.Shared;

namespace Luckfall.Tests;

/// <summary>幾個人用同一台電腦的單機對局。</summary>
public class CouchTests
{
    private static LocalMatch Match(int players, int[]? sides = null, int crew = 2) =>
        new(Maps.All[0], players, Profession.Commoner, BotLevel.Normal, 7, false, new MatchConfig(), sides, ((Profession[])[Profession.FortuneTeller, Profession.TalismanAdept, Profession.FormationMaster])[..(crew - 1)]);

    [Fact]
    public void Each_person_moves_only_their_own_character()
    {
        LocalMatch match = Match(2);
        while (match.Current!.Phase == MatchPhase.Countdown) match.Step(Buttons.None);
        float first = match.Current.Players[0].Pos.X, second = match.Current.Players[1].Pos.X;
        for (int i = 0; i < 10; i++)
        {
            match.GuestInputs[0] = Buttons.Right;
            match.Step(Buttons.None);
        }
        Assert.Equal(first, match.Current.Players[0].Pos.X);
        Assert.NotEqual(second, match.Current.Players[1].Pos.X);
    }

    [Fact]
    public void Guest_cooldown_is_their_own()
    {
        LocalMatch match = Match(2);
        while (match.Current!.Phase == MatchPhase.Countdown) match.Step(Buttons.None);
        match.GuestInputs[0] = Buttons.Skill;
        match.Step(Buttons.None);
        Assert.True(match.Cooldown(1) > 0);
        Assert.Equal(0, match.Current.SkillCooldown);
    }

    [Fact]
    public void Allies_share_a_team_and_keep_their_professions()
    {
        PlayerView[] players = [.. Match(8, Teams.Halves(8)).Current!.Players];
        Assert.Equal(["1P", "2P"], players.Take(2).Select(p => p.Name));
        Assert.Equal([Profession.Commoner, Profession.FortuneTeller], players.Take(2).Select(p => p.Profession));
        Assert.Equal(players[0].Team, players[1].Team);
        Assert.Equal(4, players.Count(p => p.Team == players[0].Team));
    }

    [Theory, InlineData(2, 4), InlineData(3, 4), InlineData(4, 4), InlineData(3, 8)]
    public void Rivals_are_split_evenly_with_computers_filling_in(int crew, int total)
    {
        PlayerView[] players = [.. Match(total, Teams.Alternate(total), crew).Current!.Players];
        Assert.NotEqual(players[0].Team, players[1].Team);
        if (crew > 2) Assert.Equal(players[0].Team, players[2].Team);
        Assert.Equal(total / 2, players.Count(p => p.Team == players[0].Team));
    }

    [Theory, InlineData(3), InlineData(4)]
    public void More_people_each_get_their_own_character(int crew)
    {
        LocalMatch match = Match(crew, crew: crew);
        while (match.Current!.Phase == MatchPhase.Countdown) match.Step(Buttons.None);
        Assert.Equal(Enumerable.Range(1, crew).Select(i => $"{i}P"), match.Current.Players.Select(p => p.Name));
        Vec2[] before = [.. match.Current.Players.Select(p => p.Pos)];
        for (int i = 0; i < 10; i++)
        {
            match.GuestInputs[crew - 2] = Buttons.Left;
            match.Step(Buttons.None);
        }
        for (int i = 0; i < crew; i++) Assert.Equal(i == crew - 1, before[i].X != match.Current.Players[i].Pos.X);
    }

    [Fact]
    public void Nobody_at_the_screen_is_told_which_body_is_real()
    {
        var match = new LocalMatch(Maps.All[0], 4, Profession.Commoner, BotLevel.Normal, 7, false, new MatchConfig(), guests: [Profession.Commoner, Profession.Commoner, Profession.ShadowPuppeteer]);
        while (match.Current!.Phase == MatchPhase.Countdown) match.Step(Buttons.None);
        match.GuestInputs[2] = Buttons.Skill;
        match.Step(Buttons.None);
        Assert.False(Assert.Single(match.Current.Decoys).Known);
    }
}
