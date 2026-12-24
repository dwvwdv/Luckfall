using Godot;

namespace Luckfall.Client;

/// <summary>
/// 存在本機的後端位址與裝置編號。編號等同密碼，和一般設定分開放，玩家分享設定檔時才不會連帳號一起給人。
/// </summary>
public sealed class AccountFile
{
    private const string Path = "user://account.cfg";
    public string Url { get; set; } = "http://127.0.0.1:7350";
    public string DeviceId { get; set; } = NewDeviceId();
    private bool _temporary;

    public static string NewDeviceId() => Guid.NewGuid().ToString();

    /// <summary>不讀也不存檔的一次性帳號，供自動測試在同一台電腦開多個客戶端。</summary>
    public static AccountFile Temporary(string url) => new() { Url = url, _temporary = true };

    public static AccountFile Load()
    {
        var file = new ConfigFile();
        var a = new AccountFile();
        if (file.Load(Path) != Error.Ok) { a.Save(); return a; }
        a.Url = file.GetValue("backend", "url", a.Url).AsString();
        string id = file.GetValue("backend", "device", "").AsString();
        if (Guid.TryParse(id, out _)) a.DeviceId = id; else a.Save();
        return a;
    }

    public void Save()
    {
        if (_temporary) return;
        var file = new ConfigFile();
        file.SetValue("backend", "url", Url);
        file.SetValue("backend", "device", DeviceId);
        file.Save(Path);
    }
}
