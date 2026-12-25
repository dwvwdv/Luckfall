namespace Luckfall.Shared;

/// <summary>輪替的房間在結算時讓大家投票選下一張場地。</summary>
public static class Ballot
{
    public const int Choices = 3;

    /// <summary>三張候選：第一張是照順序輪到的，另外兩張隨機，都適合這個人數，也不會是剛打完的。</summary>
    public static int[] Draw(int current, int players, DetRandom rng)
    {
        int next = Maps.Next(current, players);
        List<int> others = [.. Enumerable.Range(0, Maps.All.Count).Where(i => i != current && i != next && Maps.Suits(Maps.All[i], players))];
        List<int> drawn = [next];
        while (drawn.Count < Choices && others.Count > 0)
        {
            int at = rng.Range(0, others.Count - 1);
            drawn.Add(others[at]);
            others.RemoveAt(at);
        }
        return [.. drawn];
    }

    /// <summary>票最多的是第幾個；平手時排前面的贏，沒人投票是 null。</summary>
    public static int? Winner(IReadOnlyList<int> votes) =>
        votes.Count == 0 || votes.Max() == 0 ? null : votes.ToList().IndexOf(votes.Max());
}
