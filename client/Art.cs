using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>圖集與切格。角色圖每格 48x48，七列依序是待機、跑、跳、受擊、放爆竹、施法、勝利，全部面向右。</summary>
public static class Art
{
    private const int Cell = 48;
    /// <summary>跑步每前進這麼多像素換一格。跟著位移走，被陣法減速時腳步也會跟著變慢，不會滑步。</summary>
    private const float RunStride = 8;
    // 翻滾一次的長度要跟著 PlayerMotion.RollTicks
    private const float RollSeconds = PlayerMotion.RollTicks * MatchConfig.Dt;
    private const int RollFrames = 8;
    /// <summary>角色腳底在格子內的 y。</summary>
    private const int FootY = 38;
    /// <summary>腰線在格子內的 y，上下半身分開畫時從這裡切。</summary>
    private const int WaistY = 31;
    private static readonly string[] SkinNames = ["talisman_adept", "formation_master", "fortune_teller", "commoner", "shadow_puppeteer", "night_watchman", "gu_witch", "carpenter"];
    /// <summary>先是各職業原本的衣服，接著是同樣順序的名家裝；第幾張見 <see cref="Look"/>。</summary>
    private static readonly Texture2D[] Skins = [.. SkinNames.Concat(SkinNames.Select(n => n + "_master")).Select(n => Load($"characters/{n}"))];
    private static int Look(Profession job, bool suit) => (int)job + (suit ? SkinNames.Length : 0);
    /// <summary>角色外緣一像素的白色描邊，格子與 <see cref="Skins"/> 相同，由遊戲以玩家顏色著色。</summary>
    private static readonly Texture2D[] Rims = [.. Skins.Select(s => Rim(s, Cell))];
    /// <summary>圖集裡屬於衣服（與凡人的斗笠）的顏色，順序與 <see cref="Skins"/> 相同。重畫角色圖後要跟著更新。</summary>
    private static readonly string[] Cloth =
    [
        "cb483f ab473f 8f3e3c e65044 5a3939", "6c9790 577172 608684 557b7b 4b6062 7ea599 94b8a5",
        "5e454c 906d7e 755664 805f72 b689aa 8e5084 9f6d92 684f55 9c7e85 d4aec9", "f3aa56 d1864f e2944f b9754e ffb951 a36060",
        "6770ca 494d8a 585baa 52589d 6064bb 4d508f 515596 3b3f62", "425880 547aa3 6896bf 6d9ac1 5b86ae 577fa8 4e698f",
        "7de136 49af49 50ac4d 62ca3b 57bc46 51b44b 5ac240 63a163 97cf64", "e1331f c82a22 b32823 a6241f 924b38 b43f2b 8a3130",
        "6d3284 893d98 5c2a64 a1498e bf2872", "00c6ff 00a8ff 2cb7ff 1e98f9 1385e3 3889de 2272c9 4f9cd2 4784b9 2d6bb2 5676a5 344e7c 46ebff",
        "3e336d 4b3c87 6c5692 574270 3d2f9b 5070bf", "f8a64f e1914c d38750 ca7b45 a15e5e",
        "ed0102 ff1e2d ff3200 dc312a bc0410 93202b", "3a774c 275035 758d67",
        "ff1dd5 ff0092 d81ca2 c10080 7b1951 e460b7 bb3887 ff43a4 943964 ff72d9", "00b6ff 3172d8 1e72f6 214fb8 3c4ca3 2f98ee 5074bd 51648f",
    ];
    /// <summary>符師的深色外袍和頭髮同色，只有格子內 <see cref="RobeY"/> 以下的才是衣服。</summary>
    private const string Robe = "554648 594b4d 5e5052 4f4044 7c6d6d";
    private const int RobeY = 24;
    private static readonly Dictionary<(int Look, Color Dye), Texture2D> Dyed = [];

