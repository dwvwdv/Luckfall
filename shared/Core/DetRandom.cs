namespace Luckfall.Shared;

/// <summary>結果固定的亂數（SplitMix64）。同一種子在任何平台、任何 .NET 版本都得到相同序列。</summary>
public sealed class DetRandom(ulong seed)
{
    private ulong _state = seed;

    public ulong NextULong()
    {
        ulong z = _state += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    /// <summary>含頭含尾的整數。</summary>
    public int Range(int min, int maxInclusive) =>
        min + (int)(NextULong() % (ulong)(maxInclusive - min + 1));

    public float NextFloat() => (NextULong() >> 40) / (float)(1 << 24);

    public float Range(float min, float max) => min + (max - min) * NextFloat();
}
