using Godot;

namespace Luckfall.Client;

/// <summary>記得好友上次叫什麼。對方改名後說一聲，之後一陣子在他的戰績頁寫著原本的名字，才認得出是誰。</summary>
public static class KnownNames
{
    private const string Path = "user://names.cfg", Now = "now", Was = "was", When = "when";
    private const long KeepSeconds = 30 * 86400;
    private static ConfigFile? _file;

    private static ConfigFile File
    {
        get
        {
            if (_file == null) (_file = new()).Load(Path);
            return _file;
        }
    }

    /// <summary>和上次的名字比，有人改名就回傳要說的話；第一次見到的人只記下來。</summary>
    public static string? Renamed(Friend[] friends)
    {
        List<string> told = [];
        bool changed = false;
        foreach (Friend f in friends.Where(f => f.State == "friend"))
        {
            string old = File.GetValue(Now, f.Id, "").AsString();
            if (old == f.Name) continue;
            changed = true;
            File.SetValue(Now, f.Id, f.Name);
            if (old == "") continue;
            // 短時間內改好幾次時，留著最早認得的那個；改回原名就當作沒改過
            string first = Former(f.Id) ?? old;
            File.SetValue(Was, f.Id, first == f.Name ? "" : first);
            File.SetValue(When, f.Id, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            told.Add($"{old} 改名叫 {f.Name}");
        }
        if (changed) File.Store(Path);
        // 只寫一位，紙牌放不下更多；其他人在各自的戰績頁看得到
        return told.Count switch { 0 => null, 1 => told[0], _ => $"{told[0]}（共 {told.Count} 位改名）" };
    }

    /// <summary>最近一個月內改過名的好友原本叫什麼，沒改過是 null。</summary>
    public static string? Former(string id) =>
        File.GetValue(Was, id, "").AsString() is { Length: > 0 } was && DateTimeOffset.UtcNow.ToUnixTimeSeconds() - File.GetValue(When, id, 0).AsInt64() < KeepSeconds ? was : null;
}
