using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>一個版本值得告訴玩家的新東西。出版時在 <see cref="All"/> 最前面加一筆；只有修正的版本不必加。</summary>
/// <param name="Maps">新場地的名稱，會畫出縮圖。</param>
public sealed record News(string Version, string[] Maps, (string Title, string[] Lines)[] Topics)
{
    /// <summary>新的職業，會站出來亮相，還能直接看示範。</summary>
    public Profession[] Jobs { get; init; } = [];

    /// <summary>八個職業穿著名家裝一起亮相。</summary>
    public bool Suits { get; init; }

    private static readonly News[] All =
    [
        new("1.0.16", [],
        [
            ("立繪", ["八個職業與名家裝都有立繪，到「玩法」的「職業」頁看圖鑑"]),
            Handheld.Is ? ("手機", ["單機打到一半切出去，再打開按「繼續」就能接著打"]) : ("同一台電腦", ["線上房間最多四個人一起進，打到一半按 Esc 也能加入"]),
            ("線上", ["「線上配對」直接連官方伺服器；打到一半也能邀請好友"]),
            ("還有", ["結算多一頁「炸點」，看這局在哪裡炸中人、在哪裡中招"]),
        ]),
        new("1.0.15", [],
        [
            ("新玩法", ["夜黑風高：只看得見身邊的人；聚寶盆：抱著就一直生財"]),
            Handheld.Is ? ("手機", ["推圓盤碰到螢幕邊緣，不會再停住或突然暫停"]) : ("同一台電腦", ["大廳按「加入 2P」，兩個人一起進朋友的線上房間"]),
            ("名家裝", ["每個職業多一套衣服，奪運 10 次就能穿，先到「裝扮」試穿"]),
        ]) { Suits = true },
        new("1.0.14", [],
        [
            ("跟班與動作", ["六隻新跟班：用更夫、蠱師、木匠各打完 10 局就有一隻", "開打前、時辰到時互相作揖；喊「恭喜發財」也會拱手"]),
            ("和朋友玩", ["分隊時房主按「重新分隊」，一鍵把大家重新抽成兩隊", "打開「每局換隊友」，每打完一局就自動換組"]),
            ("聽聽看", ["市集、戲台這些熱鬧的場地，換上嗩吶與鑼鼓的新曲子"]),
            .. Handheld.Is ? [("手機", (string[])["操作鈕能拖到順手的位置：設定裡按「操作鈕」", "和朋友約好的時間可以記到行事曆，遊戲沒開也會提醒", "設定裡的「省電」每秒畫 30 格，手機比較不燙"])] : Array.Empty<(string, string[])>(),
        ]) { Pals = [11, 12, 13, 14, 15, 16] },
        new("1.0.13", [],
        [
            ("三個新職業", ["更夫：回到三秒前站的地方，炸到之前就溜了", "蠱師：種下對手看不到的毒菇，踩中會慢 3 秒", "木匠：立牆、搭台、拆平台，自己改地形"]),
            ("還有", ["新玩法「抽籤上陣」：每局抽一個職業，沒人知道會是誰", "玩法選「每局不同」就一局換一種；電腦的職業也每局不同", "「看示範」裡按「自己試試」，每一招都能親手練"]),
        ]) { Jobs = [Profession.NightWatchman, Profession.GuWitch, Profession.Carpenter] },
        new("1.0.12", [],
        [
            ("每天都有", ["主頁的「今日差事」每天三件，集章換小風車與月兔", "按主頁的角色牌換裝扮；他站久會休息，下水會游泳"]),
            ("和朋友玩", ["觀戰的人也能按喊話鍵替場上的人加油", "新玩法「花炮大會」：人人手上隨時有特殊爆竹", Handheld.Is ? "點朋友傳來的連結，直接打開遊戲進房或加好友" : "同一個網路的房主離開了，留下的人按一下就能接著開", "朋友開的房間打到一半閃退，再打開遊戲能回到原位"]),
            ("回頭看", ["稱號簿的「最近對局」：最近 12 局能整局重看，還能換人看", "結算的「走勢」標出你漲最多與跌最多的那一下"]),
        ]),
        new("1.0.11", ["雲海"],
        [
            ("場地與職業", ["雲海的雲台每隔幾秒會散開，自己畫場地也能放", "皮影師：花 2 氣運放出分身，會跑也會替你撿氣運", "對手看不出哪個是真的，炸到假的只會撲空"]),
            // 手機沒有多人同機
            Handheld.Is
                ? ("朋友房與手機", ["好友房能打 3、5 或 7 局的系列賽，總冠軍拿稱號「獨占鰲頭」", "喊話自己挑句子；稱號簿的「裝扮」選顏色、帶跟班", "手機有新版時，在遊戲裡就能下載並安裝"])
                : ("和朋友玩", ["新的「多人同機」：最多四個人用同一台電腦玩", "好友房能打 3、5 或 7 局的系列賽，總冠軍拿稱號「獨占鰲頭」", "喊話自己挑句子；稱號簿的「裝扮」選顏色、帶跟班"]),
            ("單機", ["每張場地都有一招「絕活」，使出來就在縮圖蓋章", "白天的場地有時是月夜；天候也能自己挑", "主頁的「玩法」多了示範，職業與機關都演給你看"]),
        ]),
        new("1.0.10", ["竹林", "除夕", "龍宮", "溫泉"],
        [
            ("單機", ["新的「闖關」：三炷香，連過九關", "「全新」場地每局現排，喜歡的可以留下來", "「今日」場地每天換一張，和好友比誰拿得多"]),
            ("和朋友玩", ["等朋友時可以先練習，坐滿了也能先觀戰", "開房能選玩法與自己畫的場地，打完投票選下一張", "和好友約幾點來，主選單會提醒"]),
            ("留念", ["「存成圖片」會附上最精彩一炸的動圖", "結算看得到氣運走勢，得過的稱號可以戴上給朋友看"]),
        ]),
    ];

