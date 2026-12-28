namespace Luckfall.Shared;

/// <summary>一局的特別玩法。順序即網路上的編號。</summary>
public enum Twist : byte { None, Bags, Bombs, Both, Fireworks, Lots }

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
    ];

    public static MatchConfig Apply(this Twist twist, MatchConfig rules)
    {
        if (twist is Twist.Bags or Twist.Both) rules = rules with { BagTicksPerPlayer = 24 * MatchConfig.TickRate, BagFirstDelayTicks = 3 * MatchConfig.TickRate, MaxBags = 8 };
        if (twist is Twist.Bombs or Twist.Both) rules = rules with { MaxActiveBombs = 4, BombCooldownTicks = 6 };
        // 人人手上都有，就不必再掉福袋；被炸掉出來的仍然撿得到
        if (twist == Twist.Fireworks) rules = rules with { TrickRefillTicks = 3 * MatchConfig.TickRate, BagTicksPerPlayer = 0 };
        if (twist == Twist.Lots) rules = rules with { DrawLots = true };
        return rules;
    }
}
