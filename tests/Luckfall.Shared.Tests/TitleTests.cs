using Luckfall.Shared;

namespace Luckfall.Tests;

public class TitleTests
{
    private static string[] Award(params (int Luck, int Landed, int Taken, int Collected)[] rows) => Titles.Award([.. rows.Select((r, i) =>
        new PlayerView(i, $"{i}", default, default, 1, true, false, false, false, false, Profession.Commoner, r.Luck, r.Landed, r.Taken, r.Collected, Trick.None))]);

    [Fact]
    public void Each_feat_goes_to_the_one_who_did_it() =>
        Assert.Equal([Titles.Bomber, Titles.Unlucky, Titles.Collector, Titles.Tourist, Titles.Lucky],
            Award((150, 9, 3, 40), (60, 5, 8, 50), (130, 4, 4, 90), (80, 1, 3, 20), (90, 4, 1, 20)));

    [Fact]
    public void Winning_quietly_beats_other_titles() =>
        Assert.Equal([Titles.Peaceful, Titles.Lucky, "", Titles.Unlucky],
            Award((200, 1, 2, 100), (120, 5, 0, 30), (90, 5, 3, 20), (40, 1, 7, 10)));

    [Fact]
    public void Collecting_most_but_keeping_little_is_a_passing_fortune() =>
        Assert.Equal(Titles.Passing, Award((150, 5, 3, 10), (140, 5, 3, 20), (50, 2, 3, 90), (45, 2, 3, 30))[2]);

    [Fact]
    public void Ties_and_quiet_matches_get_nothing()
    {
        Assert.Equal(["", "", "", ""], Award((100, 0, 0, 0), (100, 0, 0, 0), (100, 0, 0, 0), (100, 0, 0, 0)));
        Assert.Equal(["", ""], Award((100, 6, 6, 20), (100, 6, 6, 20)));
        Assert.Equal([""], Award((100, 0, 0, 0)));
    }
}
