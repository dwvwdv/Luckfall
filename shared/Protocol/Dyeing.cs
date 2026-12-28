namespace Luckfall.Shared;

/// <summary>把顏色分給每個人。每台裝置各自算，同樣的輸入要得到同樣的結果。</summary>
public static class Dyeing
{
    /// <param name="wishes">每個人想要第幾色，從 1 起，0 是都可以；沒列到的人也算都可以。</param>
    /// <returns>每個人分到第幾色，從 0 起，不會重複。</returns>
    public static int[] Share(IReadOnlyList<int> wishes, int count)
    {
        int[] given = [.. Enumerable.Repeat(-1, count)];
        for (int i = 0; i < count && i < wishes.Count; i++)
            if (wishes[i] > 0 && !given.Contains(wishes[i] - 1)) given[i] = wishes[i] - 1;
        // 沒指定或沒搶到的人盡量用原本的顏色，別人選色才不會害大家一起換
        for (int i = 0; i < count; i++) if (given[i] < 0 && !given.Contains(i)) given[i] = i;
        for (int i = 0; i < count; i++) if (given[i] < 0) given[i] = Enumerable.Range(0, count).First(c => !given.Contains(c));
        return given;
    }
}
