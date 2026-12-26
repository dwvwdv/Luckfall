namespace Luckfall.Shared;

/// <summary>皮影師的分身：照玩家的規則移動，撿到的氣運算本尊的，但不放爆竹也撿不到福袋，被炸到就散。</summary>
public sealed class DecoyState
{
    public required int Id { get; init; }
    /// <summary>分身的身體。編號、隊伍與職業都和本尊相同，不在 <see cref="MatchSim.Players"/> 裡。</summary>
    public required PlayerState Body { get; init; }
    public int OwnerId => Body.Id;
    public int TicksLeft;
    /// <summary>這一 tick 要按的鍵，由 <see cref="Puppeteer"/> 填；沒人填就站在原地。</summary>
    public Buttons Input;
    /// <summary>對手的快照裡，這個位子實際上放的是誰，見 <see cref="PlayerState.Shown"/>。</summary>
    public PlayerState Shown = null!;
}
