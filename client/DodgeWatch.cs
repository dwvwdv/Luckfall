using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>看自己是不是在爆竹炸開前的一瞬間才跑出範圍。只從前後快照判斷，不影響規則。</summary>
public sealed class DodgeWatch(MatchConfig rules)
{
    /// <summary>炸開前這麼多個 tick 內還在範圍裡才算驚險。</summary>
    private const int Close = 9;
    /// <summary>混戰時爆竹一顆接一顆，隔這麼久才再說一次。</summary>
    private const int Every = 4 * MatchConfig.TickRate;
    private readonly Dictionary<int, (int Tick, Vec2 Pos)> _inside = [];
    private int _quietUntil;

    /// <summary>這局說過幾次「閃過」。</summary>
    public int Count { get; private set; }

    /// <summary>這一格剛閃過別人的爆竹。</summary>
    /// <param name="ground">這一刻的地形，木匠立的牆也擋爆炸。</param>
    public bool Advance(ArenaMap ground, MatchSnapshot now, IReadOnlyList<GameEvent> events, int id)
    {
        PlayerView me = now.Players[id];
        bool dodged = false;
        foreach (GameEvent e in events)
        {
            // 自己或隊友的爆竹剛好在旁邊炸開，不是躲的那顆；等的那顆可能下一格才炸
            if (e.Kind != EventKind.Exploded || Friendly(now, me, e.PlayerId, id)) continue;
            // 連線時爆竹從快照消失和爆炸的消息會差幾格到，所以只比位置，不管爆竹還在不在
            foreach (var seen in _inside.Values)
                if (seen.Pos.DistanceTo(e.Pos) < 30 && now.Tick - seen.Tick <= Close && !MatchSim.BlastReaches(ground, e.Pos, me.Pos, rules.Blast((Trick)e.Amount), now.Fallen)) dodged = true;
        }
        // 同時被別顆炸到就不算；無敵或有護身時本來就炸不到
        if (me.Stunned || me.Protected || me.Warded || events.Any(e => e.Kind == EventKind.PlayerHit && e.PlayerId == id)) dodged = false;

        foreach (int gone in _inside.Where(k => now.Tick - k.Value.Tick > Close).Select(k => k.Key).ToArray()) _inside.Remove(gone);
        foreach (BombView b in now.Bombs)
        {
            // 跑離自己放的爆竹是家常便飯；隊友的與沖天炮不是等著爆的
            if (Friendly(now, me, b.OwnerId, id) || b.Trick == Trick.Rocket) continue;
            if (b.Fuse <= Close && MatchSim.BlastReaches(ground, b.Pos, me.Pos, rules.Blast(b.Trick), now.Fallen)) _inside[b.Id] = (now.Tick, b.Pos);
            else if (_inside.TryGetValue(b.Id, out var was)) _inside[b.Id] = (was.Tick, b.Pos);
        }
        if (!dodged || now.Tick < _quietUntil) return false;
        _quietUntil = now.Tick + Every;
        Count++;
        return true;
    }

    private static bool Friendly(MatchSnapshot now, PlayerView me, int owner, int id) =>
        owner == id || owner >= 0 && owner < now.Players.Length && me.Team != Teams.None && now.Players[owner].Team == me.Team;
}