    /// <summary>站著不動多久開始休息，之後每隔多久再做一次。</summary>
    private const float RestAfter = 5, RestEvery = 8;
    /// <summary>休息動作的影格順序，與 <see cref="Skins"/> 相同：伸懶腰、拋接小棍、打瞌睡、拿斗笠搧風、逗弄皮影偶。</summary>
    private static readonly int[][] Rests =
    [
        [0, 1, 2, 3, 4, 5, 6, 4, 5, 6, 7], [0, 1, 2, 3, 4, 5, 6, 7], [0, 1, 1, 2, 2, 3, 3, 4, 4, 4, 4, 4, 5, 6, 7],
        [1, 2, 3, 4, 5, 6, 3, 4, 5, 6, 7], [0, 1, 2, 3, 4, 5, 6, 7, 4, 5, 6, 7],
        [0, 1, 2, 3, 4, 4, 5, 6, 7, 8], [0, 1, 2, 3, 4, 5, 4, 5, 6, 7, 8], [0, 1, 2, 3, 3, 4, 5, 6, 5, 6, 7, 8],
        [1, 2, 3, 4, 5, 6, 5, 6, 7, 8], [1, 2, 3, 4, 5, 6, 5, 4, 5, 6, 7, 8], [1, 1, 2, 2, 3, 3, 4, 4, 4, 5, 5, 6, 7, 8],
        [1, 2, 3, 4, 5, 6, 7, 5, 6, 7, 8], [1, 2, 3, 4, 5, 6, 7, 6, 5, 4, 5, 6, 7, 8],
        [1, 2, 3, 4, 5, 6, 6, 7, 8], [1, 2, 3, 4, 5, 6, 5, 4, 5, 6, 7, 8], [1, 2, 3, 4, 5, 6, 7, 8],
    ];
    /// <summary>作揖的影格順序：彎下腰停一會兒再直起來。</summary>
    private static readonly int[] Bow = [1, 2, 3, 4, 5, 4, 5, 6, 7];
    /// <summary>大笑：往後仰，抖幾下再站直。</summary>
    private static readonly int[] Laughs = [1, 2, 3, 4, 5, 4, 3, 4, 5, 6, 7];
    /// <summary>求饒：跪下去拜幾下，再照原路站起來。</summary>
    private static readonly int[] Begs = [1, 2, 3, 4, 5, 6, 7, 8, 7, 6, 5, 6, 7, 8, 3, 2, 1];
    /// <summary>擦汗：袖子在額頭上來回抹。</summary>
    private static readonly int[] Phews = [1, 2, 3, 4, 5, 4, 5, 6, 7, 8];
    /// <summary>伸手指人：手伸直了抖幾下再收回來。</summary>
    private static readonly int[] Points = [1, 2, 3, 4, 5, 6, 4, 5, 6, 7, 8];
    /// <summary>游泳的影格順序，與 <see cref="Skins"/> 相同；前幾格是從站姿轉過去，不用。</summary>
    private static readonly int[][] Swims =
    [
        [3, 4, 5, 6, 7, 8], [3, 4, 5, 6, 7], [3, 4, 5, 6, 7, 8, 7, 6, 5, 4], [3, 4, 5, 6, 7], [2, 3, 4, 5, 6, 7],
        [4, 5, 6, 7, 8], [4, 5, 6, 7, 8, 7, 6, 5], [4, 5, 6, 7, 8],
        [4, 5, 6, 7, 8, 7, 6, 5], [3, 4, 5, 6, 7, 8], [3, 4, 5, 6, 7, 6, 5, 4], [3, 4, 5, 6, 7, 8], [3, 4, 5, 6, 7, 8],
        [3, 4, 5, 6, 7, 8], [2, 3, 4, 5, 6, 7, 8], [3, 4, 5, 6, 7, 8],
    ];
    public static readonly Texture2D Scenery = Load("props/scenery"), Items = Load("props/items"), Drum = Load("tiles/drum"), Awning = Load("tiles/awning"), Screen = Load("tiles/screen"), Vat = Load("tiles/vat"), BambooSpring = Load("tiles/bamboo_spring");
    /// <summary>曬著的染布，三色各一格，每格和 <see cref="Screen"/> 一樣大。</summary>
    public static readonly Texture2D DyedCloth = Load("tiles/dyed_cloth");
    private static readonly Texture2D ItemRims = Rim(Items, 16);
    /// <summary>第一格是福袋，其後依 <see cref="Trick"/> 的順序。</summary>
    private static readonly Texture2D Bowl = Load("props/bowl");
    /// <summary>從遠處經過的鯨魚、飛天與龍，頭都朝右。</summary>
    public static readonly Texture2D Whale = Load("fx/whale"), Apsara = Load("fx/apsara"), Dragon = Load("fx/dragon");
    private static readonly Texture2D Tricks = Load("fx/tricks"), TrickRims = Rim(Tricks, 16);

