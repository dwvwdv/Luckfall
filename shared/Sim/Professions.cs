namespace Luckfall.Shared;

/// <summary>設計文件點名的四個職業，加上使用者後來要的皮影師。編號會存檔與上傳，只能往後加。技能為原型暫定，見 docs/04_professions.md。</summary>
public enum Profession : byte { TalismanAdept, FormationMaster, FortuneTeller, Commoner, ShadowPuppeteer }

public sealed record ProfessionInfo(string Name, string Skill, string Summary, int CooldownTicks);

public static class Professions
{
    public static readonly IReadOnlyList<ProfessionInfo> All =
    [
        new("符師", "催符", "片刻後引爆自己放出的所有爆竹", 9 * MatchConfig.TickRate),
        new("陣師", "聚運陣", "布陣 5 秒，吸聚地上氣運，並讓其他人變慢", 10 * MatchConfig.TickRate),
        new("算命師", "避劫", "0.8 秒內擋下一次爆炸；另外能提早看見下一波氣運的位置", 9 * MatchConfig.TickRate),
        new("凡人", "翻滾", "向前翻滾一段；僵直較短、撿得較遠，還能多放一個爆竹", 6 * MatchConfig.TickRate),
        new("皮影師", "分影", $"花 {DecoyCost} 點氣運放出分身，會自己跑、替你撿氣運；{DecoyTicks / MatchConfig.TickRate} 秒後或被炸到就散，對手看不出真假", 10 * MatchConfig.TickRate),
    ];

    public static ProfessionInfo Info(this Profession p) => All[(int)p];

    /// <summary>凡人的僵直是別人的幾成。對手少時他的多一顆爆竹與撿得遠派不上用場，所以再短一點；三個以上對手時不變。</summary>
    public static int StunPercentCommoner(int foes) => foes <= 1 ? 50 : foes == 2 ? 60 : 80;
    public const int ExtraBombsCommoner = 1;
    public const int PickupPercentCommoner = 140;
    /// <summary>
    /// 催符後的短引信，留給對手一瞬間的反應時間。對手越少，每一顆都是衝著同一個人來，所以給久一點：
    /// 一人 0.4 秒、兩人 0.3 秒、三人以上 0.2 秒。
    /// </summary>
    public static int TalismanFuseTicks(int foes) => foes <= 1 ? 12 : foes == 2 ? 9 : 6;
    public const int WardTicks = 24;
    public const int ZoneTicks = 5 * MatchConfig.TickRate;
    public const float ZoneRadius = 96f, ZonePull = 95f;
    public const byte ZoneSpeedPercent = 60;
    public const int ForesightTicks = 10 * MatchConfig.TickRate;
    /// <summary>放一個分身要花的氣運；不夠就放不出來。</summary>
    public const int DecoyCost = 2;
    /// <summary>分身最多存在多久。只比冷卻長一點，所以多半只有一個，最多兩個。</summary>
    public const int DecoyTicks = 12 * MatchConfig.TickRate;
}

/// <summary>陣師的聚運陣。</summary>
public sealed class ZoneState
{
    public required int Id { get; init; }
    public required int OwnerId { get; init; }
    public required Vec2 Pos { get; init; }
    public int TicksLeft;
}
