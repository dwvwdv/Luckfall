using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>現排的新場地。排一張要一兩秒，所以總是在背景先備好下一張。只從主執行緒呼叫。</summary>
public static class FreshArena
{
    private static Task<ArenaDraft>? _next;

    /// <summary>下一張新場地；還沒開始排就現在開始。</summary>
    public static Task<ArenaDraft> Prepare()
    {
        if (_next is null or { IsFaulted: true }) _next = Task.Run(() =>
        {
            ulong seed = (ulong)Random.Shared.NextInt64();
            return ArenaMaker.Make(ArenaMaker.NameFor(seed), seed);
        });
        return _next;
    }

    /// <summary>拿走備好的那張並開始排下一張；還沒排好就回傳 null。</summary>
    public static ArenaDraft? TryTake()
    {
        if (Prepare() is not { IsCompletedSuccessfully: true, Result: { } draft }) return null;
        _next = null;
        Prepare();
        return draft;
    }
}
