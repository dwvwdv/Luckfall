namespace Luckfall.Shared;

/// <summary>讓電腦在一張場地上對打，拍下有人使出絕活（<see cref="Feat"/>）的那幾秒，給想學的人看。</summary>
public static class FeatFilm
{
    /// <summary>從使出前多久拍到之後多久。</summary>
    public const int Before = 100, After = 40;
    /// <summary>先讓兩個人單挑，畫面上只有看得懂的那幾顆爆竹；打了這麼多局都碰不到，就換四個人（擂台要連炸三次，單挑很難）。</summary>
    private const int Duels = 120;
    /// <summary>使出前這麼久起，人離炸中的地方不能超過這麼遠（像素），鏡頭才拍得到。</summary>
    private const int Close = 45, Wide = 240, Tall = 120;
    /// <summary>一局只看前面這麼久，沒有就換一局。</summary>
    private const int GameTicks = 60 * MatchConfig.TickRate;

    /// <summary>
    /// 一局接一局打到有人使出來為止；一局只要幾毫秒，多數場地不到半秒就有，最久的龍宮與擂台約一秒。
    /// 不是內建的場地沒有絕活，回傳 null。
    /// </summary>
    public static Highlight? Shoot(ArenaMap map, ulong seed, CancellationToken stop = default)
    {
        if (Feat.How(map) == "") return null;
        var nav = new NavGraph(map);
        for (int game = 0; ; game++)
            if (Play(map, nav, game < Duels ? 2 : 4, seed + (ulong)game, stop) is { } film) return film;
    }

    private static Highlight? Play(ArenaMap map, NavGraph nav, int players, ulong seed, CancellationToken stop)
    {
        string[] names = [.. BotTrait.Cast.Take(players).Select(c => c.Name)];
        var sim = new MatchSim(map, names, seed, new(), [.. Enumerable.Range(0, players).Select(i => (Profession)((seed + (ulong)i) % 4))]);
        BotBrain[] bots = [.. Enumerable.Range(0, players).Select(i => new BotBrain(i, nav, seed * 31 + (ulong)i, BotLevel.Hard, BotTrait.Of(names[i])))];
        Feat[] feats = [.. Enumerable.Range(0, players).Select(i => new Feat(map, i))];
        var film = new List<Highlight.Frame>();
        var inputs = new Buttons[players];
        int star = -1, left = 0;
        for (int t = 0; t < GameTicks || star >= 0; t++)
        {
            stop.ThrowIfCancellationRequested();
            for (int i = 0; i < players; i++) inputs[i] = bots[i].Think(sim);
            sim.Step(inputs);
            var now = MatchSnapshot.Capture(sim, 0);
            // 倒數時大家都站著不動，不必拍
            if (now.Phase == MatchPhase.Playing) film.Add(new(now, [.. sim.Events]));
            if (star >= 0)
            {
                if (--left > 0) continue;
                // 之後可能又炸到別人，鏡頭要對準使出絕活的那一下
                return new(film, star, Blast(film.Take(Before), star));
            }
            if (film.Count > Before) film.RemoveAt(0);
            for (int i = 0; i < players; i++)
                if (feats[i].Step(now, sim.Events) && star < 0 && film.Count == Before && Clear(map, film, i)) (star, left) = (i, After);
        }
        return null;
    }

    /// <summary>只看片段就看得懂：該做的步驟都拍到了（擂台要連炸三次，太分散就拍不全），沒有被炸暈，也一直在鏡頭裡。</summary>
    private static bool Clear(ArenaMap map, List<Highlight.Frame> film, int player)
    {
        var feat = new Feat(map, player);
        bool done = false;
        foreach (var (state, events) in film)
        {
            if (state.Players[player].Stunned) return false;
            done = feat.Step(state, events);
        }
        if (!done) return false;
        Vec2 at = Blast(film, player);
        return film.Skip(Before - Close).Select(f => f.State.Players[player].Pos).All(p => MathF.Abs(p.X - at.X) <= Wide && MathF.Abs(p.Y - at.Y) <= Tall);
    }

    /// <summary>這個人最後一次炸中對手的地方。</summary>
    private static Vec2 Blast(IEnumerable<Highlight.Frame> film, int by) =>
        film.SelectMany(f => f.Events).Last(e => e.Kind == EventKind.PlayerHit && e.OtherId == by && e.PlayerId != by).Pos;
}