    /// <summary>快照看不出來、要由呼叫端依事件指定的動作。Victory 會一直歡呼；其餘播完一次就回到 Auto，Cheer、Salute（作揖）、Laugh（大笑）與 Beg（跪地求饒）只有站著才做。</summary>
    public enum Pose { Auto, Throw, Cast, Victory, Cheer, Salute, Laugh, Beg, Phew, Point }
    public enum Item { Firecracker, Coin, Ingot }
    /// <summary>scenery.png 的格子順序，每列 8 格。</summary>
    public enum Prop
    {
        Buddha, LotusLamp, Sutra, BrokenStatue, SandPot, Stupa, Bell, PrayerBanner,
        OilLamp, DragonProw, Drum, Mooring, FishBarrel, FishTrap, Zongzi, FishKite,
        FishingNet, Oars, Steamer, Oranges, RiceSacks, Signboard, Curtain, Hawthorn,
        TeaTable, Pine, Stele, StoneLantern, Bamboo, Vine, Crane, Rocks,
        Censer, Lion, Flowers, Lantern, WeaponRack, Cart, WineJar, BambooFence,
        Gong, StageDrum, CostumeRack, MaskRack, StageChair, Screen, Flags, Trunks,
        // 以下掛在平台下
        RedLanterns, Pennants,
        // 燈會：前六個立在地上，後兩個掛在平台下
        RabbitLantern, LotusLantern, FishLantern, LanternRack, SkyLantern, FoodStall, PaperLantern, LanternString,
        // 寒江：前六個立在地上，後兩個掛在平台下
        PlumTree, Snowman, SnowLantern, Sled, IceFishing, SnowJars, Icicles, SnowRedLantern,
        // 烽火台：前六個立在地上，後兩個掛在平台下
        Brazier, WarDrum, SpearRack, Supplies, Catapult, Shrub, TornBanner, IronLantern,
        // 擂台：前六個立在地上，後兩個掛在平台下
        ArenaGong, LionHead, TrainingDummy, Ginkgo, LeafPile, StoneWeights, SilkBall, Bunting,
        // 染坊：前六個立在地上，後兩個掛在平台下
        DyeVat, ClothBolts, YarnRack, IndigoBasket, PigmentJars, SpinningWheel, ClothLine, DyedStrips,
        // 竹林：前六個立在地上，後兩個掛在平台下
        Panda, BambooFountain, BambooShoots, BambooPoles, MossLantern, Guqin, WindChime, BambooLeaves,
        // 除夕：前六個立在地上，後兩個掛在平台下
        Kumquat, LionDance, FeastTable, GiftBoxes, RiceWine, PlumVase, NewYearLantern, FortuneKnot,
        // 龍宮：前六個立在地上，後兩個掛在平台下
        FanCoral, PearlClam, CoralLantern, StoneTurtle, SunkenChest, Kelp, JellyfishLantern, PearlStrings,
        // 溫泉：前六個立在地上，後兩個掛在平台下
        MapleBonsai, BathBucket, SpringSpout, BathTubs, Capybara, SpringEggs, Towels, MapleBranch,
        // 雲海：前六個立在地上，後兩個掛在平台下
        PeachTree, JadeRabbit, CraneStatue, MoonLamp, PillFurnace, ArmillarySphere, JadePendant, StarString,
    }

    /// <summary>一張地圖的外觀。圖塊依序是四格牆身、牆頂飾邊、平台左中右；擺飾分放在地上與掛在平台下的。Ambience 是環境聲的檔名。</summary>
    public sealed record Theme(Texture2D Tiles, Texture2D Backdrop, Color Sky, Prop[] Standing, Prop[] Hanging, Air Air, string Ambience)
    {
        /// <summary>夜晚或室內的場地。</summary>
        public bool Dim => Sky.Luminance < .5f;
        /// <summary>水邊、水底、雪地與竹林，配樂換成笛子與流水般的古箏。</summary>
        public bool Flowing { get; init; }
        /// <summary>市集、戲台與節慶，配樂換成嗩吶與鑼鼓。</summary>
        public bool Festive { get; init; }
        public Tune Tune => Flowing ? Tune.Stream : Festive ? Tune.Fair : Dim ? Tune.Night : Tune.Day;
        /// <summary>背景圖上會放煙火的那塊天空；沒有煙火就是空的。</summary>
        public Rect2 Fireworks { get; init; }
    }

