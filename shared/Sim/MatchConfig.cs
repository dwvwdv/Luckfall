namespace Luckfall.Shared;

/// <summary>
/// 所有可調整的對局數值。標「定案」者來自設計基準文件，不可自行更動；
/// 其餘是原型暫定值，理由寫在 docs/01_core_rules.md。
/// </summary>
public sealed record MatchConfig
{
    public const int TickRate = 30;
    public const float Dt = 1f / TickRate;

    // 定案。單局時間的預設值，玩家可以改
    public int MatchTicks { get; init; } = 5 * 60 * TickRate;
    public int DropPercent { get; init; } = 30;
    public int NaturalLuckMin { get; init; } = 10;
    public int NaturalLuckMax { get; init; } = 15;

    // 暫定：間隔下限 30 秒，保證任何 60 秒內最多 2 次（定案上限）
    public int NaturalIntervalMinTicks { get; init; } = 30 * TickRate;
    public int NaturalIntervalMaxTicks { get; init; } = 45 * TickRate;
    public int NaturalFirstDelayTicks { get; init; } = 8 * TickRate;
    public int NaturalWarningTicks { get; init; } = 3 * TickRate;

    // 暫定
    public int CountdownTicks { get; init; } = 3 * TickRate;
    public int StartingLuck { get; init; } = 100;
    public int StunTicks { get; init; } = 27;
    public int ProtectTicks { get; init; } = 24;
    public int MaxActiveBombs { get; init; } = 2;
    public int BombCooldownTicks { get; init; } = 12;
    /// <summary>冷卻、數量或僵直還差這麼多 tick 就按了，等可以放時照樣放；和跳躍的寬容相同。</summary>
    public int BombBufferTicks { get; init; } = 4;
    public int BombFuseTicks { get; init; } = 48;
    public int ChainFuseTicks { get; init; } = 3;
    public float BlastRadius { get; init; } = 50f;
    public float KnockbackSpeed { get; init; } = 210f;
    public int MaxDropOrbs { get; init; } = 10;
    public int DropPickupDelayTicks { get; init; } = 12;
    public int DropLifeTicks { get; init; } = 30 * TickRate;
    public int NaturalLifeTicks { get; init; } = 60 * TickRate;
    /// <summary>平均每人多久分到一個福袋；人越多就掉得越密。0 為不掉。</summary>
    public int BagTicksPerPlayer { get; init; } = 90 * TickRate;
    public int BagFirstDelayTicks { get; init; } = 15 * TickRate;
    public int BagLifeTicks { get; init; } = 25 * TickRate;
    public int MaxBags { get; init; } = 3;
    /// <summary>特殊爆竹用掉或被炸掉多久後，手上自己多一個；0 為不會。</summary>
    public int TrickRefillTicks { get; init; }
    /// <summary>每個人的職業都用抽的，見 <see cref="Professions.Cast"/>。</summary>
    public bool DrawLots { get; init; }
    /// <summary>對局中看得見多遠的人（像素），見 <see cref="Night"/>；0 是沒有限制。</summary>
    public float Sight { get; init; }
    /// <summary>抱著聚寶盆每過這麼久多 <see cref="BowlState.Pay"/> 氣運，見 <see cref="BowlState"/>；0 是場上沒有聚寶盆。</summary>
    public int BowlPayTicks { get; init; }
    public int BowlFirstDelayTicks { get; init; } = 3 * TickRate;
    /// <summary>掉在地上這麼久沒人撿，就換個地方。</summary>
    public int BowlIdleTicks { get; init; } = 15 * TickRate;
    /// <summary>屏風倒下多久後自己立回來。</summary>
    public int ScreenDownTicks { get; init; } = 10 * TickRate;
    public float PickupRadius { get; init; } = 14f;
}
