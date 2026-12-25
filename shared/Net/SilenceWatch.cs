namespace Luckfall.Shared;

/// <summary>
/// 判斷連線是不是已經失效，好早點重連。傳輸層自己要等六秒以上才會發現，延遲高時更久：
/// 手機從別的程式切回來時，伺服器早就把這條連線關了；從 Wi-Fi 換到行動網路時，位址變了，舊連線也不會再通。
/// </summary>
public sealed class SilenceWatch
{
    /// <summary>平常這麼久沒收到東西才算失效；比一般的網路卡頓長。</summary>
    public const double Patience = 4;
    /// <summary>程式停住超過這麼久，伺服器多半已經關掉連線，回來後只再等 <see cref="AfterSleep"/>。</summary>
    public const double Sleep = 5, AfterSleep = 1;
    /// <summary>回來後最初這段時間收到的，是停住時積在系統裡的舊封包，不能證明連線還通。</summary>
    private const double Backlog = .3;
    private double _last = double.NaN, _quiet, _awake;
    private bool _slept;

    /// <summary>連線期間每一幀呼叫一次。</summary>
    /// <param name="now">不受程式暫停影響的時鐘，單位是秒。</param>
    /// <param name="heard">這一幀有收到封包。</param>
    /// <param name="expected">伺服器現在應該會一直送東西來。</param>
    /// <returns>該放棄這條連線、重新連線了。</returns>
    public bool Lost(double now, bool heard, bool expected)
    {
        double passed = double.IsNaN(_last) ? 0 : now - _last;
        _last = now;
        if (passed > Sleep) (_slept, _awake, _quiet) = (true, 0, 0);
        else _awake += passed;
        if (heard && !(_slept && _awake < Backlog)) { (_quiet, _slept) = (0, false); return false; }
        // 停住的那段時間本來就收不到，不能算
        _quiet += Math.Min(passed, .25);
        if (!expected && !_slept) _quiet = 0;
        return _quiet >= (_slept ? AfterSleep : Patience);
    }
}
