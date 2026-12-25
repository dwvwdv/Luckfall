using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>把每一幀讀到的按鍵整理成每個 tick 一份，快速點按才不會漏掉。</summary>
public sealed class InputLatch
{
    private Buttons _latched, _held, _sent;
    /// <summary>關選單時還按著的鍵。放開之前不算，免得按 B 返回時順便放了技能。</summary>
    private Buttons _stale;
    /// <summary>放與拋其中一個還按著時又按了另一個，要先放開一格才算第二次。</summary>
    private bool _bombAgain;

    public void Clear() => _latched = Buttons.None;

    /// <summary>現在按著的鍵先不算，等放開。</summary>
    public void Forget() => _stale = PlayerInput.Held();

    /// <summary>每一幀呼叫一次，記住兩個 tick 之間按過又放開的鍵。</summary>
    /// <param name="blocked">開著選單，當作全部放開。</param>
    public void Poll(bool blocked)
    {
        _stale &= PlayerInput.Held();
        _held = blocked ? Buttons.None : PlayerInput.Held() & ~_stale;
        _latched |= blocked ? Buttons.None : _held | PlayerInput.Tapped() & ~_stale;
        _bombAgain |= !blocked && !_stale.HasFlag(Buttons.Bomb) && PlayerInput.BombTapped();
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
