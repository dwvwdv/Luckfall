using Luckfall.Shared;

namespace Luckfall.Tests;

public class FeatFilmTests
{
    [Fact]
    public void Every_built_in_arena_can_show_its_feat() => Parallel.ForEach(Maps.All, map =>
    {
        Highlight film = FeatFilm.Shoot(map, 1)!;
        Assert.Equal(FeatFilm.Before + FeatFilm.After, film.Clip.Count);
        // 重看一次片段，使出來的真的是那一位，也真的是在那一刻
        var feat = new Feat(map, film.PlayerId);
        bool[] did = [.. film.Clip.Select(f => feat.Step(f.State, f.Events))];
        Assert.True(did[FeatFilm.Before - 1], map.Name);
    });

    [Fact]
    public void Arenas_players_drew_have_nothing_to_show() => Assert.Null(FeatFilm.Shoot(new ArenaMap("廟埕", Maps.Courtyard.Rows), 1));

    [Fact]
    public void Leaving_the_page_stops_the_search()
    {
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.Throws<OperationCanceledException>(() => FeatFilm.Shoot(Maps.DragonPalace, 1, stop.Token));
    }
}
