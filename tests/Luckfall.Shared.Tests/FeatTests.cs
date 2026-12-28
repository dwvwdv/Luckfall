using Luckfall.Shared;

namespace Luckfall.Tests;

public class FeatTests
{
    [Fact]
    public void Every_built_in_arena_has_its_own_feat_that_fits_one_line()
    {
        string[] all = [.. Maps.All.Select(Feat.How)];
        Assert.All(all, how => Assert.InRange(how.Length, 1, 22));
        Assert.Equal(all.Length, all.Distinct().Count());
    }

    [Fact]
    public void Arenas_players_drew_have_none()
    {
        var copy = new ArenaMap("廟埕", Maps.Courtyard.Rows);
        Assert.Equal("", Feat.How(copy));
        Assert.False(new Feat(copy, 0).Step(At(copy, 0, default, default), [Hit(1, 0)]));
    }

    [Theory]
    [InlineData(60, true)]
    [InlineData(120, false)]
    public void Grotto_counts_a_hit_soon_after_the_passage(int wait, bool counts)
    {
        ArenaMap map = Maps.Grotto;
        var feat = new Feat(map, 0);
        float mouth = Mouth(map);
        Vec2 left = new(20, mouth), right = new(map.PixelWidth - 20, mouth), foe = new(400, 200);
        Assert.False(feat.Step(At(map, 0, left, foe), [Hit(1, 0)]));
        for (int t = 1; t < wait; t++) Assert.False(feat.Step(At(map, t, right, foe), []));
        Assert.Equal(counts, feat.Step(At(map, wait, right, foe), [Hit(1, 0)]));
    }

    /// <summary>更夫倒更也是一下子移動很遠，旁邊沒有洞口就不算走過密道。</summary>
    [Fact]
    public void Rewinding_is_not_walking_a_passage()
    {
        ArenaMap map = Maps.Grotto;
        var feat = new Feat(map, 0);
        float mouth = Mouth(map);
        Vec2 from = new(100, mouth), foe = new(400, 200);
        feat.Step(At(map, 0, from, foe), []);
        // 同一層但落在場地中間，以及落在洞口旁但不同層
        Assert.False(feat.Step(At(map, 1, new(500, mouth), foe), [Hit(1, 0)]));
        feat.Step(At(map, 20, new(500, mouth - 100), foe), []);
        Assert.False(feat.Step(At(map, 21, new(20, mouth), foe), [Hit(1, 0)]));
    }

    /// <summary>最左邊那個洞口的地面高度。</summary>
    private static float Mouth(ArenaMap map) => (Enumerable.Range(0, map.Height).First(y => map.PassageAt(0, y) && !map.PassageAt(0, y + 1)) + 1) * ArenaMap.TileSize;

    [Fact]
    public void Hitting_yourself_or_being_hit_does_not_count()
    {
        ArenaMap map = Maps.Cliff;
        var feat = new Feat(map, 0);
        MatchSnapshot high = At(map, 0, new(100, 100), new(100, 400));
        Assert.False(feat.Step(high, [Hit(0, 0), Hit(0, 1)]));
        Assert.True(feat.Step(high, [Hit(1, 0)]));
    }

    [Fact]
    public void Leitai_needs_three_hits_within_five_seconds()
    {
        var feat = new Feat(Maps.Leitai, 0);
        bool On(int tick) => feat.Step(At(Maps.Leitai, tick, new(100, 100), new(200, 100)), [Hit(1, 0)]);
        Assert.False(On(0));
        Assert.False(On(100));
        Assert.False(On(160));
        Assert.True(On(200));
    }

    /// <summary>一顆爆竹先後炸到兩個人是同一次；過一會再炸到才算下一次。</summary>
    [Fact]
    public void Times_count_separate_feats()
    {
        var feat = new Feat(Maps.Cliff, 0);
        bool On(int tick) => feat.Step(At(Maps.Cliff, tick, new(100, 100), new(100, 400)), [Hit(1, 0)]);
        Assert.True(On(0));
        Assert.False(On(3));
        Assert.Equal(1, feat.Times);
        Assert.True(On(30));
        Assert.Equal(2, feat.Times);
    }

    [Fact]
    public void Leitai_starts_counting_again_after_each_feat()
    {
        var feat = new Feat(Maps.Leitai, 0);
        for (int i = 0; i < 6; i++) feat.Step(At(Maps.Leitai, i * 20, new(100, 100), new(200, 100)), [Hit(1, 0)]);
        Assert.Equal(2, feat.Times);
    }

    [Fact]
    public void Every_feat_can_be_mastered() => Assert.All(Maps.All, m => Assert.InRange(Feat.Mastery(m), 2, 5));

    private static GameEvent Hit(int foe, int by) => new(EventKind.PlayerHit, default, foe, by);

    private static MatchSnapshot At(ArenaMap map, int tick, Vec2 me, Vec2 foe)
    {
        MatchSnapshot s = MatchSnapshot.Capture(new(map, ["我", "他"], 1), 0);
        return new()
        {
            Tick = tick, Phase = MatchPhase.Playing, CountdownLeft = 0, TicksLeft = 100, PendingNatural = null, Orbs = [], Zones = [], Bags = [], Decoys = [], Traps = [], Works = [], Bombs = [], Fallen = 0, SkillCooldown = 0,
            Players = [s.Players[0] with { Pos = me, OnGround = true }, s.Players[1] with { Pos = foe, OnGround = true }],
        };
    }
}
