namespace Luckfall.Shared;

/// <param name="Line"><see cref="Shouts.Lines"/> 的編號。</param>
public readonly record struct Shout(int PlayerId, int Line);

/// <summary>對局中的固定喊話。只傳編號、不能打字，所以不需要審查內容。</summary>
public static class Shouts
{
    /// <summary>順序是封包與設定檔裡的編號，新的只能往後加。前四句是按鍵 1 到 4 的預設。每句最多四個字，手機的按鈕才放得下。</summary>
    public static readonly IReadOnlyList<string> Lines =
    [
        "恭喜發財", "還我氣運", "好險", "多謝",
        "來抓我啊", "別跑", "一起上", "快撤",
        "漂亮", "抱歉", "等等我", "救命啊",
        "哈哈哈", "不會吧", "饒了我吧", "再來一局",
    ];
    /// <summary>每句用前四句裡哪一句的聲音。</summary>
    private static readonly int[] Voices = [0, 1, 2, 3, 2, 1, 0, 2, 0, 3, 3, 1, 0, 1, 3, 0];
    public const int GoodFortune = 0, GiveItBack = 1, CloseCall = 2, Thanks = 3, CatchMe = 4, DontRun = 5, Haha = 12, NoWay = 13, SpareMe = 14;

    /// <summary>每個人能放在按鍵上的句數。</summary>
    public const int Slots = 4;

    public static int Voice(int line) => Voices[line];

    /// <summary>讀設定檔用：剛好四句、不重複、都存在才算數，否則用預設。</summary>
    public static int[] Pick(IReadOnlyList<int> lines) =>
        lines.Count == Slots && lines.Distinct().Count() == Slots && lines.All(l => l >= 0 && l < Lines.Count) ? [.. lines] : [.. Enumerable.Range(0, Slots)];

    /// <summary>把一句放到指定位置；已經在別的位置時兩格對調，四句才不會重複。</summary>
    public static int[] Put(IReadOnlyList<int> picked, int slot, int line)
    {
        int[] next = [.. picked];
        int was = Array.IndexOf(next, line);
        if (was >= 0) next[was] = next[slot];
        next[slot] = line;
        return next;
    }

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
    /// <summary>一次掉這麼多氣運算慘。</summary>
    private const int Heavy = 40;
    private static readonly int[] Robbed = [Shouts.GiveItBack, Shouts.GiveItBack, Shouts.DontRun], Ruined = [Shouts.NoWay, Shouts.SpareMe, Shouts.GiveItBack],
        Scored = [Shouts.Thanks, Shouts.GoodFortune, Shouts.CatchMe], Swept = [Shouts.Haha, Shouts.GoodFortune], Saved = [Shouts.CloseCall, Shouts.CloseCall, Shouts.CatchMe];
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
            int[] fitting = e.Kind == EventKind.Warded ? Saved
                : victim ? e.Amount >= Heavy ? Ruined : Robbed
                : events.Count(o => o.Kind == EventKind.PlayerHit && o.OtherId == id && o.PlayerId != id) > 1 ? Swept : Scored;
            return new(id, fitting[Math.Min((int)(_rng.NextFloat() * fitting.Length), fitting.Length - 1)]);
        }
        return null;
    }
}