    /// <summary>目前版本裡最新的一筆；還沒出版的不算，都沒有就是空的。</summary>
    /// <summary>新跟班的編號，畫成一排。</summary>
    public int[] Pals { get; init; } = [];

    public static News? Latest { get; } = All.FirstOrDefault(n => !Newer(n.Version, Updater.Version));

    /// <summary>上次開遊戲之後才有的。</summary>
    /// <param name="seen">上次開遊戲時的版本；空字串是還沒開始記錄的舊版。</param>
    public bool Since(string seen) => seen == "" || Newer(Version, seen);

    private static bool Newer(string a, string b) =>
        System.Version.TryParse(a, out var x) && System.Version.TryParse(b, out var y) && x > y;
}

/// <summary>更新後第一次開到主頁時顯示這一版的新東西，之後按版本號可以再看。</summary>
public partial class NewsMenu(News news) : Panel
{
    private Action _close = null!;
    private readonly List<AtlasTexture> _portraits = [];
    private readonly List<(TextureRect Picture, int Pal)> _pals = [];
    private float _time;
    /// <summary>新職業輪流做一次勝利動作，每人幾秒。</summary>
    private const float Turn = 1.6f;

    public NewsMenu() : this(News.Latest!) { }

    public override void _Ready()
    {
        _close = Ui.Cover(this);
        VBoxContainer box = Ui.Screen(this, .6f);
        box.AddThemeConstantOverride("separation", 10);
        box.AddChild(Ui.Centered($"{news.Version} 的新東西", 48, Palette.Cinnabar));
        if (news.Jobs.Length > 0)
        {
            HBoxContainer cast = Ui.Row([.. news.Jobs.Select(p => Star(p, false))]);
            cast.AddThemeConstantOverride("separation", 48);
            box.AddChild(cast);
        }
        if (news.Suits)
        {
            HBoxContainer cast = Ui.Row([.. Enum.GetValues<Profession>().Select(p => Star(p, true))]);
            cast.AddThemeConstantOverride("separation", 10);
            box.AddChild(cast);
        }
        if (news.Pals.Length > 0)
        {
            HBoxContainer flock = Ui.Row([.. news.Pals.Select(Pet)]);
            flock.AddThemeConstantOverride("separation", 24);
            box.AddChild(flock);
        }
        HBoxContainer body = Ui.Row();
        body.AddThemeConstantOverride("separation", 32);
        // 超過兩張就縮小排成兩欄，不然按鈕會被擠出畫面
        bool many = news.Maps.Length > 2;
        var maps = new GridContainer { Columns = many ? 2 : 1, SizeFlagsVertical = SizeFlags.ShrinkCenter };
        maps.AddThemeConstantOverride("h_separation", 16);
        maps.AddThemeConstantOverride("v_separation", 12);
        foreach (ArenaMap map in news.Maps.Select(name => Maps.All.First(m => m.Name == name)))
        {
            var cell = new VBoxContainer();
            var thumb = new MapCard.Thumb(many ? 3 : 4);
            thumb.Show(map);
            cell.AddChild(thumb);
            cell.AddChild(Ui.Centered($"新場地：{map.Name}", 24, Palette.Ink));
            maps.AddChild(cell);
        }
        if (news.Maps.Length > 0) body.AddChild(maps);
        // 手機的畫面比較寬，主題多就排成兩欄
        var topics = new GridContainer { Columns = Handheld.Is && news.Topics.Length > 3 ? 2 : 1 };
        topics.AddThemeConstantOverride("h_separation", 40);
        topics.AddThemeConstantOverride("v_separation", 16);
        foreach (var (title, lines) in news.Topics)
        {
            var topic = new VBoxContainer();
            topic.AddThemeConstantOverride("separation", 6);
            topic.AddChild(Ui.Text(title, 36, Palette.Cinnabar));
            foreach (string line in lines) topic.AddChild(Ui.Text(line, 24, Palette.Ink));
            topics.AddChild(topic);
        }
        body.AddChild(topics);
        box.AddChild(body);
        Button done = Ui.Button("知道了", () => _close());
        box.AddChild(news.Jobs.Length > 0 ? Ui.Row(done, Ui.Button("看示範", () => AddChild(new DemoMenu(news.Jobs[0])))) : Ui.Row(done));
        done.GrabFocus();
    }