    // 順序與 Maps.All 相同
    private static readonly Theme[] Themes =
    [
        new(Load("tiles/temple"), Load("backgrounds/ink_mountains"), new("e4dac0"),
            [Prop.Lion, Prop.Censer, Prop.Pine, Prop.WeaponRack, Prop.StoneLantern, Prop.Flowers], [Prop.Lantern],
            new([new("d9707a"), new("f0b0a8")], new(-14, 20), new(4, 3), 14), "birds"),
        new(Load("tiles/market"), Load("backgrounds/night_market"), new("6a6776"),
            [Prop.Signboard, Prop.Oranges, Prop.Steamer, Prop.WineJar, Prop.Cart, Prop.Hawthorn, Prop.TeaTable, Prop.RiceSacks], [Prop.Lantern, Prop.Curtain],
            new([new("f0a040"), new("f8d070")], new(5, -22), new(2, 2), 8, Twinkle: true), "crickets") { Festive = true },
        new(Load("tiles/cliff"), Load("backgrounds/karst_mountains"), new("cecfb9"),
            [Prop.Pine, Prop.Rocks, Prop.Bamboo, Prop.Crane, Prop.Stele, Prop.BambooFence], [Prop.Vine],
            new([new("5c8a4c"), new("a8a040")], new(34, 14), new(5, 3), 10), "wind"),
        new(Load("tiles/grotto"), Load("backgrounds/cave_buddha"), new("695d4d"),
            [Prop.Buddha, Prop.LotusLamp, Prop.Sutra, Prop.BrokenStatue, Prop.SandPot, Prop.Stupa], [Prop.PrayerBanner, Prop.OilLamp, Prop.Bell],
            new([new("f0dca0"), new("d8b060")], new(4, -6), new(2, 2), 10, Twinkle: true), "fire"),
        new(Load("tiles/ferry"), Load("backgrounds/river_ferry"), new("dfe7d9"),
            [Prop.Mooring, Prop.FishBarrel, Prop.DragonProw, Prop.FishTrap, Prop.Oars], [Prop.Zongzi, Prop.FishKite, Prop.FishingNet],
            new([new("6f9098"), new("8fabac")], new(0, 320), new(1, 12), 0, Density: 3), "rain") { Flowing = true },
        new(Load("tiles/teahouse"), Load("backgrounds/teahouse"), new("705e4e"),
            [Prop.TeaTable, Prop.Flowers, Prop.WineJar, Prop.Steamer, Prop.Signboard, Prop.Censer], [Prop.Lantern, Prop.Curtain],
            new([new("f8dc98"), new("f0c070")], new(-5, 5), new(2, 2), 12, Twinkle: true), "fire"),
        new(Load("tiles/stage"), Load("backgrounds/opera_stage"), new("8f6a5c"),
            [Prop.StageDrum, Prop.CostumeRack, Prop.Gong, Prop.MaskRack, Prop.StageChair, Prop.Flags, Prop.Trunks], [Prop.RedLanterns, Prop.Pennants],
            new([new("f8d070"), new("d85040")], new(6, 16), new(3, 2), 12), "crickets") { Festive = true },
        new(Load("tiles/lanterns"), Load("backgrounds/lantern_festival"), new("352e53"),
            [Prop.RabbitLantern, Prop.LotusLantern, Prop.FoodStall, Prop.FishLantern, Prop.LanternRack, Prop.SkyLantern], [Prop.PaperLantern, Prop.LanternString],
            new([new("f8b050"), new("f8d880")], new(6, -26), new(2, 3), 10, Twinkle: true), "crickets") { Festive = true, Fireworks = new(40, 44, 370, 90) },
        new(Load("tiles/frozen"), Load("backgrounds/frozen_river"), new("d0dde4"),
            [Prop.PlumTree, Prop.Snowman, Prop.IceFishing, Prop.SnowLantern, Prop.Sled, Prop.SnowJars], [Prop.Icicles, Prop.SnowRedLantern],
            new([new("ffffff"), new("b4cfe0")], new(-10, 34), new(2, 2), 16), "wind") { Flowing = true },
        new(Load("tiles/beacon"), Load("backgrounds/beacon_wall"), new("b7b0af"),
            [Prop.Brazier, Prop.WarDrum, Prop.SpearRack, Prop.Shrub, Prop.Supplies, Prop.Catapult], [Prop.TornBanner, Prop.IronLantern],
            new([new("d8b078"), new("f0dcb0")], new(18, 8), new(2, 1), 10), "fire"),
        new(Load("tiles/leitai"), Load("backgrounds/ginkgo_court"), new("e0cfa6"),
            [Prop.Ginkgo, Prop.ArenaGong, Prop.LionHead, Prop.LeafPile, Prop.TrainingDummy, Prop.StoneWeights], [Prop.SilkBall, Prop.Bunting],
            new([new("f0b830"), new("d89020")], new(-12, 22), new(3, 2), 14), "birds") { Festive = true },
        new(Load("tiles/dyeworks"), Load("backgrounds/dye_yard"), new("e2d8c7"),
            [Prop.DyeVat, Prop.ClothBolts, Prop.YarnRack, Prop.IndigoBasket, Prop.PigmentJars, Prop.SpinningWheel], [Prop.ClothLine, Prop.DyedStrips],
            new([new("5c7cba"), new("d8a040")], new(20, 12), new(2, 2), 12), "wind"),
        new(Load("tiles/bamboo"), Load("backgrounds/bamboo_grove"), new("cfd9c2"),
            [Prop.BambooFountain, Prop.BambooShoots, Prop.Panda, Prop.MossLantern, Prop.BambooPoles, Prop.Guqin], [Prop.BambooLeaves, Prop.WindChime],
            new([new("6f9444"), new("a9b25c")], new(16, 20), new(4, 2), 14), "birds") { Flowing = true },
        new(Load("tiles/new_year"), Load("backgrounds/new_year_street"), new("4c3f58"),
            [Prop.Kumquat, Prop.LionDance, Prop.FeastTable, Prop.GiftBoxes, Prop.RiceWine, Prop.PlumVase], [Prop.NewYearLantern, Prop.FortuneKnot],
            new([new("ffffff"), new("c8cfe4")], new(-8, 26), new(2, 2), 12), "crickets") { Festive = true, Fireworks = new(290, 48, 155, 64) },
        new(Load("tiles/dragon_palace"), Load("backgrounds/dragon_palace"), new("467574"),
            [Prop.FanCoral, Prop.PearlClam, Prop.Kelp, Prop.CoralLantern, Prop.StoneTurtle, Prop.SunkenChest], [Prop.JellyfishLantern, Prop.PearlStrings],
            new([new("d8f4ec"), new("a8dcd8")], new(3, -16), new(2, 2), 5, Twinkle: true), "deep") { Flowing = true },
        new(Load("tiles/hot_spring"), Load("backgrounds/hot_spring"), new("dbb3be"),
            [Prop.Capybara, Prop.MapleBonsai, Prop.SpringSpout, Prop.BathTubs, Prop.SpringEggs, Prop.BathBucket], [Prop.Towels, Prop.MapleBranch],
            new([new("d8583c"), new("e8964c")], new(-10, 18), new(3, 2), 14), "brook") { Flowing = true },
        new(Load("tiles/cloud_sea"), Load("backgrounds/cloud_sea"), new("4a4a72"),
            [Prop.JadeRabbit, Prop.PeachTree, Prop.CraneStatue, Prop.MoonLamp, Prop.PillFurnace, Prop.ArmillarySphere], [Prop.JadePendant, Prop.StarString],
            new([new("f4f0ff"), new("f8e0a0")], new(8, -5), new(2, 2), 8, Twinkle: true), "wind"),
    ];

