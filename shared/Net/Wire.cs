using System.Globalization;
using System.Text;

namespace Luckfall.Shared;

public enum MessageKind : byte { Hello = 1, Input, Ready, Pick, Room, Say, Evict, Chat, Side, Arena, Watch, Vote, Rest, Attire, Deal, Stroll, Welcome = 32, Reject, Lobby, MatchStart, Snapshot, Events, Roster, Said, Again, Chatted, Yard }

public enum RejectReason : byte 
{
    WrongVersion = 1, Full, BadToken,
    /// <summary>被房主請出房間。</summary>
    Evicted,
    /// <summary>自己或同一個網路的人剛被請離，還不能進這間房。</summary>
    Barred,
    /// <summary>同一個帳號在另一台裝置進了這間房，座位換給那一台。</summary>
    Moved,
    /// <summary>房主關掉遊戲，或伺服器正常關閉。</summary>
    Closed,
}

/// <param name="Away">離線了而且沒有電腦代打，角色會站在原地。</param>
/// <param name="Title">戴著的稱號，見 <see cref="Titles.Worn"/>。</param>
/// <param name="Suits">用哪些職業時要穿名家裝，由低位起一個職業一個位元；和稱號一樣不查。</param>
public readonly record struct PlayerCard(string Name, Profession Profession, int Team = Teams.None, bool Away = false, int Title = 0, int Pal = 0, int Dye = 0, int Suits = 0);
/// <param name="Wins">在這間房贏過幾局。</param>
/// <param name="Title">戴著的稱號，見 <see cref="Titles.Worn"/>。</param>
/// <param name="Rest">這局先觀戰，開局不必等他。</param>
/// <param name="Id">進房時拿到的編號，不會因為有人進出而改變；等待室用它認人，見 <see cref="Stroll.Id"/>。</param>
public readonly record struct LobbySeat(string Name, Profession Profession, bool Ready, int Team = Teams.None, int Wins = 0, int Title = 0, bool Rest = false, int Dye = 0, int Pal = 0, int Suits = 0, int Id = 0);
/// <param name="Room">房號；空字串為快速配對。</param>
/// <param name="Ticket">後端簽發的票證；沒有後端時為空字串。</param>
/// <param name="Title">戴著的稱號。只是好看，伺服器不查有沒有得過。</param>
public readonly record struct HelloInfo(byte Version, ulong Token, Profession Profession, string Name, string Room, string Ticket, int Title = 0, int Pal = 0, int Dye = 0, int Suits = 0);
/// <summary>房主可以改的對局設定。</summary>
/// <param name="MapIndex">固定的地圖；null 為每局輪替。</param>
/// <param name="FillTo">開局時用電腦補到這個人數；真人比這個多時就不補。</param>
/// <param name="Bots">用電腦補滿空位；關掉時只有真人，離線的人也不由電腦代打。</param>
/// <param name="Teamed">分隊對戰，見 <see cref="Teams"/>。</param>
/// <param name="Open">朋友房也讓線上配對的陌生人加入。</param>
/// <param name="Series">系列賽打幾局，見 <see cref="SeriesLengths"/>；0 是不開。</param>
/// <param name="Redeal">分隊時，每打完一局就重新分隊。</param>
public readonly record struct RoomSettings(int? MapIndex, BotLevel BotLevel, int MatchSeconds, int FillTo = MatchSim.MaxPlayers, bool Teamed = false, bool Bots = true, bool Open = false, Twist Twist = Twist.None, int Series = 0, bool Redeal = false)
{
    /// <summary>可選的對局秒數，預設見 <see cref="MatchConfig.MatchTicks"/>。</summary>
    public static readonly IReadOnlyList<int> Lengths = [3 * 60, 5 * 60, 8 * 60, 10 * 60];

    /// <summary>系列賽可選的局數，0 是不開。</summary>
    public static readonly IReadOnlyList<int> SeriesLengths = [0, 3, 5, 7];

    /// <summary>系列賽按鈕每按一次換到的下一個局數。</summary>
    public static int NextSeries(int games) => SeriesLengths.FirstOrDefault(l => l > games);

    /// <summary>設定按鈕每按一次換到的下一個長度。</summary>
    public static int NextLength(int seconds) => Lengths.FirstOrDefault(l => l > seconds, Lengths[0]);

    /// <summary>電腦按鈕每按一次的下一個選項：三種難度，接著是不要電腦，再繞回來。</summary>
    public RoomSettings NextBots() => !Bots ? this with { Bots = true, BotLevel = BotLevel.Easy }
        : BotLevel == BotLevel.Hard ? this with { Bots = false } : this with { BotLevel = BotLevel + 1 };

    /// <summary>人數按鈕每按一次的下一個選項：個人戰 4 到 8 人，接著是分隊 2 對 2 到 4 對 4，再繞回來。</summary>
    public static (int Players, bool Teamed) NextFill(int players, bool teamed)
    {
        int next = players + (teamed ? 2 : 1);
        return next is >= MatchSim.MinPlayers and <= MatchSim.MaxPlayers ? (next, teamed) : (MatchSim.MinPlayers, players == MatchSim.MaxPlayers && !teamed);
    }
}
/// <summary>系列賽打到哪裡。伺服器排好名次才送，離線的人也在內，總冠軍才不會因為有人先走而換人。</summary>
/// <param name="Rounds">打完幾局；和 Games 相同時總冠軍已經出來。</param>
/// <param name="Games">總共幾局；0 是沒有開系列賽。</param>
/// <param name="Standings">各人累計的氣運，高的在前。</param>
public sealed record SeriesInfo(int Rounds, int Games, (string Name, int Score)[] Standings)
{
    public static readonly SeriesInfo None = new(0, 0, []);

