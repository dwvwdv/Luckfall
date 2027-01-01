using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>存在本機的玩家設定。</summary>
public sealed class Settings
{
    private const string Path = "user://settings.cfg";
    private static readonly string[] Nicknames = ["錦鯉", "香客", "福星", "貴人", "喜鵲"];
    /// <summary>沒取過名字的人各給一個，大廳裡才分得出誰是誰。</summary>
    public string PlayerName { get; set; } = $"{Nicknames[Random.Shared.Next(Nicknames.Length)]}{Random.Shared.Next(10, 100)}";
    public string Address { get; set; } = "";
    /// <summary>空白為快速配對。</summary>
    public string Room { get; set; } = "";
    /// <summary>開房間時請路由器開放外網連線。會改動路由器設定，所以預設關閉。</summary>
    public bool OpenToInternet { get; set; }
    public int PlayerCount { get; set; } = MatchSim.MaxPlayers;
    /// <summary>單機分隊對戰，也是自己開房時的初始值。</summary>
    public bool Teamed { get; set; }

    public Profession Profession { get; set; } = Profession.Commoner;
    /// <summary>幾個人用同一台電腦玩時，2P 起每個人上次選的職業。</summary>
    public Profession[] Guests { get; } = [Profession.TalismanAdept, Profession.FormationMaster, Profession.FortuneTeller];
    private static string GuestKey(int i) => i == 0 ? "partner" : $"partner{i + 2}";
    public CouchMode Couch { get; set; }

    /// <summary>單機使用的地圖編號；-1 為隨機，-2 起是自己做的場地，見 <see cref="ArenaStore.Slot"/>；<see cref="ArenaStore.Fresh"/> 是每局現排，<see cref="ArenaStore.Daily"/> 是今日場地。</summary>
    public int Map { get; set; } = -1;
    public BotLevel BotLevel { get; set; } = BotLevel.Easy;
    /// <summary>最近幾局和電腦打得順不順，見 <see cref="Client.Pace"/>。</summary>
    public Pace Pace { get; set; }
    /// <summary>單機的對局秒數，也是自己開房時的初始值。</summary>
    public int MatchSeconds { get; set; } = new MatchConfig().MatchTicks / MatchConfig.TickRate;
    /// <summary>單機的特別玩法。朋友房不沿用：選了就不列入戰績，要當場決定。</summary>
    public Twist Twist { get; set; }
    /// <summary>單機對局指定的天候；空的是每局隨機。</summary>
    public Weather? Sky { get; set; }
    /// <summary>單機選「隨機」時不想抽到的場地，記名稱。</summary>
    public HashSet<string> Skipped { get; private set; } = [];
    /// <summary>自己開的房要不要用電腦補位，記住上次在大廳的選擇。單機一定有電腦。</summary>
    public bool RoomBots { get; set; } = true;
    /// <summary>自己當房主時上次選的電腦、時間、人數與系列賽，下次開房沿用；還沒選過是空的。場地、玩法與開不開放路人每次重新決定。</summary>
    public RoomSettings? RoomRules { get; set; }
    public bool TutorialDone { get; set; }
    /// <summary>教學做到第幾步。大廳練習或上一局沒做完的，下次接著做。</summary>
    public int TutorialStep { get; set; }
    /// <summary>上次開到主頁的版本，用來判斷是不是剛更新。第一次玩的人直接算看過，什麼都是新的。</summary>
    public string Seen { get; set; } = Updater.Version;
    /// <summary>戴著的稱號，空字串是沒戴；在稱號簿裡選。</summary>
    public string Title { get; set; } = "";
    /// <summary>帶著的跟班，見 <see cref="Pals.Names"/>。</summary>
    public int Pal { get; set; }
    /// <summary>想要的顏色，<see cref="Palette.Dyes"/> 的第幾個；0 是都可以。</summary>
    public int Dye { get; set; }
    /// <summary>練到專精的職業穿名家裝；關掉就穿原本的衣服。</summary>
    public bool Suit { get; set; } = true;

    /// <summary>還在學的人先在最單純的場地和四個人打，一進場就被七個電腦圍著炸會來不及看教學。</summary>
    public bool Eased => _easing && Map == 0 && PlayerCount == EasyCount;
    /// <summary>開房時補到幾個人。替新玩家換成的四人不是自己選的，房間不沿用。</summary>
    public int RoomCount => Eased ? MatchSim.MaxPlayers : PlayerCount;
    private const int EasyCount = 4;
    private bool _offered, _easing;

    /// <summary>第一次打開單機頁時換成好上手的設定；教學做完後再打開就換回一般的，這時回傳 true。自己改過的不動。
    /// 不在教學做完的當下換，按「再來一局」才會是同樣的場地與人數。</summary>
    public bool Ease()
    {
        bool grown = TutorialDone && Eased;
        if (grown) (Map, PlayerCount) = (-1, MatchSim.MaxPlayers);
        if (TutorialDone) _easing = false;
        else if (!_offered && Map == -1 && PlayerCount == MatchSim.MaxPlayers) (Map, PlayerCount, _easing) = (0, EasyCount, true);
        _offered = true;
        return grown;
    }

