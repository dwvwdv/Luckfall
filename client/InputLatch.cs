using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>把每一幀讀到的按鍵整理成每個 tick 一份，快速點按才不會漏掉。</summary>
/// <param name="pilot">省略就是只有一個人玩。</param>
public sealed class InputLatch(IPilot? pilot = null)
{
    private readonly IPilot _pilot = pilot ?? new SolePilot();
    /// <summary>和旁邊的人分著用鍵盤與手把。</summary>
    public bool Shared => _pilot is CouchPilot;
    private Buttons _latched, _held, _sent;
    /// <summary>關選單時還按著的鍵。放開之前不算，免得按 B 返回時順便放了技能。</summary>
    private Buttons _stale;
    /// <summary>放與拋其中一個還按著時又按了另一個，要先放開一格才算第二次。</summary>
    private bool _bombAgain;

    public void Clear() => _latched = Buttons.None;

    /// <summary>現在按著的鍵先不算，等放開。</summary>
    public void Forget() => _stale = _pilot.Held();

    /// <summary>每一幀呼叫一次，記住兩個 tick 之間按過又放開的鍵。</summary>
    /// <param name="blocked">開著選單，當作全部放開。</param>
    public void Poll(bool blocked)
    {
        // 同一幀內按下又放開的鍵已經不算按著，點按卻還讀得到；要用放開前記下的擋住，不然快速點 B 關選單照樣放技能
        Buttons stale = _stale;
        _stale &= _pilot.Held();
        _held = blocked ? Buttons.None : _pilot.Held() & ~_stale;
        _latched |= blocked ? Buttons.None : _held | _pilot.Tapped() & ~stale;
        _bombAgain |= !blocked && !stale.HasFlag(Buttons.Bomb) && _pilot.BombTapped();
    }

    /// <summary>這個 tick 要送出的按鍵。</summary>
    /// <param name="instead">不讀玩家的按鍵，改用這一份。</param>
    public Buttons Next(Buttons? instead = null)
    {
        Buttons input = instead ?? _latched;
        // 按著放的鍵又按下拋（或反過來）：先放開一格，下一格才送出，否則規則會當成同一次按住
        if (_bombAgain && _sent.HasFlag(Buttons.Bomb)) input &= ~PlayerInput.Throw;
        else _latched = _held;
        _bombAgain = _bombAgain && _sent.HasFlag(Buttons.Bomb);
        return _sent = input;
    }
}
