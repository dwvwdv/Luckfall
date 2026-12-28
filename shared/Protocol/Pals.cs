namespace Luckfall.Shared;

/// <summary>跟在身後的小東西。純裝飾，不影響玩法；和稱號一樣，伺服器不查有沒有得到。</summary>
public static class Pals
{
    /// <summary>順序即網路上與設定檔裡的編號，也是圖的順序，只能往後加；0 是沒帶。</summary>
    public static readonly IReadOnlyList<string> Names = ["", "紙鶴", "蜻蜓", "小燈籠", "螢火蟲", "蝴蝶", "金魚", "紙鳶", "小祥龍"];
}
