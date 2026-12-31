using Godot;

namespace Luckfall.Client;

/// <summary>
/// 存在本機的線上伺服器與各自的裝置編號。編號等同密碼，和一般設定分開放，玩家分享設定檔時才不會連帳號一起給人。
/// 每台伺服器各用一組編號，否則一台的主人能拿它登入你在別台的帳號。
/// </summary>
public sealed class AccountFile
{
    private const string Path = "user://account.cfg";
    private const string LocalUrl = "http://127.0.0.1:7350";
    /// <summary>官方伺服器，沒有選過別台的人就連這裡。從原始碼執行時是 null：開發與自動測試不該在上面留下帳號。</summary>
    private static readonly string? Official = OS.HasFeature("editor") ? null : "https://luckfall.lazyrhythm.com";
    public string Url { get; private set; } = LocalUrl;
    public string DeviceId { get; private set; } = NewDeviceId();
    /// <summary>沒有人指定過伺服器在哪裡。</summary>
    public bool Unconfigured => Url == LocalUrl && !_known.ContainsKey(LocalUrl);
    private bool _temporary;
    /// <summary>登入過的伺服器與那裡的裝置編號。連不上的網址不會留在這裡。</summary>
    private Godot.Collections.Dictionary<string, string> _known = [];
    /// <summary>各台伺服器的名字，以及看過的公告。</summary>
    private Godot.Collections.Dictionary<string, string> _names = [], _notices = [];
    /// <summary>執行檔旁的 server.cfg 指定的伺服器，沒有就是 null。</summary>
    private static readonly string? Bundled = ReadBundled();
    private static string Default => Bundled ?? Official ?? LocalUrl;
    /// <summary>上次提醒綁定信箱時打了幾場。</summary>
    private int _reminded;

    public static string NewDeviceId() => Guid.NewGuid().ToString();

    /// <summary>不讀也不存檔的一次性帳號，供自動測試在同一台電腦開多個客戶端。</summary>
    public static AccountFile Temporary(string url) => new() { Url = url, _temporary = true };

    /// <summary>可以選的伺服器：登入過的、server.cfg 指定的、官方的，以及現在這台。順序固定，換來換去時位置不會跳。</summary>
    public IEnumerable<string> Servers => _known.Keys.Concat(new[] { Bundled, Official }.OfType<string>()).Concat(Unconfigured ? (string[])[] : [Url]).Distinct().Order(StringComparer.Ordinal);

