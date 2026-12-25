using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>現排的新場地。排一張要一兩秒，所以總是在背景先備好下一張。只從主執行緒呼叫。</summary>
public static class FreshArena
{
    private static Task<ArenaDraft>? _next, _today;
    private static DateTime _day;

    /// <summary>今天的場地，用日期當種子，朋友之間可以比同一張誰拿得多。</summary>
    public static Task<ArenaDraft> Today()
    {
        if (_today is null or { IsFaulted: true } || _day != DateTime.Today)
        {
            _day = DateTime.Today;
            // 乘上大奇數把相鄰的日期打散，名字與場地才不會連著幾天都很像
            ulong seed = (ulong)(_day.Year * 10000 + _day.Month * 100 + _day.Day) * 0x9E3779B97F4A7C15;
            _today = Task.Run(() => ArenaMaker.Make(ArenaMaker.NameFor(seed), seed));
        }
        return _today;
    }

    /// <summary>下一張新場地；還沒開始排就現在開始。</summary>
    /// <param name="quiet">等一下就要開打，只用一個執行緒慢慢排，對局開場才不會掉格。</param>
    public static Task<ArenaDraft> Prepare(bool quiet = false)
    {
        if (_next is null or { IsFaulted: true }) _next = Task.Run(() =>
        {
            ulong seed = (ulong)Random.Shared.NextInt64();
            return ArenaMaker.Make(ArenaMaker.NameFor(seed), seed, quiet ? 1 : -1);
        });
        return _next;
    }

    /// <summary>拿走備好的那張並開始排下一張；還沒排好就回傳 null。</summary>
    public static ArenaDraft? TryTake()
    {
        if (Prepare() is not { IsCompletedSuccessfully: true, Result: { } draft }) return null;
        _next = null;
        Prepare(quiet: true);
        return draft;
    }
}