    /// <summary>總冠軍，同分並列；還沒打完時是空的。</summary>
    public string[] Champions => Games > 0 && Rounds == Games && Standings.Length > 0 ? [.. Standings.TakeWhile(p => p.Score == Standings[0].Score).Select(p => p.Name)] : [];

    /// <summary>得到總冠軍的稱號；只有自己一個人或全部同分時不算。</summary>
    public bool Crowns(string name) => Champions is var top && top.Length < Standings.Length && top.Contains(name);
}
/// <param name="MapIndex">這一局的地圖；輪替時也會先公布。</param>
/// <param name="SecondsLeft">0 表示還沒開始倒數。</param>
/// <param name="LocalSeat">收件者自己的座位。</param>
/// <param name="FillLocked">房主不能改人數。</param>
/// <param name="CanEvict">這間房的房主可以請人離開。</param>
/// <param name="CanOpen">這間房的房主可以開放給陌生人。</param>
/// <param name="Arena">房主自己做的場地，見 <see cref="ArenaDraft.ToCode"/>；空字串表示用 MapIndex 那張。</param>
public sealed record LobbyInfo(LobbySeat[] Seats, int SecondsLeft, int MapIndex, string Room,
    RoomSettings Settings, int HostSeat, int LocalSeat, bool MapLocked, bool LengthLocked, bool FillLocked = false, bool CanEvict = false, bool CanOpen = false, string Arena = "", SeriesInfo? Series = null)
{
    public bool IsHost => LocalSeat == HostSeat;
}
/// <param name="Watching">收件者沒有下場，是跟著 LocalId 這個人觀戰。</param>
/// <param name="Arena">同 <see cref="LobbyInfo.Arena"/>。</param>
public sealed record MatchStartInfo(int LocalId, int MapIndex, PlayerCard[] Cards, bool Watching = false, string Arena = "", Twist Twist = Twist.None)
{
    /// <summary>這一局的場地。代碼讀不出來時丟例外，由收封包的地方丟棄。</summary>
    public ArenaMap BuildMap() => Arena == "" ? Maps.All[MapIndex] : ArenaDraft.FromCode(Arena)?.Build() ?? throw new InvalidDataException("看不懂的場地代碼");
}
/// <summary>伺服器快照。Own 是收件者自己的完整移動狀態，供預測回溯；AckSeq 是伺服器已套用到的輸入序號；Covered 表示這一格不是由收件者操作：電腦代打，或他在觀戰。</summary>
public sealed record SnapshotPacket(MatchSnapshot State, uint AckSeq, MotionState Own, bool Covered = false);

/// <summary>
/// 封包編碼。讀取端把所有內容都當成不可信：長度、列舉值、數量都檢查，
/// 任何不合法一律丟 <see cref="InvalidDataException"/> 或 <see cref="EndOfStreamException"/>，由呼叫端丟棄。
/// </summary>
public static class Wire
{
    public const byte Version = 72;
    public const int MaxNameLength = 8;
    public const int MaxRoomLength = 6;
    public const int InputRedundancy = 8;
    private const float PosScale = 32f, VelScale = 16f;
    private const byte RotateMaps = 255;
    private const Buttons AllButtons = (Buttons)127;

