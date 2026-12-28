namespace Luckfall.Shared;

/// <summary>一局的特別玩法，前三種可以疊在一起。順序即網路上的編號。</summary>
[Flags]
public enum Twist : byte { None, Bags, Bombs, Both, Fireworks }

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
    ];

    public static MatchConfig Apply(this Twist twist, MatchConfig rules)
    {
        if (twist.HasFlag(Twist.Bags)) rules = rules with { BagTicksPerPlayer = 24 * MatchConfig.TickRate, BagFirstDelayTicks = 3 * MatchConfig.TickRate, MaxBags = 8 };
        if (twist.HasFlag(Twist.Bombs)) rules = rules with { MaxActiveBombs = 4, BombCooldownTicks = 6 };
        // 人人手上都有，就不必再掉福袋；被炸掉出來的仍然撿得到
        if (twist.HasFlag(Twist.Fireworks)) rules = rules with { TrickRefillTicks = 3 * MatchConfig.TickRate, BagTicksPerPlayer = 0 };
        return rules;
    }
}