    public static Theme ThemeOf(ArenaMap map) => Themes[Math.Max(0, Maps.All.IndexOf(map.Look)) % Themes.Length];

    private static Texture2D Load(string path) => GD.Load<Texture2D>($"res://assets/{path}.png");

    /// <summary>這名玩家的角色圖集：衣服換成他在氣運榜上的顏色，同職業的人也分得出來。</summary>
    public static Texture2D Sheet(Profession job, int player) => Sheet(job, Palette.Suited(player, job), Palette.Players[player]);

    private static Texture2D Sheet(Profession job, bool suit, Color dye)
    {
        int look = Look(job, suit);
        if (Dyed.TryGetValue((look, dye), out Texture2D? done)) return done;
        Image from = Pixels(Skins[look]);
        int w = from.GetWidth(), h = from.GetHeight();
        byte[] data = from.GetData();
        Dictionary<int, Color> cloth = Swatches(Cloth[look]), robe = look == (int)Profession.TalismanAdept ? Swatches(Robe) : [];
        for (int i = 0; i < data.Length; i += 4)
        {
            int key = data[i] << 16 | data[i + 1] << 8 | data[i + 2];
            if (data[i + 3] == 0 || !cloth.TryGetValue(key, out Color c) && !(i / 4 / w % Cell >= RobeY && robe.TryGetValue(key, out c))) continue;
            (data[i], data[i + 1], data[i + 2]) = ((byte)c.R8, (byte)c.G8, (byte)c.B8);
        }
        return Dyed[(look, dye)] = ImageTexture.CreateFromImage(Image.CreateFromData(w, h, false, Image.Format.Rgba8, data));

        Dictionary<int, Color> Swatches(string hex) => hex.Split(' ').ToDictionary(s => Convert.ToInt32(s, 16), s => Dye(new(s), dye));
    }

    /// <summary>保留布料原本的明暗層次，換上染料的色相與深淺；原本偏灰的布染出來也比較素。</summary>
    private static Color Dye(Color cloth, Color dye)
    {
        float max = Mathf.Max(cloth.R, Mathf.Max(cloth.G, cloth.B)), min = Mathf.Min(cloth.R, Mathf.Min(cloth.G, cloth.B));
        float light = (max + min) / 2, own = max == min ? 0 : (max - min) / (1 - Mathf.Abs(2 * light - 1));
        float most = Mathf.Max(dye.R, Mathf.Max(dye.G, dye.B)), least = Mathf.Min(dye.R, Mathf.Min(dye.G, dye.B));
        float rich = (most - least) / (1 - Mathf.Abs(most + least - 1));
        float vivid = own > .2f ? own * .35f + rich * .6f : rich * .55f;
        // 斗笠原本很亮，直接換色會太螢光，亮部收一點
        light = Mathf.Min(light, .5f + (light - .5f) * .4f);
        // 深色的染料染出來也深，酒紅才不會和硃砂一樣亮
        light *= .5f + (most + least) / 2;
        // 把染料的色相與濃度套到這塊布的亮度上
        float chroma = (1 - Mathf.Abs(2 * light - 1)) * Mathf.Min(vivid, 1);
        float Mix(float v) => light + chroma * ((v - least) / (most - least) - .5f);
        return new(Mix(dye.R), Mix(dye.G), Mix(dye.B));
    }

