using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>畫面讀取對局的唯一介面，單機與連線共用。</summary>
public interface IMatchSource
{
    ArenaMap Map { get; }
    int LocalId { get; }
    /// <summary>尚未收到任何狀態時為 null。</summary>
    MatchSnapshot? Current { get; }
    IReadOnlyList<GameEvent> Events { get; }
    /// <summary>這一步新出現的喊話。</summary>
    IReadOnlyList<Shout> Said { get; }
    /// <summary>喊一句，太快的會被忽略。</summary>
    void Say(int line);
    /// <summary>以固定 30Hz 前進一步。</summary>
    void Step(Buttons local);
}
