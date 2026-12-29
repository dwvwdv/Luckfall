using System.IO.Compression;
using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>
/// 切到別的程式時打到一半的單機對局。手機常在背景把遊戲收掉，下次打開要能接著打。
/// 同樣的種子加上同樣的按鍵，會打出一模一樣的對局，所以只存這兩樣，打開時從頭快轉回來。
/// </summary>
/// <param name="Arena">內建場地是空白，其他存場地代碼。</param>
/// <param name="Daily">今日場地是哪一天的。</param>
/// <param name="Gift">朋友畫的場地，「重新開始」要留在同一張。</param>
public sealed record Interrupted(string Map, string Arena, int Players, Profession Profession, BotLevel Level, Twist Twist, int Seconds, ulong Seed, bool Teamed, bool OnTrail)
{
    public string? Daily { get; init; }
    public bool Gift { get; init; }
    public Weather Sky { get; init; }
    /// <summary>這一局絕活學會或練熟了沒；存檔裡的次數已經加過，快轉時看不出來。</summary>
    public string Learned { get; init; } = "";
    public bool Skilled { get; init; }
    public Buttons[] Pressed { get; init; } = [];
    /// <summary>最後一刻的樣子。接回來的對局對不上就不能用。</summary>
    public string Ending { get; init; } = "";
    /// <summary>同一版存的才能接，規則一改就會打出不同的結果。</summary>
    public bool Fresh { get; private init; } = true;

    private const string Path = "user://interrupted.cfg", Part = "match";
    private static string Release => $"{Updater.Version}/{Wire.Version}";

    public static string Look(MatchSnapshot s) => $"{s.Tick}:{string.Join('/', s.Players.Select(p => $"{p.Luck},{BitConverter.SingleToInt32Bits(p.Pos.X)},{BitConverter.SingleToInt32Bits(p.Pos.Y)}"))}";

    /// <summary>找不到這張場地時是 null。</summary>
    public ArenaMap? Place => Arena == "" ? Maps.All.FirstOrDefault(m => m.Name == Map) : ArenaDraft.FromCode(Arena)?.Build();

    public bool Save()
    {
        using var packed = new MemoryStream();
        using (var zip = new DeflateStream(packed, CompressionLevel.Fastest, leaveOpen: true)) zip.Write([.. Pressed.Select(b => (byte)b)]);
        var file = new ConfigFile();
        void Put(string key, Variant value) => file.SetValue(Part, key, value);
        Put("release", Release);
        Put("map", Map);
        Put("arena", Arena);
        Put("players", Players);
        Put("profession", (int)Profession);
        Put("level", (int)Level);
        Put("twist", (int)Twist);
        Put("seconds", Seconds);
        // ConfigFile 只有有號整數，種子用滿 64 位元
        Put("seed", Seed.ToString());
        Put("teamed", Teamed);
        Put("trail", OnTrail);
        Put("daily", Daily ?? "");
        Put("gift", Gift);
        Put("sky", (int)Sky);
        Put("learned", Learned);
        Put("skilled", Skilled);
        Put("pressed", Convert.ToBase64String(packed.ToArray()));
        Put("ending", Ending);
        return file.Store(Path);
    }

    public static Interrupted? Load()
    {
        var file = new ConfigFile();
        if (!Godot.FileAccess.FileExists(Path) || file.Load(Path) != Error.Ok) return null;
        Variant Get(string key, Variant other) => file.GetValue(Part, key, other);
        int Number(string key) => Get(key, 0).AsInt32();
        string Words(string key) => Get(key, "").AsString();
        bool Yes(string key) => Get(key, false).AsBool();
        try
        {
            using var zip = new DeflateStream(new MemoryStream(Convert.FromBase64String(Words("pressed"))), CompressionMode.Decompress);
            using var plain = new MemoryStream();
            zip.CopyTo(plain);
            return new(Words("map"), Words("arena"), Number("players"), (Profession)Number("profession"), (BotLevel)Number("level"), (Twist)Number("twist"), Number("seconds"), ulong.Parse(Words("seed")), Yes("teamed"), Yes("trail"))
            {
                Daily = Words("daily") is { Length: > 0 } day ? day : null,
                Gift = Yes("gift"),
                Sky = (Weather)Number("sky"),
                Learned = Words("learned"),
                Skilled = Yes("skilled"),
                Pressed = [.. plain.ToArray().Select(b => (Buttons)b)],
                Ending = Words("ending"),
                Fresh = Words("release") == Release,
            };
        }
        catch (Exception e) when (e is FormatException or OverflowException or InvalidDataException) { return null; }
    }

    public static void Delete()
    {
        if (Godot.FileAccess.FileExists(Path)) DirAccess.RemoveAbsolute(Path);
    }
}