    private static Image Pixels(Texture2D sheet)
    {
        Image image = sheet.GetImage();
        if (image.IsCompressed()) image.Decompress();
        image.Convert(Image.Format.Rgba8);
        return image;
    }

    private static ImageTexture Rim(Texture2D sheet, int cell)
    {
        Image from = Pixels(sheet);
        int w = from.GetWidth(), h = from.GetHeight();
        byte[] body = from.GetData(), rim = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                // 只看同一格，相鄰影格才不會互相描到
                int cx = x % cell, cy = y % cell;
                if (Solid(x, y) || !(cx > 0 && Solid(x - 1, y) || cx < cell - 1 && Solid(x + 1, y)
                    || cy > 0 && Solid(x, y - 1) || cy < cell - 1 && Solid(x, y + 1))) continue;
                rim.AsSpan((y * w + x) * 4, 4).Fill(255);
            }
        return ImageTexture.CreateFromImage(Image.CreateFromData(w, h, false, Image.Format.Rgba8, rim));

        bool Solid(int x, int y) => body[(y * w + x) * 4 + 3] > 127;
    }

    /// <param name="rim">描邊顏色，不給就不描。</param>
    /// <param name="poseTime">指定的動作已經播了幾秒；翻滾中則是已經滾了幾秒。</param>
    /// <param name="walked">腳步用的水平位置；畫布已經移到角色身上時要另外給。</param>
    /// <param name="still">站著沒動幾秒了，站久了會休息一下。</param>
    /// <param name="wet">身體在水裡，離地時改成游泳。</param>
    public static void DrawPlayer(CanvasItem c, PlayerView p, Vector2 feet, float time, Color tint, Pose pose = Pose.Auto, float poseTime = 0, Color? rim = null, float? walked = null, float still = 0, bool wet = false, bool? suit = null)
    {
        // 不是對局裡的人（例如謝幕時站兩旁的）自己指定穿什麼，才不會借到同一個座位的名家裝
        bool suited = suit ?? Palette.Suited(p.Id, p.Profession);
        int look = Look(p.Profession, suited);
        // 每人錯開相位，站在一起時才不會整齊劃一地呼吸
        float t = time + p.Id * .37f;
        // 爆竹一按就出手，所以動作跳過前兩格預備姿勢
        int step = 2 + (int)(poseTime * (pose == Pose.Throw ? 14 : 11));
        bool running = p.OnGround && Mathf.Abs(p.Vel.X) > 12;
        int stride = Mathf.PosMod(Mathf.FloorToInt((walked ?? feet.X) * p.Facing / RunStride) + p.Id, 6);
        // 邊跑邊放爆竹時只取出手那兩格，之後立刻接回跑步
        bool runningThrow = pose == Pose.Throw && running && step < 4 && !p.Stunned && !p.Rolling;
        (int row, int frame) = p switch
        {
            _ when pose == Pose.Victory => (6, 2 + (int)(t * 8) % 5),
            // 只有凡人會翻滾，所以他的施法列放的是整圈前滾翻
            { Rolling: true } => (5, Math.Min((int)(poseTime / RollSeconds * RollFrames), RollFrames - 1)),
            { Stunned: true } => (3, 2 + (int)(t * 8) % 3),
            _ when pose == Pose.Throw && step < (running ? 4 : 6) => (4, step),
            _ when pose == Pose.Cast && step < 7 => (5, Math.Min(step, 5)),
            { OnGround: false } when wet => (8, Swims[look][(int)(t * 8) % Swims[look].Length]),
            { OnGround: false } => (2, p.Vel.Y < -120 ? 3 : p.Vel.Y < 120 ? 4 : 5),
            _ when running => (1, stride),
            _ => Acting(pose, poseTime) ?? Resting(look, still) ?? (0, (int)(t * 4) % 4),
        };
        // 寬度給負值即水平翻轉
        var at = new Rect2(Mathf.Round(feet.X) - Cell / 2, Mathf.Round(feet.Y) - FootY, p.Facing < 0 ? -Cell : Cell, Cell);
        // 喊話時多半在跑跳，上半身照樣做得到的動作就邊動邊做
        (int Row, int Frame)? act = row is 1 or 2 && pose is (Pose.Laugh or Pose.Phew or Pose.Point) ? Acting(pose, poseTime) : null;
        if (runningThrow)
        {
            // 上半身出手，下半身繼續跑
            Slice(row, frame, 0, WaistY);
            Slice(1, stride, WaistY, Cell - WaistY);
        }
        else if (act is { } upper)
        {
            Slice(upper.Row, upper.Frame, 0, WaistY);
            Slice(row, frame, WaistY, Cell - WaistY);
        }
        else Slice(row, frame, 0, Cell);
        if ((act?.Row ?? row) == 12) DrawSweat(c, feet, p.Facing, poseTime);

        void Slice(int row, int frame, int top, int height)
        {
            var to = new Rect2(at.Position + new Vector2(0, top), at.Size.X, height);
            var from = new Rect2(frame * Cell, row * Cell + top, Cell, height);
            if (rim is { } color) c.DrawTextureRectRegion(Rims[look], to, from, color);
            c.DrawTextureRectRegion(Sheet(p.Profession, suited, Palette.Players[p.Id]), to, from, tint);
        }
    }

    /// <summary>喊話時站著做的動作播到哪一格，沒有動作或播完了就是 null。</summary>
    private static (int Row, int Frame)? Acting(Pose pose, float time)
    {
        int step = (int)(time * 9);
        return pose switch
        {
            Pose.Cheer when step < 7 => (6, step),
            Pose.Salute when step < Bow.Length => (9, Bow[step]),
            Pose.Laugh when step < Laughs.Length => (10, Laughs[step]),
            Pose.Beg when step < Begs.Length => (11, Begs[step]),
            Pose.Phew when step < Phews.Length => (12, Phews[step]),
            Pose.Point when step < Points.Length => (13, Points[step]),
            _ => null,
        };
    }

    /// <summary>擦汗時從額頭前面甩出兩滴汗，衣服寬、手看不清楚的職業也看得懂。</summary>
    private static void DrawSweat(CanvasItem c, Vector2 feet, int facing, float time)
    {
        for (int i = 0; i < 2; i++)
        {
            float t = (time - .3f - i * .25f) / .45f;
            if (t is < 0 or > 1) continue;
            Vector2 at = (feet + new Vector2(facing * (9 + t * 7), -29 - Mathf.Sin(t * Mathf.Pi) * 5 + t * 7 + i * 3)).Round();
            c.DrawRect(new(at, new(2, 3)), new Color("4f9fd0", 1 - t * t));
            c.DrawRect(new(at, Vector2.One), new Color(1, 1, 1, 1 - t * t));
        }
    }

    /// <summary>這個站著做的動作還沒播完。</summary>
    public static bool Busy(Pose pose, float time) => Acting(pose, time) != null;

    /// <summary>喊這一句時做什麼動作。高興的歡呼，道賀、道謝與賠不是就作揖，得意的大笑，喊救命的跪下，其餘不做動作：揮手的樣子會被當成放爆竹或施法。</summary>
    public static Pose Feeling(int line) => line switch
    {
        Shouts.GoodFortune or Shouts.Thanks or Shouts.Sorry => Pose.Salute,
        Shouts.Haha or Shouts.CatchMe => Pose.Laugh,
        Shouts.SpareMe or Shouts.Help => Pose.Beg,
        Shouts.CloseCall or Shouts.NoWay => Pose.Phew,
        Shouts.GiveItBack or Shouts.DontRun or Shouts.WaitForMe or Shouts.Retreat => Pose.Point,
        Shouts.Together or Shouts.Nice or Shouts.Again => Pose.Cheer,
        _ => Pose.Auto,
    };

    /// <summary>站了 <paramref name="still"/> 秒時該畫休息的哪一格，還沒到時間就是 null。</summary>
    private static (int Row, int Frame)? Resting(int look, float still)
    {
        int step = still < RestAfter ? -1 : (int)((still - RestAfter) % RestEvery * 6);
        return step >= 0 && step < Rests[look].Length ? (7, Rests[look][step]) : null;
    }

    /// <summary>不在對局裡的角色：先做一次 <paramref name="pose"/>（剛換裝扮時是勝利動作），再回到待機。</summary>
    /// <param name="dye">沒指定就是職業原本的衣服。</param>
    /// <param name="suit">穿名家裝。</param>
    public static void DrawFigure(CanvasItem c, Profession job, bool suit, Color? dye, Vector2 feet, float since, Pose pose = Pose.Cheer)
    {
        (int row, int frame) = Acting(pose, since) ?? Resting(Look(job, suit), since) ?? (0, (int)(since * 4) % 4);
        c.DrawTextureRectRegion(dye is { } color ? Sheet(job, suit, color) : Skins[Look(job, suit)], new(feet - new Vector2(Cell / 2, FootY), Cell, Cell), new(frame * Cell, row * Cell, Cell, Cell));
        if (row == 12) DrawSweat(c, feet, 1, since);
    }

    /// <summary>放大兩倍的影子，給戲台的皮影戲用。腳底對準 <paramref name="feet"/>。</summary>
    public static void DrawShade(CanvasItem c, Profession job, int row, int frame, Vector2 feet, bool left, Color ink) =>
        c.DrawTextureRectRegion(Skins[(int)job], new(feet.Round() - new Vector2(Cell, FootY * 2), left ? -Cell * 2 : Cell * 2, Cell * 2), new(frame * Cell, row * Cell, Cell, Cell), ink);

    /// <summary>選職業用的半身像，取待機第一格。</summary>
    /// <param name="player">對局中的玩家編號，衣服會換成他的顏色。</param>
    public static AtlasTexture Portrait(Profession p, int? player = null, bool suit = false) => new() { Atlas = player is { } id ? Sheet(p, id) : Skins[Look(p, suit)], Region = new(8, 4, 32, 36) };

    private static readonly Texture2D Portraits = Load("characters/portraits");
    /// <summary>職業的立繪：全身大圖，腳底貼著底邊，每格 96x96；下面一排是名家裝。</summary>
    public static AtlasTexture Standing(Profession p, bool suit = false) => new() { Atlas = Portraits, Region = new((int)p * 96, suit ? 96 : 0, 96, 96) };

    public static AtlasTexture Icon(Item item) => new() { Atlas = Items, Region = new((int)item * 16, 0, 16, 16) };

    /// <summary>名單用的小頭像。</summary>
    public static AtlasTexture Head(Profession p) => new() { Atlas = Skins[(int)p], Region = new(15, 9, 18, 16) };

    /// <summary>讓半身像動起來：<paramref name="cheer"/> 是選定後過了幾秒，先做一次勝利動作，再回到待機呼吸；<paramref name="dazed"/> 則是被炸暈。</summary>
    /// <param name="job">給了職業，久了就會做那個職業的休息動作。</param>
    public static void AnimatePortrait(AtlasTexture portrait, float cheer, bool dazed = false, Profession? job = null, bool suit = false)
    {
        int step = (int)(cheer * 9);
        (int row, int frame) = dazed ? (3, 2 + (int)(cheer * 8) % 3) : step < 7 ? (6, step) : (job is { } own ? Resting(Look(own, suit), cheer) : null) ?? (0, (int)(cheer * 4) % 4);
        portrait.Region = new(8 + frame * Cell, 4 + row * Cell, 32, 36);
    }

    public static void DrawItem(CanvasItem c, Item item, Vector2 center, Color? tint = null, Color? rim = null)
    {
        Rect2 to = new((center - new Vector2(8, 8)).Round(), new(16, 16)), from = new((int)item * 16, 0, 16, 16);
        if (rim is { } color) c.DrawTextureRectRegion(ItemRims, to, from, color);
        c.DrawTextureRectRegion(Items, to, from, tint);
    }

    public static void DrawHead(CanvasItem c, Profession p, int id, Vector2 center) =>
        c.DrawTextureRectRegion(Sheet(p, id), new(center - new Vector2(9, 8), 18, 16), new(15, 9, 18, 16));

    /// <param name="foot">盆底中心。</param>
    public static void DrawBowl(CanvasItem c, Vector2 foot, float alpha = 1) =>
        c.DrawTexture(Bowl, (foot - new Vector2(12, 22)).Round(), new(1, 1, 1, alpha));

    public static AtlasTexture Icon(Trick trick) => new() { Atlas = Tricks, Region = new((int)trick * 16, 0, 16, 16) };

    /// <param name="trick"><see cref="Trick.None"/> 畫福袋。</param>
    /// <param name="angle">順時針轉幾度；只用 90 的倍數，像素才不會變形。</param>
    public static void DrawTrick(CanvasItem c, Trick trick, Vector2 center, Color? tint = null, Color? rim = null, float angle = 0)
    {
        c.DrawSetTransform(center.Round(), Mathf.DegToRad(angle));
        Rect2 to = new(-8, -8, 16, 16), from = new((int)trick * 16, 0, 16, 16);
        if (rim is { } color) c.DrawTextureRectRegion(TrickRims, to, from, color);
        c.DrawTextureRectRegion(Tricks, to, from, tint);
        c.DrawSetTransform(Vector2.Zero);
    }

    /// <param name="foot">擺飾底部中心；懸掛物則是頂部中心。</param>
    /// <summary>擺飾在圖集裡的格子。</summary>
    public static Rect2 CellOf(Prop prop) => new((int)prop % 8 * 32, (int)prop / 8 * 32, 32, 32);

    /// <param name="from">只畫圖上從第幾列開始的 <paramref name="rows"/> 列。</param>
    public static void DrawProp(CanvasItem c, Prop prop, Vector2 foot, bool hanging = false, int from = 0, int rows = 32)
    {
        c.DrawTextureRectRegion(Scenery, new Rect2(foot + new Vector2(-16, (hanging ? 0 : -32) + from), new(32, rows)),
            new Rect2(CellOf(prop).Position + new Vector2(0, from), new(32, rows)), new Color(1, 1, 1, .5f)); // 半透明退到背景，不和角色搶視線
    }
}
