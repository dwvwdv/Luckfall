namespace Luckfall.Shared;

/// <summary>「聚寶盆」：場上只有一個。抱著就一直生財，被炸到就掉出來，誰都能搶。</summary>
public sealed class BowlState
{
    public const float Radius = 8f;
    /// <summary>抱著盆跑得慢一點，追的人才追得上。</summary>
    public const byte SpeedPercent = 80;
    public const int Pay = 2;
    public Body Body;
    /// <summary>誰抱著；-1 是在地上。</summary>
    public int HolderId = -1;
    public int PickupDelay;
    /// <summary>在地上躺了多久；太久沒人撿就換個地方出現。</summary>
    public int Idle;
    /// <summary>這個人連續抱了多久，決定下一次什麼時候生財。</summary>
    public int Held;
}
