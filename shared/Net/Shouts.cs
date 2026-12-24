namespace Luckfall.Shared;

/// <param name="Line"><see cref="Shouts.Lines"/> 的編號。</param>
public readonly record struct Shout(int PlayerId, int Line);

/// <summary>對局中的固定喊話。只傳編號、不能打字，所以不需要審查內容。</summary>
public static class Shouts
{
    /// <summary>順序就是按鍵 1 到 4，也是封包裡的編號。</summary>
    public static readonly IReadOnlyList<string> Lines = ["恭喜發財", "還我氣運", "好險", "多謝"];
    public const int GoodFortune = 0, GiveItBack = 1, CloseCall = 2, Thanks = 3;

    /// <summary>自己連續喊話的最短間隔。</summary>
    public const int GapTicks = 45;
    /// <summary>伺服器的最短間隔。比客戶端短一點，網路抖動才不會吃掉正常的喊話。</summary>
    public const int HostGapTicks = 40;
}

/// <summary>一局裡收到的喊話，每 tick 交給畫面一次。自己的不等伺服器，下一個 tick 就出現。</summary>
public sealed class ShoutBox
{
    private readonly List<Shout> _waiting = [], _current = [];
    private int _ticks, _readyAt;

    public IReadOnlyList<Shout> Current => _current;

    /// <returns>false 表示離上一句太近，沒有喊出去。</returns>
    public bool TrySay(int playerId, int line)
    {
        if (_ticks < _readyAt) return false;
        _readyAt = _ticks + Shouts.GapTicks;
        Add(new(playerId, line));
        return true;
    }

    public void Add(Shout shout) => _waiting.Add(shout);

    public void Step()
    {
        _ticks++;
        _current.Clear();
        _current.AddRange(_waiting);
        _waiting.Clear();
    }
}

/// <summary>電腦偶爾喊一句。用自己的亂數，也不讀寫模擬，所以不影響對局結果。</summary>
public sealed class BotShouts(ulong seed)
{
    private const float Chance = .12f;
    /// <summary>所有電腦共用的間隔，免得混戰時此起彼落。</summary>
    private const int QuietTicks = 8 * MatchConfig.TickRate;
    private readonly DetRandom _rng = new(seed);
    private int _quiet;

    /// <summary>每 tick 呼叫一次。</summary>
    public Shout? React(IReadOnlyList<GameEvent> events, Func<int, bool> isBot)
    {
        if (_quiet > 0) { _quiet--; return null; }
        foreach (GameEvent e in events)
        {
            if (e.Kind is not (EventKind.PlayerHit or EventKind.Warded) || e.PlayerId == e.OtherId || _rng.NextFloat() >= Chance) continue;
            bool victim = e.Kind == EventKind.Warded || _rng.NextFloat() < .5f;
            int id = victim ? e.PlayerId : e.OtherId;
            if (id < 0 || !isBot(id)) continue;
            _quiet = QuietTicks;
            return new(id, e.Kind == EventKind.Warded ? Shouts.CloseCall : victim ? Shouts.GiveItBack
                : _rng.NextFloat() < .5f ? Shouts.Thanks : Shouts.GoodFortune);
        }
        return null;
    }
}
