using Godot;

namespace Luckfall.Client;

/// <summary>
/// 存在本機的後端位址與裝置編號。編號等同密碼，和一般設定分開放，玩家分享設定檔時才不會連帳號一起給人。
/// </summary>
public sealed class AccountFile
{
    private const string Path = "user://account.cfg";
    private const string LocalUrl = "http://127.0.0.1:7350";
    public string Url { get; private set; } = LocalUrl;
    /// <summary>沒有人指定過後端在哪裡。</summary>
    public bool Unconfigured => Url == LocalUrl;
    public string DeviceId { get; set; } = NewDeviceId();
    private bool _temporary;
    /// <summary>上次提醒綁定信箱時打了幾場。</summary>
    private int _reminded;
    /// <summary>用過的其他伺服器各自的裝置編號，換回去時帳號還在。</summary>
    private Godot.Collections.Dictionary<string, string> _others = [];

    public static string NewDeviceId() => Guid.NewGuid().ToString();

    /// <summary>不讀也不存檔的一次性帳號，供自動測試在同一台電腦開多個客戶端。</summary>
    public static AccountFile Temporary(string url) => new() { Url = url, _temporary = true };

    /// <summary>改連另一台伺服器。每台各用自己的裝置編號，否則別台的主人能拿它登入你原本的帳號。</summary>
    /// <param name="typed">可以只填網域，會補上 https://。</param>
    public void MoveTo(string typed)
    {
        string url = typed.Trim().TrimEnd('/');
        if (url == "") return;
        if (!url.Contains("://")) url = "https://" + url;
        if (url == Url) return;
        _others[Url] = DeviceId;
        DeviceId = _others.TryGetValue(url, out string? known) ? known : NewDeviceId();
        _others.Remove(url);
        Url = url;
        _reminded = 0;
    }

    /// <summary>沒綁信箱的帳號累積了戰績就該提醒，但不要每次都說：第 5 場一次，之後場數變成四倍才再說。</summary>
    public bool ShouldRemind(int matches)
    {
        if (matches < Math.Max(5, _reminded * 4)) return false;
        _reminded = matches;
        Save();
        return true;
    }

    public static AccountFile Load()
    {
        var file = new ConfigFile();
        var a = new AccountFile();
        if (file.Load(Path) != Error.Ok) { a.Url = Bundled(); a.Save(); return a; }
        a.Url = file.GetValue("backend", "url", a.Url).AsString();
        if (a.Unconfigured) a.Url = Bundled();
        a._others = file.GetValue("backend", "others", a._others).AsGodotDictionary<string, string>();
        a._reminded = file.GetValue("backend", "reminded", 0).AsInt32();
        string id = file.GetValue("backend", "device", "").AsString();
        if (Guid.TryParse(id, out _)) a.DeviceId = id; else a.Save();
        return a;
    }

    /// <summary>執行檔旁的 server.cfg 可以指定預設後端，發給朋友的版本就不用各自輸入。</summary>
    private static string Bundled()
    {
        var file = new ConfigFile();
        return file.Load(OS.GetExecutablePath().GetBaseDir().PathJoin("server.cfg")) == Error.Ok ? file.GetValue("backend", "url", LocalUrl).AsString() : LocalUrl;
    }

    public void Save()
    {
        if (_temporary) return;
        var file = new ConfigFile();
        file.SetValue("backend", "url", Url);
        file.SetValue("backend", "device", DeviceId);
        if (_reminded > 0) file.SetValue("backend", "reminded", _reminded);
        if (_others.Count > 0) file.SetValue("backend", "others", _others);
        file.Save(Path);
    }
}
