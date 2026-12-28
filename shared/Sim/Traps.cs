namespace Luckfall.Shared;

/// <summary>蠱師埋的毒菇。過一會兒才長好，長好後對手要走近才看得到。</summary>
public sealed class TrapState
{
    public const float Radius = 5f;
    /// <summary>身體離菇多近就算踩到。</summary>
    public const float Touch = 9f;
    public required int Id { get; init; }
    public required int OwnerId { get; init; }
    public Body Body;
    /// <summary>還要多久才長好；長好前踩了沒事，誰都看得到。</summary>
    public int Growing;
    public int Life;
    public bool Armed => Growing == 0;
}