    /// <summary>自己動手選了場地或人數；之後就算剛好又選回最單純的那組，也是自己的選擇，不再替他換。</summary>
    public void Chose() => _easing = false;

    /// <summary>0–1。</summary>
    public float SoundVolume { get; set; } = .8f;
    public float MusicVolume { get; set; } = .4f;
    public bool Fullscreen { get; set; }

    /// <summary>按鍵對應，格式見 <see cref="KeyMap"/>；空字串為預設。</summary>
    public string Keys { get; set; } = "";
    public string Pad { get; set; } = "";
    /// <summary>爆炸時晃動畫面；容易暈的人可以關掉。</summary>
    public bool Shake { get; set; } = true;
    /// <summary>手把震動。</summary>
    public bool Rumble { get; set; } = true;
    /// <summary>四個喊話鍵各喊哪一句，見 <see cref="Shouts.Lines"/>。</summary>
    public int[] Phrases { get; set; } = Shouts.Pick([]);
    /// <summary>螢幕操作鈕的大小，見 <see cref="TouchPad.SizeIndex"/>。</summary>
    public int PadSize { get; set; } = TouchPad.DefaultSize;
    /// <summary>慣用左手，螢幕操作鈕左右對調。</summary>
    public bool Lefty { get; set; }
    /// <summary>玩家把螢幕操作鈕搬到哪裡，見 <see cref="TouchPad.Moves"/>。</summary>
    public Vector2[] PadMoves { get; set; } = [];
    /// <summary>手機省電：每秒只畫一半的格數，見 <see cref="Handheld.SavePower"/>。</summary>
    public bool Saver { get; set; }
    /// <summary>1.0.5 以前「向上」是一個動作、拋爆竹要按上加爆竹；那時存的按鍵讀進來後由 <see cref="PlayerInput"/> 換成新的動作。</summary>
    public bool OldKeys { get; set; }

    /// <summary>設定檔可能被改壞或來自別的版本，有一項不合就全部當作沒選過。</summary>
    private static RoomSettings? ReadRules(int[] r) =>
        r.Length == 6 && r[0] is >= 0 and <= (int)BotLevel.Hard && RoomSettings.Lengths.Contains(r[1]) && r[2] is >= MatchSim.MinPlayers and <= MatchSim.MaxPlayers && RoomSettings.SeriesLengths.Contains(r[5])
            ? new(null, (BotLevel)r[0], r[1], r[2], r[3] != 0, r[4] != 0, Series: r[5]) : null;

    public static Settings Load()
    {
        var file = new ConfigFile();
        var s = new Settings();
        if (file.Load(Path) != Error.Ok) return s;
        s.PlayerName = Wire.CleanName(file.GetValue("player", "name", s.PlayerName).AsString());
        s.Address = file.GetValue("net", "address", s.Address).AsString();
        s.OpenToInternet = file.GetValue("net", "internet", false).AsBool();
        s.PlayerCount = Math.Clamp(file.GetValue("solo", "players", s.PlayerCount).AsInt32(), MatchSim.MinPlayers, MatchSim.MaxPlayers);
        s.Teamed = file.GetValue("solo", "teamed", false).AsBool() && s.PlayerCount % 2 == 0;
        s.SoundVolume = Math.Clamp(file.GetValue("audio", "sound", s.SoundVolume).AsSingle(), 0, 1);
        s.MusicVolume = Math.Clamp(file.GetValue("audio", "music", s.MusicVolume).AsSingle(), 0, 1);
        s.Fullscreen = file.GetValue("video", "fullscreen", false).AsBool();
        s.Map = Math.Clamp(file.GetValue("solo", "map", s.Map).AsInt32(), ArenaStore.Daily, Maps.All.Count - 1);
        s.BotLevel = (BotLevel)Math.Clamp(file.GetValue("solo", "level", (int)s.BotLevel).AsInt32(), 0, BotTuning.All.Count - 1);
        s.Pace = new(s.BotLevel, Math.Clamp(file.GetValue("solo", "pace", 0).AsInt32(), -9, 9));
        s.Twist = (Twist)Math.Clamp(file.GetValue("solo", "twist", 0).AsInt32(), 0, Twists.All.Count - 1);
        s.Sky = file.GetValue("solo", "sky", -1).AsInt32() is >= 0 and var sky && Enum.IsDefined((Weather)sky) ? (Weather)sky : null;
        s.Skipped = [.. file.GetValue("solo", "skipped", "").AsString().Split(',', StringSplitOptions.RemoveEmptyEntries)];
        int seconds = file.GetValue("solo", "seconds", s.MatchSeconds).AsInt32();
        if (RoomSettings.Lengths.Contains(seconds)) s.MatchSeconds = seconds;
        s.Title = file.GetValue("player", "title", "").AsString();
        s.Pal = Math.Clamp(file.GetValue("player", "pal", 0).AsInt32(), 0, Pals.Names.Count - 1);
        s.Dye = Math.Clamp(file.GetValue("player", "dye", 0).AsInt32(), 0, Palette.Dyes.Count);
        s.Suit = file.GetValue("player", "suit", true).AsBool();
        s.Seen = file.GetValue("player", "seen", "").AsString();
        s.TutorialDone = file.GetValue("player", "tutorial_done", false).AsBool();
        s.TutorialStep = file.GetValue("player", "tutorial_step", 0).AsInt32();
        // 舊版沒有記，還沒學會又正好是這組設定的就是
        s._easing = file.GetValue("solo", "easing", !s.TutorialDone && s.Map == 0 && s.PlayerCount == EasyCount).AsBool();
        // 換過一次就記下來，自己改回八個人之後重開遊戲，不會又被換成四個人
        s._offered = file.GetValue("solo", "offered", s._easing).AsBool();
        s.RoomBots = file.GetValue("net", "bots", true).AsBool();
        s.RoomRules = ReadRules(file.GetValue("net", "rules", Array.Empty<int>()).AsInt32Array());
        s.Room = Wire.CleanRoom(file.GetValue("net", "room", "").AsString());
        s.OldKeys = !file.HasSectionKey("input", "keyboard") && file.HasSectionKey("input", "keys");
        s.Keys = file.GetValue("input", s.OldKeys ? "keys" : "keyboard", "").AsString();
        s.Pad = file.GetValue("input", s.OldKeys ? "pad" : "gamepad", "").AsString();
        s.Shake = file.GetValue("video", "shake", true).AsBool();
        s.Rumble = file.GetValue("input", "rumble", true).AsBool();
        s.Phrases = Shouts.Pick(file.GetValue("input", "shouts", Array.Empty<int>()).AsInt32Array());
        s.PadSize = file.GetValue("input", "pad_size", s.PadSize).AsInt32();
        s.Lefty = file.GetValue("input", "lefty", false).AsBool();
        s.PadMoves = file.GetValue("input", "pad_moves", Array.Empty<Vector2>()).AsVector2Array();
        s.Saver = file.GetValue("video", "saver", false).AsBool();
        int job = file.GetValue("player", "profession", (int)s.Profession).AsInt32();
        if (job >= 0 && job < Professions.All.Count) s.Profession = (Profession)job;
        s.Couch = (CouchMode)Math.Clamp(file.GetValue("solo", "couch", 0).AsInt32(), 0, 4);
        for (int i = 0; i < s.Guests.Length; i++)
        {
            int guest = file.GetValue("player", GuestKey(i), (int)s.Guests[i]).AsInt32();
            if (guest >= 0 && guest < Professions.All.Count) s.Guests[i] = (Profession)guest;
        }
        return s;
    }

