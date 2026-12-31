namespace Luckfall.Shared;

/// <summary>設計文件點名的四個職業，加上使用者後來要的皮影師、更夫、蠱師與木匠。編號會存檔與上傳，只能往後加。技能為原型暫定，見 docs/04_professions.md。</summary>
public enum Profession : byte { TalismanAdept, FormationMaster, FortuneTeller, Commoner, ShadowPuppeteer, NightWatchman, GuWitch, Carpenter }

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
        new("更夫", "倒更", $"回到 {RewindTicks / MatchConfig.TickRate} 秒前站的地方；身後的殘影就是會回去的位置", 14 * MatchConfig.TickRate),
        new("蠱師", "埋蠱", $"埋下蠱罐，對手走近才看得到，踩破會被蠱蟲纏住慢 {TrapSlowTicks / MatchConfig.TickRate} 秒；最多 {MaxTraps} 個，撿氣運也較遠", 7 * MatchConfig.TickRate),
        new("木匠", "動土", $"立一面牆擋路也擋爆炸，{WorkTicks / MatchConfig.TickRate} 秒後復原；跳在半空時改成搭台，站著按住下則拆開平台", 8 * MatchConfig.TickRate),
    ];

    public static ProfessionInfo Info(this Profession p) => All[(int)p];

    /// <summary>
    /// 決定每個座位的職業。真人用自己選的，電腦補上目前最少人用的，一樣少就隨機，每一局的對手才會不同；
    /// <paramref name="lots"/> 為真時全部用抽的，八個人以內都不重複。
    /// </summary>
    /// <param name="picked">前幾個座位選好的職業。</param>
    /// <param name="teams">每個座位的隊伍；分隊時先看自己這隊缺什麼。</param>
    public static Profession[] Cast(IReadOnlyList<Profession> picked, IReadOnlyList<int> teams, DetRandom rng, bool lots = false)
    {
        Profession[] order = Enum.GetValues<Profession>();
        for (int i = order.Length - 1; i > 0; i--)
        {
            int j = rng.Range(0, i);
            (order[i], order[j]) = (order[j], order[i]);
        }
        var cast = new Profession[teams.Count];
        for (int i = 0; i < cast.Length; i++)
            cast[i] = !lots && i < picked.Count ? picked[i]
                : order.MinBy(p => (Enumerable.Range(0, i).Count(k => cast[k] == p && teams[k] == teams[i]), cast.Take(i).Count(c => c == p)));
        return cast;
    }

    /// <summary>僵直是別人的幾成。木匠身強體壯，凡人則看對手人數。</summary>
    public static int StunPercent(Profession p, int foes) => p switch { Profession.Commoner => StunPercentCommoner(foes), Profession.Carpenter => 70, _ => 100 };
    /// <summary>對手少時他的多一顆爆竹與撿得遠派不上用場，所以再短一點；三個以上對手時不變。</summary>
    public static int StunPercentCommoner(int foes) => foes <= 1 ? 50 : foes == 2 ? 60 : 80;
    public const int ExtraBombsCommoner = 1;
    /// <summary>撿取距離是別人的幾成：凡人眼明手快，蠱師養的蟲會幫忙叼過來。</summary>
    public static int PickupPercent(Profession p) => p switch { Profession.Commoner => 140, Profession.GuWitch => 150, _ => 100 };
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
    /// <summary>更夫回到多久以前的位置。</summary>
    public const int RewindTicks = 3 * MatchConfig.TickRate;
    /// <summary>和要回去的地方離不到這麼遠時不發動，不浪費冷卻。</summary>
    public const float RewindLeast = 12f;
    public const int MaxTraps = 3, TrapGrowTicks = 20, TrapLifeTicks = 45 * MatchConfig.TickRate, TrapSlowTicks = 90;
    public const byte TrapSpeedPercent = 40;
    /// <summary>離對手的蠱罐多近才看得到。跑過去大約只有三分之一秒能反應。</summary>
    public const float TrapSight = 56f;
    /// <summary>木作多久後復原，以及一個人最多同時有幾處；再做就拆掉最早的。</summary>
    public const int WorkTicks = 8 * MatchConfig.TickRate, MaxWorks = 2;
}

/// <summary>陣師的聚運陣。</summary>
public sealed class ZoneState
{
    public required int Id { get; init; }
    public required int OwnerId { get; init; }
    public required Vec2 Pos { get; init; }
    public int TicksLeft;
}
