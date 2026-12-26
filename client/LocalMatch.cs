using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>在本機跑權威模擬的單機對局：玩家 0 是真人，其餘由 Bot 補滿。</summary>
public sealed class LocalMatch : IMatchSource
{
    private static readonly Dictionary<ArenaMap, NavGraph> Navs = [];

    private readonly MatchSim _sim;
    private readonly BotBrain?[] _bots;
    private readonly Puppeteer _puppeteer;
    private readonly Buttons[] _inputs;
    private readonly ShoutBox _shouts = new();
    private readonly BotShouts _botShouts;

    public int LocalId => 0;
    public ArenaMap Map => _sim.Map;
    public MatchSnapshot? Current { get; private set; }
    public IReadOnlyList<GameEvent> Events => _sim.Events;
    public IReadOnlyList<Shout> Said => _shouts.Current;

    /// <param name="demo">展示模式：玩家 0 也交給 Bot。</param>
    public LocalMatch(ArenaMap map, int playerCount, Profession profession, BotLevel level, ulong seed, bool demo, MatchConfig config, bool teamed = false)
    {
        if (!Navs.TryGetValue(map, out NavGraph? nav))
        {
            nav = new(map);
            // 自己做的場地每次試玩都是新的一張，留著只會越積越多
            if (Maps.All.Contains(map)) Navs[map] = nav;
        }
        string[] names = [demo ? BotTrait.Cast[^1].Name : "你", .. BotTrait.Cast.Take(playerCount - 1).Select(c => c.Name)];
        _sim = new(map, names, seed, config,
            // 從玩家的下一個職業開始輪流，各職業的人數才會平均
            [.. Enumerable.Range((int)profession, playerCount).Select(i => (Profession)(i % Professions.All.Count))],
            // 前半紅隊、後半藍隊，各隊的職業才不會重複
            teamed ? [.. Enumerable.Range(0, playerCount).Select(i => i * 2 < playerCount ? Teams.Red : Teams.Blue)] : null);
        _bots = [.. Enumerable.Range(0, playerCount).Select(i => i == 0 && !demo ? null : new BotBrain(i, nav, seed + (ulong)i + 1, level, BotTrait.Of(names[i])))];
        _puppeteer = new(nav, seed ^ 0xDEC0);
        _botShouts = new(seed ^ 0x5348_4F55_5453);
        _inputs = new Buttons[playerCount];
        Current = MatchSnapshot.Capture(_sim, LocalId);
    }

    public void Say(int line) => _shouts.TrySay(LocalId, line);

    public void Step(Buttons local)
    {
        for (int i = 0; i < _inputs.Length; i++) _inputs[i] = _bots[i]?.Think(_sim) ?? local;
        _puppeteer.Drive(_sim);
        _sim.Step(_inputs);
        if (_botShouts.React(_sim.Events, id => _bots[id] != null) is { } shout) _shouts.Add(shout);
        _shouts.Step();
        Current = MatchSnapshot.Capture(_sim, LocalId);
    }
}