    public void Save()
    {
        var file = new ConfigFile();
        file.SetValue("player", "name", PlayerName);
        file.SetValue("player", "profession", (int)Profession);
        for (int i = 0; i < Guests.Length; i++) file.SetValue("player", GuestKey(i), (int)Guests[i]);
        file.SetValue("solo", "couch", (int)Couch);
        file.SetValue("player", "tutorial_done", TutorialDone);
        file.SetValue("player", "tutorial_step", TutorialStep);
        file.SetValue("player", "seen", Seen);
        file.SetValue("player", "title", Title);
        file.SetValue("player", "pal", Pal);
        file.SetValue("player", "dye", Dye);
        file.SetValue("player", "suit", Suit);
        file.SetValue("net", "address", Address);
        file.SetValue("net", "room", Room);
        file.SetValue("net", "internet", OpenToInternet);
        file.SetValue("net", "bots", RoomBots);
        if (RoomRules is { } r) file.SetValue("net", "rules", (int[])[(int)r.BotLevel, r.MatchSeconds, r.FillTo, r.Teamed ? 1 : 0, r.Bots ? 1 : 0, r.Series]);
        file.SetValue("solo", "players", PlayerCount);
        file.SetValue("solo", "teamed", Teamed);
        file.SetValue("solo", "map", Map);
        file.SetValue("solo", "level", (int)BotLevel);
        file.SetValue("solo", "pace", Pace.Level == BotLevel ? Pace.Run : 0);
        file.SetValue("solo", "seconds", MatchSeconds);
        file.SetValue("solo", "twist", (int)Twist);
        file.SetValue("solo", "sky", Sky is { } sky ? (int)sky : -1);
        file.SetValue("solo", "skipped", string.Join(',', Skipped));
        file.SetValue("solo", "easing", _easing);
        file.SetValue("solo", "offered", _offered);
        file.SetValue("audio", "sound", SoundVolume);
        file.SetValue("audio", "music", MusicVolume);
        file.SetValue("video", "fullscreen", Fullscreen);
        file.SetValue("input", "keyboard", Keys);
        file.SetValue("input", "gamepad", Pad);
        file.SetValue("input", "shouts", Phrases);
        file.SetValue("video", "shake", Shake);
        file.SetValue("input", "rumble", Rumble);
        file.SetValue("input", "pad_size", PadSize);
        file.SetValue("input", "lefty", Lefty);
        file.SetValue("input", "pad_moves", PadMoves);
        file.SetValue("video", "saver", Saver);
        file.Store(Path);
    }
}
