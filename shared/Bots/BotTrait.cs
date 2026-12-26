namespace Luckfall.Shared;

/// <summary>電腦的個性：只改變想去哪裡、多常出手，不影響反應快慢與失誤，那些由 <see cref="BotTuning"/> 決定。</summary>
/// <param name="Chase">追人的意願。</param>
/// <param name="Greed">撿氣運的意願。</param>
/// <param name="Bags">撿福袋的意願。</param>
/// <param name="Crowd">多不想去人多的地方。</param>
/// <param name="Climb">有錢時多想待在高處。</param>
/// <param name="Pause">兩次出手的間隔。</param>
public sealed record BotTrait(string Name, float Chase = 1, float Greed = 1, float Bags = 1, float Crowd = 1, float Climb = 1, float Pause = 1)
{
    public static readonly BotTrait Plain = new("平常"),
        Brawler = new("好鬥", Chase: 2.2f, Greed: .9f, Crowd: .6f, Pause: .8f),
        Miser = new("貪財", Chase: .6f, Greed: 1.6f, Climb: 1.3f, Pause: 1.1f),
        Wary = new("謹慎", Chase: .7f, Crowd: 2.2f, Climb: 1.8f, Pause: 1.2f),
        Reveler = new("愛湊熱鬧", Bags: 3, Crowd: .2f, Climb: .7f),
        // 皮影師的分身：多去找人、氣運順路才撿，本尊才不會坐著收錢；撿不到福袋，跑去踩在上面會露餡
        Shadow = new("分身", Greed: .2f, Bags: 0);

    public static readonly IReadOnlyList<BotTrait> All = [Brawler, Miser, Wary, Reveler];

    /// <summary>電腦的名字，每個人的個性固定，玩久了認得出來。</summary>
    public static readonly IReadOnlyList<(string Name, BotTrait Trait)> Cast =
    [
        ("阿福", Reveler), ("錢半仙", Miser), ("柳三娘", Wary), ("鐵算盤", Miser), ("小滿", Reveler), ("黑貓", Brawler), ("老茶", Wary), ("雲遊客", Brawler),
    ];

    /// <summary>真人的座位由電腦代打時是 <see cref="Plain"/>。</summary>
    public static BotTrait Of(string name) => Cast.FirstOrDefault(c => c.Name == name).Trait ?? Plain;
}