    public static byte[] Write(MessageKind kind, Action<BinaryWriter>? body = null)
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream, Encoding.UTF8);
        w.Write((byte)kind);
        body?.Invoke(w);
        w.Flush();
        return stream.ToArray();
    }

    public static (MessageKind Kind, BinaryReader Body) Open(byte[] packet)
    {
        var r = new BinaryReader(new MemoryStream(packet, false), Encoding.UTF8);
        return ((MessageKind)r.ReadByte(), r);
    }

    /// <summary>去掉控制字元、換行與頭尾空白，並限制長度。</summary>
    public static string CleanName(string? name) => CleanText(name, MaxNameLength) is { Length: > 0 } clean ? clean : "無名氏";

    /// <summary>別人寫的一行字：去掉控制字元、換行與頭尾空白，並限制長度。看不見的字和疊太多的附加符號和聊天一樣擋掉（見 Chat.Clean）。</summary>
    public static string CleanText(string? text, int max)
    {
        var clean = new StringBuilder();
        int count = 0, marks = 0;
        foreach (Rune rune in (text ?? "").Trim().EnumerateRunes())
        {
            UnicodeCategory kind = Rune.GetUnicodeCategory(rune);
            if (Rune.IsControl(rune) || kind is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned
                || Blank(rune.Value)) continue;
            marks = kind is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark ? marks + 1 : 0;
            if (marks > 2) continue;
            clean.Append(rune);
            if (++count == max) break;
        }
        // 去掉看不見的字元後，頭尾可能又露出空白
        return clean.ToString().Trim();
    }

    /// <summary>算是文字、畫出來卻一片空白的字，和一個字占三格的破折號；前者讓人沒有名字，後者會把名單撐出畫面。</summary>
    internal static bool Blank(int rune) => rune is 0x115F or 0x1160 or 0x2800 or 0x2E3A or 0x2E3B or 0x3164 or 0xFFA0;

    /// <summary>房號只留文字與數字，不分大小寫。</summary>
    public static string CleanRoom(string? room) =>
        new([.. (room ?? "").Where(char.IsLetterOrDigit).Take(MaxRoomLength).Select(char.ToUpperInvariant)]);

    private static void WriteText(BinaryWriter w, string s)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(s);
        w.Write((byte)Math.Min(bytes.Length, 255));
        w.Write(bytes, 0, Math.Min(bytes.Length, 255));
    }

    private static string ReadText(BinaryReader r)
    {
        int length = r.ReadByte();
        byte[] bytes = r.ReadBytes(length);
        if (bytes.Length != length) throw new EndOfStreamException();
        return Encoding.UTF8.GetString(bytes);
    }

    private static int ReadCount(BinaryReader r, int max)
    {
        int n = r.ReadByte();
        return n <= max ? n : throw new InvalidDataException($"數量 {n} 超過 {max}");
    }

    // ---- Client → Server ----

    public static byte[] Hello(string name, ulong token, Profession profession, string room = "", string ticket = "", int title = 0, int pal = 0, int dye = 0, int suits = 0) => Write(MessageKind.Hello, w =>
    {
        w.Write(Version);
        w.Write(token);
        w.Write((byte)profession);
        w.Write((byte)title);
        w.Write((byte)pal);
        w.Write((byte)dye);
        w.Write((byte)suits);
        WriteText(w, name);
        WriteText(w, CleanRoom(room));
        WriteText(w, ticket);
    });

    public static HelloInfo ReadHello(BinaryReader r)
    {
        byte version = r.ReadByte();
        // 版本不同時後面的格式不可信，不再往下讀
        if (version != Version) return new(version, 0, default, "", "", "");
        ulong token = r.ReadUInt64();
        Profession profession = ReadProfession(r);
        int title = ReadTitle(r), pal = ReadPal(r), dye = ReadDye(r), suits = r.ReadByte();
        return new(version, token, profession, CleanName(ReadText(r)), CleanRoom(ReadText(r)), ReadText(r), title, pal, dye, suits);
    }

    private static int ReadTitle(BinaryReader r) => ReadCount(r, Titles.Worn.Count - 1);

    /// <summary>想要的顏色，0 是都可以；總共和人數上限一樣多種。</summary>
    private static int ReadDye(BinaryReader r) => ReadCount(r, MatchSim.MaxPlayers);

    private static int ReadPal(BinaryReader r) => ReadCount(r, Pals.Names.Count - 1);

    private static Profession ReadProfession(BinaryReader r)
    {
        byte p = r.ReadByte();
        return p < Professions.All.Count ? (Profession)p : throw new InvalidDataException($"未知職業 {p}");
    }

    public static byte[] Pick(Profession profession) => Write(MessageKind.Pick, w => w.Write((byte)profession));
    public static Profession ReadPick(BinaryReader r) => ReadProfession(r);

    /// <param name="recent">由舊到新的最近幾筆輸入，重複送出以抵抗掉包。</param>
    public static byte[] Input(uint newestSeq, IReadOnlyList<Buttons> recent) => Write(MessageKind.Input, w =>
    {
        w.Write(newestSeq);
        w.Write((byte)recent.Count);
        foreach (Buttons b in recent) w.Write((byte)b);
    });

    public static (uint NewestSeq, Buttons[] Recent) ReadInput(BinaryReader r)
    {
        uint seq = r.ReadUInt32();
        var recent = new Buttons[ReadCount(r, InputRedundancy)];
        for (int i = 0; i < recent.Length; i++) recent[i] = (Buttons)r.ReadByte() & AllButtons;
        return (seq, recent);
    }

    public static byte[] Ready(bool ready) => Write(MessageKind.Ready, w => w.Write(ready));

    public static byte[] Room(RoomSettings settings) => Write(MessageKind.Room, w => WriteSettings(w, settings));
    /// <summary>對局長度與人數能不能選由房間判斷，因為伺服器可能指定了特殊的值。</summary>
    public static RoomSettings ReadRoom(BinaryReader r) => ReadSettings(r);

    public static byte[] Say(int line) => Write(MessageKind.Say, w => w.Write((byte)line));
    public static int ReadSay(BinaryReader r)
    {
        byte line = r.ReadByte();
        return line < Shouts.Lines.Count ? line : throw new InvalidDataException($"未知喊話 {line}");
    }

    private static void WriteSettings(BinaryWriter w, RoomSettings s)
    {
        w.Write((byte)(s.MapIndex ?? RotateMaps));
        w.Write((byte)s.BotLevel);
        w.Write((ushort)s.MatchSeconds);
        w.Write((byte)s.FillTo);
        w.Write(s.Teamed);
        w.Write(s.Bots);
        w.Write(s.Open);
        w.Write((byte)s.Twist);
        w.Write((byte)s.Series);
        w.Write(s.Redeal);
    }

    private static RoomSettings ReadSettings(BinaryReader r)
    {
        byte map = r.ReadByte(), level = r.ReadByte();
        if (map != RotateMaps && map >= Maps.All.Count || level >= BotTuning.All.Count) throw new InvalidDataException("房間設定不合法");
        return new(map == RotateMaps ? null : map, (BotLevel)level, r.ReadUInt16(), r.ReadByte(), r.ReadBoolean(), r.ReadBoolean(), r.ReadBoolean(), ReadTwist(r), ReadSeries(r), r.ReadBoolean());
    }

    private static int ReadSeries(BinaryReader r) => r.ReadByte() is var games && RoomSettings.SeriesLengths.Contains(games) ? games : throw new InvalidDataException($"系列賽不能打 {games} 局");

    private static Twist ReadTwist(BinaryReader r) => (Twist)ReadCount(r, Twists.All.Count - 1);

    private static int ReadTeam(BinaryReader r)
    {
        byte team = r.ReadByte();
        return team < Teams.Names.Count ? team : throw new InvalidDataException($"未知隊伍 {team}");
    }

    /// <summary>分隊對戰時換隊。</summary>
    public static byte[] Watch(int player) => Write(MessageKind.Watch, w => w.Write((byte)player));
    public static int ReadWatch(BinaryReader r, int players) => r.ReadByte() is var id && id < players ? id : throw new InvalidDataException($"沒有第 {id} 位玩家");

    /// <summary>在大廳選擇先觀戰或改回下場；按準備或「再來一局」也會改回下場。</summary>
    public static byte[] Rest(bool rest) => Write(MessageKind.Rest, w => w.Write(rest));

    /// <summary>在大廳換裝扮：稱號、跟班、想要的顏色與名家裝，編號同 <see cref="Hello"/>。</summary>
    public static byte[] Attire(int title, int pal, int dye, int suits) => Write(MessageKind.Attire, w => { w.Write((byte)title); w.Write((byte)pal); w.Write((byte)dye); w.Write((byte)suits); });
    public static (int Title, int Pal, int Dye, int Suits) ReadAttire(BinaryReader r) => (ReadTitle(r), ReadPal(r), ReadDye(r), r.ReadByte());

    /// <summary>結算時投票選下一張場地，內容是第幾個候選。</summary>
    public static byte[] Vote(int choice) => Write(MessageKind.Vote, w => w.Write((byte)choice));
    public static int ReadVote(BinaryReader r) => r.ReadByte() is var choice && choice < Ballot.Choices ? choice : throw new InvalidDataException($"沒有第 {choice} 個候選");

    /// <summary>房主把下場的人重新抽成兩隊，沒有內容。</summary>
    public static byte[] Deal() => Write(MessageKind.Deal, _ => { });
    public static byte[] Side(int team) => Write(MessageKind.Side, w => w.Write((byte)team));
    public static int ReadSide(BinaryReader r) => ReadTeam(r) is not Teams.None and var team ? team : throw new InvalidDataException("沒有選隊伍");

    /// <summary>場地代碼的長度上限；最大的場地塞滿亂數圖塊也不到九百。</summary>
    public const int MaxArenaCode = 1200;
    /// <summary>房主改用自己做的場地；空字串表示不用了。</summary>
    public static byte[] Arena(string code) => Write(MessageKind.Arena, w => WriteCode(w, code));
    public static string ReadArena(BinaryReader r) => ReadCode(r);

    private static void WriteCode(BinaryWriter w, string code)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(code);
        if (bytes.Length > MaxArenaCode) throw new ArgumentException("場地代碼太長");
        w.Write((ushort)bytes.Length);
        w.Write(bytes);
    }

    private static string ReadCode(BinaryReader r)
    {
        int length = r.ReadUInt16();
        if (length > MaxArenaCode) throw new InvalidDataException("場地代碼太長");
        byte[] bytes = r.ReadBytes(length);
        if (bytes.Length != length) throw new EndOfStreamException();
        return Encoding.ASCII.GetString(bytes);
    }

    /// <summary>用名字指定，同一間房裡不會重複；座位編號在送達前可能已經有人離開而改變。</summary>
    public static byte[] Evict(string name) => Write(MessageKind.Evict, w => WriteText(w, name));
    public static string ReadEvict(BinaryReader r) => ReadText(r);

    public static byte[] Chat(string text) => Write(MessageKind.Chat, w => WriteText(w, Shared.Chat.Clean(text)));
    public static string ReadChat(BinaryReader r) => Shared.Chat.Clean(ReadText(r));

    // ---- Server → Client ----

    public static byte[] Chatted(ChatLine line) => Write(MessageKind.Chatted, w => { w.Write((byte)line.Seat); WriteText(w, line.Name); WriteText(w, line.Text); });
    public static ChatLine ReadChatted(BinaryReader r)
    {
        int seat = r.ReadByte();
        // 名字由伺服器給，重名時會加上編號而超過平常的長度，所以不能用 CleanName 截短
        return new(Shared.Chat.Clean(ReadText(r)), seat <= ChatLine.Server ? seat : throw new InvalidDataException("座位不合法"), Shared.Chat.Clean(ReadText(r)));
    }

    public static byte[] Welcome(ulong token) => Write(MessageKind.Welcome, w => w.Write(token));
    public static byte[] Reject(RejectReason reason) => Write(MessageKind.Reject, w => w.Write((byte)reason));

    public static byte[] Lobby(LobbyInfo info) => Write(MessageKind.Lobby, w =>
    {
        w.Write((byte)info.SecondsLeft);
        w.Write((byte)info.MapIndex);
        WriteText(w, info.Room);
        WriteSettings(w, info.Settings);
        w.Write(info.MapLocked);
        w.Write(info.LengthLocked);
        w.Write(info.FillLocked);
        w.Write(info.CanEvict);
        w.Write(info.CanOpen);
        WriteCode(w, info.Arena);
        w.Write((byte)info.HostSeat);
        w.Write((byte)info.LocalSeat);
        w.Write((byte)info.Seats.Length);
        foreach (LobbySeat s in info.Seats) { WriteText(w, s.Name); w.Write((byte)s.Profession); w.Write(s.Ready); w.Write((byte)s.Team); w.Write((byte)s.Wins); w.Write((byte)s.Title); w.Write(s.Rest); w.Write((byte)s.Dye); w.Write((byte)s.Pal); w.Write((byte)s.Suits); w.Write((ushort)s.Id); }
        WriteSeriesInfo(w, info.Series ?? SeriesInfo.None);
    });

    public static LobbyInfo ReadLobby(BinaryReader r)
    {
        int seconds = r.ReadByte(), map = r.ReadByte();
        if (map >= Maps.All.Count) throw new InvalidDataException("未知的地圖");
        string room = CleanRoom(ReadText(r));
        RoomSettings settings = ReadSettings(r);
        bool mapLocked = r.ReadBoolean(), lengthLocked = r.ReadBoolean(), fillLocked = r.ReadBoolean(), canEvict = r.ReadBoolean(), canOpen = r.ReadBoolean();
        string arena = ReadCode(r);
        int host = r.ReadByte(), local = r.ReadByte();
        var seats = new LobbySeat[ReadCount(r, MatchSim.MaxPlayers)];
        for (int i = 0; i < seats.Length; i++) seats[i] = new(ReadText(r), ReadProfession(r), r.ReadBoolean(), ReadTeam(r), r.ReadByte(), ReadTitle(r), r.ReadBoolean(), ReadDye(r), ReadPal(r), r.ReadByte(), r.ReadUInt16());
        if (host >= seats.Length || local >= seats.Length) throw new InvalidDataException("座位不合法");
        return new(seats, seconds, map, room, settings, host, local, mapLocked, lengthLocked, fillLocked, canEvict, canOpen, arena, ReadSeriesInfo(r));
    }

    private static void WriteSeriesInfo(BinaryWriter w, SeriesInfo s)
    {
        w.Write((byte)s.Rounds);
        w.Write((byte)s.Games);
        w.Write((byte)s.Standings.Length);
        foreach ((string name, int score) in s.Standings) { WriteText(w, name); w.Write((ushort)score); }
    }

    private static SeriesInfo ReadSeriesInfo(BinaryReader r)
    {
        int rounds = r.ReadByte(), games = ReadSeries(r);
        var standings = new (string, int)[ReadCount(r, MatchSim.MaxPlayers)];
        for (int i = 0; i < standings.Length; i++) standings[i] = (ReadText(r), r.ReadUInt16());
        return new(rounds, games, standings);
    }

    /// <summary>自己在等待室裡的樣子；伺服器知道是誰送的，不必帶編號。</summary>
    public static byte[] Stroll(Stroll s) => Write(MessageKind.Stroll, w => WriteStroll(w, s));

    public static Stroll ReadStroll(BinaryReader r, int id) => new(id, ReadPos(r), ReadVel(r), r.ReadSByte(), r.ReadBoolean());

    private static void WriteStroll(BinaryWriter w, Stroll s)
    {
        WritePos(w, s.Pos);
        WriteVel(w, s.Vel);
        w.Write(s.Facing);
        w.Write(s.OnGround);
    }

    /// <summary>等待室裡每個人的樣子，連自己的也在裡面。</summary>
    public static byte[] Yard(IReadOnlyCollection<Stroll> strolls) => Write(MessageKind.Yard, w =>
    {
        w.Write((byte)strolls.Count);
        foreach (Stroll s in strolls) { w.Write((ushort)s.Id); WriteStroll(w, s); }
    });

    public static Stroll[] ReadYard(BinaryReader r)
    {
        var strolls = new Stroll[ReadCount(r, MatchSim.MaxPlayers)];
        for (int i = 0; i < strolls.Length; i++) strolls[i] = Shared.Yard.Clamp(ReadStroll(r, r.ReadUInt16()));
        return strolls;
    }

    public static byte[] MatchStart(MatchStartInfo info) => Write(MessageKind.MatchStart, w =>
    {
        w.Write((byte)info.LocalId);
        w.Write((byte)info.MapIndex);
        w.Write(info.Watching);
        w.Write((byte)info.Twist);
        WriteCode(w, info.Arena);
        WriteCards(w, info.Cards);
    });

    public static MatchStartInfo ReadMatchStart(BinaryReader r)
    {
        int id = r.ReadByte(), map = r.ReadByte();
        bool watching = r.ReadBoolean();
        Twist twist = ReadTwist(r);
        string arena = ReadCode(r);
        PlayerCard[] cards = ReadRoster(r);
        if (id >= cards.Length || map >= Maps.All.Count) throw new InvalidDataException("對局資訊不合法");
        return new(id, map, cards, watching, arena, twist);
    }

    /// <summary>對局中有人接手電腦座位，名單改變。</summary>
    public static byte[] Roster(PlayerCard[] cards) => Write(MessageKind.Roster, w => WriteCards(w, cards));

    /// <summary>結算時誰要再來一局：每個角色為 true（已準備）、false（還沒按）或 null（電腦或不在線），以及各自在這間房贏過幾局。後面接著下一張場地的候選與票數，不投票時是空的，最後是系列賽。</summary>
    public static byte[] Again((bool? Ready, int Wins)[] players, (int Map, int Votes)[] ballot, SeriesInfo series) => Write(MessageKind.Again, w =>
    {
        w.Write((byte)players.Length);
        foreach ((bool? ready, int wins) in players) { w.Write(ready switch { null => (byte)0, false => (byte)1, true => (byte)2 }); w.Write((byte)wins); }
        w.Write((byte)ballot.Length);
        foreach ((int map, int votes) in ballot) { w.Write((byte)map); w.Write((byte)votes); }
        WriteSeriesInfo(w, series);
    });
    public static ((bool? Ready, int Wins)[] Players, (int Map, int Votes)[] Ballot, SeriesInfo Series) ReadAgain(BinaryReader r)
    {
        var players = new (bool?, int)[ReadCount(r, MatchSim.MaxPlayers)];
        for (int i = 0; i < players.Length; i++)
            players[i] = (r.ReadByte() switch { 0 => (bool?)null, 1 => false, 2 => true, var x => throw new InvalidDataException($"未知的準備狀態 {x}") }, r.ReadByte());
        var ballot = new (int Map, int Votes)[ReadCount(r, Ballot.Choices)];
        for (int i = 0; i < ballot.Length; i++)
        {
            ballot[i] = (r.ReadByte(), r.ReadByte());
            if (ballot[i].Map >= Maps.All.Count) throw new InvalidDataException("未知的地圖");
        }
        return (players, ballot, ReadSeriesInfo(r));
    }

    public static byte[] Said(Shout shout) => Write(MessageKind.Said, w => { w.Write((byte)shout.PlayerId); w.Write((byte)shout.Line); });
    public static Shout ReadSaid(BinaryReader r) => new(r.ReadByte(), ReadSay(r));

    private static void WriteCards(BinaryWriter w, PlayerCard[] cards)
    {
        w.Write((byte)cards.Length);
        foreach (PlayerCard c in cards) { WriteText(w, c.Name); w.Write((byte)c.Profession); w.Write((byte)c.Team); w.Write(c.Away); w.Write((byte)c.Title); w.Write((byte)c.Pal); w.Write((byte)c.Dye); w.Write((byte)c.Suits); }
    }

    public static PlayerCard[] ReadRoster(BinaryReader r)
    {
        var cards = new PlayerCard[ReadCount(r, MatchSim.MaxPlayers)];
        for (int i = 0; i < cards.Length; i++) cards[i] = new(ReadText(r), ReadProfession(r), ReadTeam(r), r.ReadBoolean(), ReadTitle(r), ReadPal(r), ReadDye(r), r.ReadByte());
        return cards;
    }

    public static byte[] Snapshot(MatchSnapshot s, uint ack, in MotionState own, bool covered = false)
    {
        MotionState o = own;
        return Write(MessageKind.Snapshot, w =>
        {
            w.Write(s.Tick);
            w.Write((byte)s.Phase);
            w.Write((ushort)s.CountdownLeft);
            w.Write((ushort)s.TicksLeft);
            w.Write(s.PendingNatural.HasValue);
            if (s.PendingNatural is { } p) WritePos(w, p);
            w.Write((byte)s.Players.Length);
            foreach (PlayerView v in s.Players)
            {
                WritePos(w, v.Pos);
                WriteVel(w, v.Vel);
                w.Write((byte)((v.Facing > 0 ? 1 : 0) | (v.OnGround ? 2 : 0) | (v.Stunned ? 4 : 0) | (v.Protected ? 8 : 0) | (v.Warded ? 16 : 0) | (v.Rolling ? 32 : 0) | (int)v.Trick << 6));
                w.Write((ushort)Math.Min(v.Luck, ushort.MaxValue));
                w.Write((ushort)v.HitsLanded);
                w.Write((ushort)v.HitsTaken);
                w.Write((ushort)Math.Min(v.Collected, ushort.MaxValue));
                w.Write(v.Slowed);
            }
            w.Write((byte)s.Bombs.Length);
            foreach (BombView b in s.Bombs)
            {
                w.Write((ushort)b.Id);
                w.Write((byte)(b.OwnerId | (int)b.Trick << 4));
                WritePos(w, b.Pos);
                w.Write((byte)Math.Clamp(b.Fuse, 0, 255));
            }
            w.Write((ushort)s.Orbs.Length);
            // 混戰時地上會有上百顆，佔快照的大半。編號由小到大，只記差距；位置精確到四分之一像素
            int last = 0;
            foreach (OrbView v in s.Orbs)
            {
                w.Write7BitEncodedInt(v.Id - last);
                last = v.Id;
                int at = Quarter(v.Pos.X) | Quarter(v.Pos.Y) << 12;
                w.Write((ushort)at);
                w.Write((byte)(at >> 16));
                w.Write7BitEncodedInt(v.Value);
                // 只有快消失時的閃爍需要剩餘時間
                w.Write((byte)(Math.Min(v.Life, 127) | (v.Natural ? 128 : 0)));
            }
            w.Write((byte)s.Zones.Length);
            foreach (ZoneView z in s.Zones)
            {
                w.Write((ushort)z.Id);
                w.Write((byte)z.OwnerId);
                WritePos(w, z.Pos);
                w.Write((byte)Math.Clamp(z.TicksLeft, 0, 255));
            }
            w.Write((byte)s.Bags.Length);
            foreach (BagView b in s.Bags) { w.Write((ushort)b.Id); WritePos(w, b.Pos); w.Write((byte)Math.Min(b.Life, 255)); }
            // 有人抱著時不必寫位置，跟著他走
            w.Write((byte)(s.Bowl is not { } bowl ? NoBowl : bowl.HolderId < 0 ? LooseBowl : bowl.HolderId));
            if (s.Bowl is { HolderId: < 0 } loose) WritePos(w, loose.Pos);
            w.Write((byte)s.Decoys.Length);
            foreach (DecoyView d in s.Decoys)
            {
                w.Write((ushort)d.Id);
                w.Write((byte)(d.OwnerId | (d.Facing > 0 ? 16 : 0) | (d.OnGround ? 32 : 0) | (d.Slowed ? 64 : 0)));
                WritePos(w, d.Pos);
                WriteVel(w, d.Vel);
                w.Write((ushort)d.TicksLeft);
            }
            w.Write((byte)s.Traps.Length);
            foreach (TrapView t in s.Traps) { w.Write((ushort)t.Id); w.Write((byte)(t.OwnerId | (t.Armed ? 16 : 0))); WritePos(w, t.Pos); }
            w.Write((byte)s.Works.Length);
            foreach (WorkView v in s.Works)
            {
                w.Write((ushort)v.Id);
                w.Write((byte)(v.OwnerId | (int)v.Site.Kind << 4));
                w.Write((sbyte)v.Site.X); w.Write((sbyte)v.Site.Y); w.Write(v.Site.Cells);
                w.Write((byte)Math.Clamp(v.TicksLeft, 0, 255));
            }
            w.Write(s.Fallen);
            w.Write(ack);
            w.Write(covered);
            w.Write(o.Pos.X); w.Write(o.Pos.Y); w.Write(o.Vel.X); w.Write(o.Vel.Y);
            w.Write(o.Facing); w.Write(o.OnGround); w.Write(o.Coyote); w.Write(o.JumpBuffer);
            w.Write(o.DropThrough); w.Write(o.Stun); w.Write((byte)o.Prev);
            w.Write((byte)o.Profession); w.Write(o.SpeedPercent); w.Write(o.SkillCooldown); w.Write(o.Roll); w.Write(o.SkillBuffer); w.Write(o.Slow);
        });
    }

    public static SnapshotPacket ReadSnapshot(BinaryReader r, IReadOnlyList<PlayerCard> cards)
    {
        int tick = r.ReadInt32();
        var phase = (MatchPhase)r.ReadByte();
        if (phase > MatchPhase.Finished) throw new InvalidDataException("未知階段");
        int countdown = r.ReadUInt16(), left = r.ReadUInt16();
        Vec2? pending = r.ReadBoolean() ? ReadPos(r) : null;
        var players = new PlayerView[ReadCount(r, MatchSim.MaxPlayers)];
        if (players.Length != cards.Count) throw new InvalidDataException("玩家數不符");
        for (int i = 0; i < players.Length; i++)
        {
            Vec2 pos = ReadPos(r), vel = ReadVel(r);
            byte f = r.ReadByte();
            players[i] = new(i, cards[i].Name, pos, vel, (sbyte)((f & 1) != 0 ? 1 : -1), (f & 2) != 0, (f & 4) != 0, (f & 8) != 0, (f & 16) != 0, (f & 32) != 0, cards[i].Profession,
                r.ReadUInt16(), r.ReadUInt16(), r.ReadUInt16(), r.ReadUInt16(), (Trick)(f >> 6), cards[i].Team, cards[i].Away, r.ReadBoolean());
        }
        var bombs = new BombView[r.ReadByte()];
        for (int i = 0; i < bombs.Length; i++)
        {
            int id = r.ReadUInt16();
            byte from = r.ReadByte();
            if (from >> 4 >= Tricks.Names.Count) throw new InvalidDataException("未知的爆竹種類");
            bombs[i] = new(id, from & 15, ReadPos(r), r.ReadByte(), (Trick)(from >> 4));
        }
        var orbs = new OrbView[r.ReadUInt16()];
        for (int i = 0, id = 0; i < orbs.Length; i++)
        {
            id += ReadPacked(r);
            int at = r.ReadUInt16() | r.ReadByte() << 16;
            int value = ReadPacked(r);
            byte f = r.ReadByte();
            orbs[i] = new(id, new((at & 4095) / 4f, (at >> 12) / 4f), value, (f & 128) != 0, f & 127);
        }
        var zones = new ZoneView[r.ReadByte()];
        for (int i = 0; i < zones.Length; i++) zones[i] = new(r.ReadUInt16(), r.ReadByte(), ReadPos(r), r.ReadByte());
        var bags = new BagView[r.ReadByte()];
        for (int i = 0; i < bags.Length; i++) bags[i] = new(r.ReadUInt16(), ReadPos(r), r.ReadByte());
        byte holder = r.ReadByte();
        if (holder is not (NoBowl or LooseBowl) && holder >= players.Length) throw new InvalidDataException("聚寶盆的主人不在場上");
        BowlView? bowl = holder == NoBowl ? null : holder == LooseBowl ? new(-1, ReadPos(r)) : new(holder, players[holder].Pos);
        var decoys = new DecoyView[r.ReadByte()];
        for (int i = 0; i < decoys.Length; i++)
        {
            int id = r.ReadUInt16();
            byte f = r.ReadByte();
            if ((f & 15) >= players.Length) throw new InvalidDataException("分身沒有主人");
            decoys[i] = new(id, f & 15, ReadPos(r), ReadVel(r), (sbyte)((f & 16) != 0 ? 1 : -1), (f & 32) != 0, r.ReadUInt16(), (f & 64) != 0);
        }
        var traps = new TrapView[r.ReadByte()];
        for (int i = 0; i < traps.Length; i++)
        {
            int id = r.ReadUInt16();
            byte f = r.ReadByte();
            if ((f & 15) >= players.Length) throw new InvalidDataException("蠱罐沒有主人");
            traps[i] = new(id, f & 15, ReadPos(r), (f & 16) != 0);
        }
        var works = new WorkView[r.ReadByte()];
        for (int i = 0; i < works.Length; i++)
        {
            int id = r.ReadUInt16();
            byte f = r.ReadByte();
            if ((f & 15) >= players.Length || f >> 4 > (int)WorkKind.Gap) throw new InvalidDataException("看不懂的木作");
            works[i] = new(id, f & 15, new((WorkKind)(f >> 4), r.ReadSByte(), r.ReadSByte(), r.ReadByte()), r.ReadByte());
        }
        byte fallen = r.ReadByte();
        uint ack = r.ReadUInt32();
        bool covered = r.ReadBoolean();
        var own = new MotionState
        {
            Pos = new(r.ReadSingle(), r.ReadSingle()), Vel = new(r.ReadSingle(), r.ReadSingle()),
            Facing = r.ReadSByte(), OnGround = r.ReadBoolean(), Coyote = r.ReadByte(), JumpBuffer = r.ReadByte(),
            DropThrough = r.ReadByte(), Stun = r.ReadByte(), Prev = (Buttons)r.ReadByte(),
            Profession = ReadProfession(r), SpeedPercent = r.ReadByte(), SkillCooldown = r.ReadUInt16(), Roll = r.ReadByte(), SkillBuffer = r.ReadByte(), Slow = r.ReadByte(),
        };
        return new(new()
        {
            Tick = tick, Phase = phase, CountdownLeft = countdown, TicksLeft = left, PendingNatural = pending,
            Players = players, Bombs = bombs, Orbs = orbs, Zones = zones, Bags = bags, Bowl = bowl, Decoys = decoys, Traps = traps, Works = works, Fallen = fallen,
            SkillCooldown = own.SkillCooldown,
        }, ack, own, covered);
    }

    public static byte[] Events(int tick, IReadOnlyList<GameEvent> events) => Write(MessageKind.Events, w =>
    {
        w.Write(tick);
        w.Write((byte)events.Count);
        foreach (GameEvent e in events)
        {
            w.Write((byte)e.Kind);
            WritePos(w, e.Pos);
            w.Write((sbyte)e.PlayerId);
            w.Write((sbyte)e.OtherId);
            w.Write((ushort)Math.Min(e.Amount, ushort.MaxValue));
        }
    });

    public static (int Tick, GameEvent[] Events) ReadEvents(BinaryReader r)
    {
        int tick = r.ReadInt32();
        var events = new GameEvent[r.ReadByte()];
        for (int i = 0; i < events.Length; i++)
            events[i] = new((EventKind)r.ReadByte(), ReadPos(r), r.ReadSByte(), r.ReadSByte(), r.ReadUInt16());
        return (tick, events);
    }

    private static int ReadPacked(BinaryReader r)
    {
        try { return r.Read7BitEncodedInt(); }
        catch (FormatException e) { throw new InvalidDataException("數字太長", e); }
    }

    /// <summary>12 位元，最大 1023.75 像素，比任何場地都大。</summary>
    private static int Quarter(float v) => Math.Clamp((int)MathF.Round(v * 4), 0, 4095);

    private const byte NoBowl = 255, LooseBowl = 254;
    private static void WritePos(BinaryWriter w, Vec2 p)
    {
        w.Write((ushort)Math.Clamp(MathF.Round(p.X * PosScale), 0, ushort.MaxValue));
        w.Write((ushort)Math.Clamp(MathF.Round(p.Y * PosScale), 0, ushort.MaxValue));
    }
    private static Vec2 ReadPos(BinaryReader r) => new(r.ReadUInt16() / PosScale, r.ReadUInt16() / PosScale);
    private static void WriteVel(BinaryWriter w, Vec2 v)
    {
        w.Write((short)Math.Clamp(v.X * VelScale, short.MinValue, short.MaxValue));
        w.Write((short)Math.Clamp(v.Y * VelScale, short.MinValue, short.MaxValue));
    }
    private static Vec2 ReadVel(BinaryReader r) => new(r.ReadInt16() / VelScale, r.ReadInt16() / VelScale);
}
