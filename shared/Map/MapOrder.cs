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
    /// <param name="skip">不想抽到的場地名稱；適合這個人數的全都不想抽時就不管它。</param>
    public int Next(int current, int players, IReadOnlySet<string>? skip = null)
    {
        bool Suits(ArenaMap map) => Maps.Suits(map, players);
        bool Wanted(ArenaMap map) => Suits(map) && skip?.Contains(map.Name) != true;
        Func<ArenaMap, bool> fits = Maps.All.Any(Wanted) ? Wanted : Suits;
        int at = Array.IndexOf(_order, current);
        do at = (at + 1) % _order.Length; while (!fits(Maps.All[_order[at]]));
        return _order[at];
    }
}
