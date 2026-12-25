namespace Luckfall.Shared;

/// <summary>場地輪流出現的順序。洗過牌的每次都不同，但輪完一圈之前不會重複。</summary>
public sealed class MapOrder
{
    private readonly int[] _order = [.. Enumerable.Range(0, Maps.All.Count)];

    /// <param name="shuffle">洗牌用的亂數；null 就照編號。</param>
    public MapOrder(DetRandom? shuffle = null)
    {
        if (shuffle == null) return;
        for (int i = _order.Length - 1; i > 0; i--)
        {
            int j = shuffle.Range(0, i);
            (_order[i], _order[j]) = (_order[j], _order[i]);
        }
    }

    /// <summary>輪到 current 之後下一張適合這個人數的場地；current 是 -1 時從頭開始。</summary>
    public int Next(int current, int players)
    {
        int at = Array.IndexOf(_order, current);
        do at = (at + 1) % _order.Length; while (!Maps.Suits(Maps.All[_order[at]], players));
        return _order[at];
    }
}
