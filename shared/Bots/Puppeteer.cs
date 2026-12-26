namespace Luckfall.Shared;

/// <summary>替場上每個分身按鍵。用的是電腦玩家的走位：會追人、撿氣運、躲爆竹，看起來才像真人。</summary>
public sealed class Puppeteer(NavGraph nav, ulong seed)
{
    private readonly Dictionary<int, BotBrain> _minds = [];

    /// <summary>每個 tick 在 <see cref="MatchSim.Step"/> 之前呼叫。</summary>
    public void Drive(MatchSim sim)
    {
        if (sim.Decoys.Count == 0) { _minds.Clear(); return; }
        foreach (DecoyState d in sim.Decoys)
        {
            if (!_minds.TryGetValue(d.Id, out BotBrain? mind)) _minds[d.Id] = mind = new(d.OwnerId, nav, seed + (ulong)d.Id, trait: BotTrait.Shadow, puppet: d.Body);
            d.Input = mind.Think(sim);
        }
    }
}
