using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>在本機跑權威模擬的單機對局：玩家 0 是真人，其餘由 Bot 補滿。</summary>
public sealed class LocalMatch : IMatchSource
{
    private static readonly Dictionary<ArenaMap, NavGraph> Navs = [];

    private readonly MatchSim _sim;
    private readonly BotBrain?[] _bots;
    /// <summary>前面幾個玩家是真人。</summary>
    private readonly int _humans;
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
    /// <param name="partner">兩個人用同一台電腦時，2P 的職業；2P 是玩家 1。</param>
    public LocalMatch(ArenaMap map, int playerCount, Profession profession, BotLevel level, ulong seed, bool demo, MatchConfig config, bool teamed = false, Profession? partner = null)
    {
        if (!Navs.TryGetValue(map, out NavGraph? nav))
        {
            nav = new(map);
            // 自己做的場地每次試玩都是新的一張，留著只會越積越多
            if (Maps.All.Contains(map)) Navs[map] = nav;
        }
        _humans = demo ? 0 : partner != null ? 2 : 1;
        string[] real = partner != null ? ["1P", "2P"] : [demo ? BotTrait.Cast[^1].Name : "你"];
        string[] names = [.. real, .. BotTrait.Cast.Take(playerCount - real.Length).Select(c => c.Name)];
        _sim = new(map, names, seed, config,
            // 從玩家的下一個職業開始輪流，各職業的人數才會平均
            [.. Enumerable.Range((int)profession, playerCount).Select((job, i) => i == 1 && partner is { } second ? second : (Profession)(job % Professions.All.Count))],
            // 前半紅隊、後半藍隊，各隊的職業才不會重複
            teamed ? [.. Enumerable.Range(0, playerCount).Select(i => i * 2 < playerCount ? Teams.Red : Teams.Blue)] : null);
        _bots = [.. Enumerable.Range(0, playerCount).Select(i => i < _humans ? null : new BotBrain(i, nav, seed + (ulong)i + 1, level, BotTrait.Of(names[i])))];
        _puppeteer = new(nav, seed ^ 0xDEC0);
        _botShouts = new(seed ^ 0x5348_4F55_5453);
        _inputs = new Buttons[playerCount];
        Current = MatchSnapshot.Capture(_sim, LocalId, _humans == 2 ? 1 : -1);
    }

    public void Say(int line) => Say(LocalId, line);
    public void Say(int player, int line) => _shouts.TrySay(player, line);

    /// <summary>2P 這一步按的鍵，在 <see cref="Step"/> 之前給。</summary>
    public Buttons PartnerInput { private get; set; }
    /// <summary>2P 的技能還要幾個 tick；快照裡只有 1P 的。</summary>
    public int PartnerCooldown => _sim.Players[1].Motion.SkillCooldown;

    public void Step(Buttons local)
    {
        for (int i = 0; i < _inputs.Length; i++) _inputs[i] = _bots[i]?.Think(_sim) ?? (i == LocalId ? local : PartnerInput);
        _puppeteer.Drive(_sim);
        _sim.Step(_inputs);
        if (_botShouts.React(_sim.Events, id => _bots[id] != null) is { } shout) _shouts.Add(shout);
        _shouts.Step();
        Current = MatchSnapshot.Capture(_sim, LocalId, _humans == 2 ? 1 : -1);
    }
}