    private VBoxContainer Star(Profession job, bool suit)
    {
        AtlasTexture portrait = Art.Portrait(job, suit: suit);
        _portraits.Add(portrait);
        var star = new VBoxContainer();
        star.AddThemeConstantOverride("separation", 4);
        star.AddChild(Ui.Plate(Ui.Picture(portrait, 3), "inset", 10));
        star.AddChild(Ui.Centered(job.Info().Name, 24, Palette.Ink));
        return star;
    }

    private VBoxContainer Pet(int pal)
    {
        TextureRect picture = PalView.Picture(pal, 4);
        _pals.Add((picture, pal));
        var pet = new VBoxContainer();
        pet.AddThemeConstantOverride("separation", 2);
        pet.AddChild(Ui.Row(picture));
        pet.AddChild(Ui.Centered(Shared.Pals.Names[pal], 24, Palette.Ink));
        return pet;
    }

    public override void _Process(double delta)
    {
        _time += (float)delta;
        foreach (var (picture, pal) in _pals) PalView.Animate(picture, pal, _time);
        // 還沒輪到的人站著等
        for (int i = 0; i < _portraits.Count; i++) Art.AnimatePortrait(_portraits[i], Mathf.PosMod(_time - i * Turn, _portraits.Count * Turn));
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!PlayerInput.IsBack(e)) return;
        GetViewport().SetInputAsHandled();
        _close();
    }
}