    /// <summary>整理成固定寫法，同一台才不會因為大小寫或結尾的斜線被當成兩台；只填網域會補上 https://。看不懂時是 null。</summary>
    public static string? Clean(string typed)
    {
        string text = typed.Trim();
        if (!text.Contains("://")) text = "https://" + text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out Uri? uri) || uri.Scheme is not ("http" or "https") || uri.Host == "") return null;
        return $"{uri.Scheme}://{uri.Host}{(uri.IsDefaultPort ? "" : $":{uri.Port}")}";
    }

    /// <summary>給人看的寫法：https 是常態，不必寫出來。</summary>
    public static string Show(string url) => url.StartsWith("https://") ? url["https://".Length..] : url;

    /// <summary>登入資料會不會在網路上被看到；自己這台電腦不算。</summary>
    public static bool IsExposed(string url) => new Uri(url) is { Scheme: "http", IsLoopback: false };

    /// <summary>改用另一台。登入成功後由 <see cref="Confirm"/> 記住，打錯或暫時連不上的網址不會取代原本的。</summary>
    public void MoveTo(string url)
    {
        if (url == Url) return;
        bool first = Unconfigured;
        (Url, DeviceId, _reminded) = (url, _known.TryGetValue(url, out string? known) ? known : NewDeviceId(), 0);
        // 原本就沒有伺服器可用，先記下來，下次不必重打
        if (first) Save();
    }

    /// <summary>這台取的名字，沒有就是空白。</summary>
    public string NameOf(string url) => _names.TryGetValue(url, out string? name) ? name : url == Official ? "官方伺服器" : "";

    /// <summary>登入成功，記住這台、這組編號與它的名字。</summary>
    /// <returns>還沒看過的公告；沒有就是 null。</returns>
    public string? Confirm(ServerCard card)
    {
        bool news = card.Notice != (_notices.TryGetValue(Url, out string? seen) ? seen : "");
        if (_known.TryGetValue(Url, out string? id) && id == DeviceId && _saved == Url && !news && card.Name == NameOf(Url)) return null;
        _known[Url] = DeviceId;
        Note(_names, card.Name);
        Note(_notices, card.Notice);
        Save();
        return news && card.Notice != "" ? card.Notice : null;
    }

    private void Note(Godot.Collections.Dictionary<string, string> notes, string text)
    {
        if (text == "") notes.Remove(Url); else notes[Url] = text;
    }

    /// <summary>這台改用另一個帳號。</summary>
    public void ChangeAccount(string deviceId)
    {
        (DeviceId, _known[Url]) = (deviceId, deviceId);
        Save();
    }

    /// <summary>在那台登入過的裝置編號；沒登入過是 null。只能送給那台。</summary>
    public string? DeviceAt(string url) => _known.TryGetValue(url, out string? id) ? id : null;

    /// <summary>官方與 server.cfg 指定的會一直在清單上，現在這台要先換走。</summary>
    public bool CanForget(string url) => url != Url && url != Bundled && url != Official;

    /// <summary>忘掉一台伺服器。那裡的帳號沒綁信箱的話就登不回去了。</summary>
    public void Forget(string url)
    {
        _known.Remove(url);
        _names.Remove(url);
        _notices.Remove(url);
        // 還沒登入成功的伺服器不能因此變成預設
        if (_temporary) return;
        var file = new ConfigFile();
        file.Load(Path);
        if (file.GetValue("backend", "url", "").AsString() == url) { Save(); return; }
        file.SetValue("backend", "others", _known);
        file.Store(Path, durable: true);
    }

    /// <summary>沒綁信箱的帳號累積了戰績就該提醒，但不要每次都說：第 5 場一次，之後場數變成四倍才再說。</summary>
    public bool ShouldRemind(int matches)
    {
        if (matches < Math.Max(5, _reminded * 4)) return false;
        _reminded = matches;
        Save();
        return true;
    }

    private string _saved = "";

    /// <summary>檔案在、讀不到，卻不是內容壞了。</summary>
    private static bool Busy(Error loaded) => loaded is not (Error.Ok or Error.ParseError or Error.FileCorrupt or Error.FileUnrecognized or Error.FileNotFound or Error.FileEof) && Godot.FileAccess.FileExists(Path);

    public static AccountFile Load()
    {
        var file = new ConfigFile();
        var a = new AccountFile();
        Error loaded = file.Load(Path);
        // 防毒軟體或另一個遊戲視窗正開著檔案時一時打不開，等一下再試；這時不是壞了，不能換成新帳號
        for (int i = 0; i < 3 && Busy(loaded); i++) { OS.DelayMsec(150); loaded = file.Load(Path); }
        if (Busy(loaded))
        {
            GD.PushWarning("帳號檔暫時打不開，這次先不存，原本的留著");
            (a.Url, a._temporary) = (Default, true);
            return a;
        }
        if (loaded != Error.Ok)
        {
            // 讀不懂的那份留著，沒綁信箱的人還有機會從裡面找回編號
            // 已經留過一份就不蓋掉：第二次壞掉的多半是後來那個新帳號，原本的帳號在第一份裡
            if (Godot.FileAccess.FileExists(Path) && !Godot.FileAccess.FileExists(Path + ".bad")) DirAccess.CopyAbsolute(Path, Path + ".bad");
            a.Url = Default;
            a.Save();
            return a;
        }
        foreach (var (url, saved) in file.GetValue("backend", "others", a._known).AsGodotDictionary<string, string>())
            if (Clean(url) is { } known && Guid.TryParse(saved, out _)) a._known[known] = saved;
        a.Url = a._saved = Clean(file.GetValue("backend", "url", LocalUrl).AsString()) ?? LocalUrl;
        a._names = file.GetValue("backend", "names", a._names).AsGodotDictionary<string, string>();
        a._notices = file.GetValue("backend", "notices", a._notices).AsGodotDictionary<string, string>();
        a._reminded = file.GetValue("backend", "reminded", 0).AsInt32();
        string id = file.GetValue("backend", "device", "").AsString();
        bool usable = Guid.TryParse(id, out _);
        if (usable) a.DeviceId = id;
        bool untried = file.GetValue("backend", "untried", false).AsBool(), moved = a.Unconfigured && Default != LocalUrl;
        // 還沒選過伺服器的人，之後拿到 server.cfg 或有了官方伺服器也會用上。1.0.7 以前在 server.cfg 那台用的就是檔案裡這組編號
        if (moved)
        {
            (a.Url, untried) = (Default, Bundled == null);
            if (a._known.TryGetValue(a.Url, out string? device)) a.DeviceId = device;
        }
        // 1.0.7 以前沒把現在這台放進清單；不補上的話，換走後就找不回這個帳號
        if (!a.Unconfigured && !untried) a._known.TryAdd(a.Url, a.DeviceId);
        if (moved || !usable) a.Save();
        return a;
    }

    /// <summary>執行檔旁的 server.cfg 可以指定預設的伺服器，發給朋友的版本就不用各自輸入。</summary>
    private static string? ReadBundled()
    {
        var file = new ConfigFile();
        return file.Load(OS.GetExecutablePath().GetBaseDir().PathJoin("server.cfg")) == Error.Ok ? Clean(file.GetValue("backend", "url", "").AsString()) : null;
    }

    private void Save()
    {
        if (_temporary) return;
        var file = new ConfigFile();
        file.SetValue("backend", "url", _saved = Url);
        file.SetValue("backend", "device", DeviceId);
        // 還沒在這台登入過，之後第一次登入時才不會被當成帳號不見了
        if (!_known.ContainsKey(Url)) file.SetValue("backend", "untried", true);
        if (_reminded > 0) file.SetValue("backend", "reminded", _reminded);
        if (_known.Count > 0) file.SetValue("backend", "others", _known);
        if (_names.Count > 0) file.SetValue("backend", "names", _names);
        if (_notices.Count > 0) file.SetValue("backend", "notices", _notices);
        file.Store(Path, durable: true);
    }
}
