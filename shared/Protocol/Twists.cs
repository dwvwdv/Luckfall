namespace Luckfall.Shared;

/// <summary>一局的特別玩法。順序即網路上的編號。</summary>
public enum Twist : byte { None, Bags, Bombs, Both, Fireworks, Lots, Rotate, Night, Bowl }

/// <summary>選了 <see cref="Twist.Rotate"/> 時，每一局實際打哪一種：全部輪過一遍才重複，而且不會連兩局一樣。</summary>
public sealed class TwistOrder(DetRandom rng)
{
    private readonly List<Twist> _left = [];
    private Twist _last;

    /// <param name="chosen">房間或單機頁選的玩法；不是輪流的話就是它。</param>
    public Twist Next(Twist chosen)
    {
        if (chosen != Twist.Rotate) return chosen;
        if (_left.Count == 0) _left.AddRange(Enum.GetValues<Twist>().Where(t => t is not (Twist.None or Twist.Rotate)));
        Twist[] fresh = [.. _left.Where(t => t != _last)];
        _left.Remove(_last = fresh[rng.Range(0, fresh.Length - 1)]);
        return _last;
    }
}

/// <summary>特別玩法改了哪些數值。只動原型暫定的，設計文件定案的都不動。</summary>
public static class Twists
{
    /// <summary>名稱與說明，順序同 <see cref="Twist"/>。</summary>
    public static readonly IReadOnlyList<(string Name, string How)> All =
    [
        ("一般", ""),
        ("福袋滿天", "福袋一個接一個掉"),
        ("爆竹滿手", "場上能多放兩顆，放得也更快"),
        ("天翻地覆", "福袋滿天，爆竹也滿手"),
        ("花炮大會", "人人手上都有特殊爆竹，用掉一會兒又有"),
        ("抽籤上陣", "職業用抽的，自己選的不算"),
        ("每局不同", "每一局換一種特別玩法"),
        ("夜黑風高", "只看得見身邊的人和戴皇冠的榜首"),
        ("聚寶盆", "抱著聚寶盆就一直生財，被炸到會掉"),
    ];

    /// <summary>這個玩法看得見多遠的人，0 是沒有限制。</summary>
    public static float Sight(this Twist twist) => twist.Apply(new()).Sight;

    public static MatchConfig Apply(this Twist twist, MatchConfig rules)
    {
        if (twist is Twist.Bags or Twist.Both) rules = rules with { BagTicksPerPlayer = 24 * MatchConfig.TickRate, BagFirstDelayTicks = 3 * MatchConfig.TickRate, MaxBags = 8 };
        if (twist is Twist.Bombs or Twist.Both) rules = rules with { MaxActiveBombs = 4, BombCooldownTicks = 6 };
        // 人人手上都有，就不必再掉福袋；被炸掉出來的仍然撿得到
        if (twist == Twist.Fireworks) rules = rules with { TrickRefillTicks = 3 * MatchConfig.TickRate, BagTicksPerPlayer = 0 };
        if (twist == Twist.Lots) rules = rules with { DrawLots = true };
        if (twist == Twist.Night) rules = rules with { Sight = 140 };
        if (twist == Twist.Bowl) rules = rules with { BowlPayTicks = 30 };
        return rules;
    }
}
