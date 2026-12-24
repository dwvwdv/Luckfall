namespace Luckfall.Shared;

public static class LuckMath
{
    /// <summary>被炸掉落量：四捨五入，只要還有氣運就至少掉 1。</summary>
    public static int DropAmount(int luck, int percent)
    {
        if (luck <= 0) return 0;
        int drop = (int)(((long)luck * percent + 50) / 100);
        return Math.Clamp(drop, 1, luck);
    }

    /// <summary>拆成最多 maxParts 份，總和必定等於 amount。</summary>
    public static int[] Split(int amount, int maxParts)
    {
        if (amount <= 0) return [];
        int parts = Math.Min(amount, maxParts);
        var result = new int[parts];
        for (int i = 0; i < parts; i++)
            result[i] = amount / parts + (i < amount % parts ? 1 : 0);
        return result;
    }
}
