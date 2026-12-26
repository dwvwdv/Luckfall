using Luckfall.Client;
using Luckfall.Shared;

namespace Luckfall.Tests;

/// <summary>兩個人用同一台電腦的單機對局。</summary>
public class CouchTests
{
    private static LocalMatch Match(int players, bool teamed = false) =>
        new(Maps.All[0], players, Profession.Commoner, BotLevel.Normal, 7, false, new MatchConfig(), teamed, Profession.FortuneTeller);

    [Fact]
    public void Each_person_moves_only_their_own_character()
    {
        LocalMatch match = Match(2);
        while (match.Current!.Phase == MatchPhase.Countdown) match.Step(Buttons.None);
        float first = match.Current.Players[0].Pos.X, second = match.Current.Players[1].Pos.X;
        for (int i = 0; i < 10; i++)
        {
            match.PartnerInput = Buttons.Right;
            match.Step(Buttons.None);
        }
        Assert.Equal(first, match.Current.Players[0].Pos.X);
        Assert.NotEqual(second, match.Current.Players[1].Pos.X);
    }

    [Fact]
    public void Partner_cooldown_is_their_own()
    {
        LocalMatch match = Match(2);
        while (match.Current!.Phase == MatchPhase.Countdown) match.Step(Buttons.None);
        match.PartnerInput = Buttons.Skill;
        match.Step(Buttons.None);
        Assert.True(match.PartnerCooldown > 0);
        Assert.Equal(0, match.Current.SkillCooldown);
    }

    [Fact]
    public void Allies_share_a_team_and_keep_their_professions()
    {
        PlayerView[] players = [.. Match(8, teamed: true).Current!.Players];
        Assert.Equal(["1P", "2P"], players.Take(2).Select(p => p.Name));
        Assert.Equal([Profession.Commoner, Profession.FortuneTeller], players.Take(2).Select(p => p.Profession));
        Assert.Equal(players[0].Team, players[1].Team);
        Assert.Equal(4, players.Count(p => p.Team == players[0].Team));
    }
}
