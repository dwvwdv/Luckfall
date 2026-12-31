using Godot;

namespace Luckfall.Client;

/// <summary>
/// 連線時還沒打完的那一場。遊戲閃退或不小心離開後，靠座位憑證回到原本的位置，不必重新配對。
/// </summary>
/// <param name="Home">當時登入的線上伺服器；1.0.7 以前存的沒有，是空白。</param>
/// <param name="Guests">坐在同一台電腦前的人各自的座位憑證，2P 在最前面。</param>
/// <param name="Room">房號，回到對局後還能邀請好友；1.0.16 以前存的沒有，是空白。</param>
public sealed record ResumeFile(string Host, int Port, ulong Token, string Cert, string Home, ulong[] Guests, string Room = "")
{
    /// <summary>朋友自己開的房間，不是線上配對的。</summary>
    public bool Direct => Cert == "";
    private const string Path = "user://resume.cfg";
    /// <summary>一場最長 10 分鐘，超過這麼久一定打完了。</summary>
    private const double KeepSeconds = 12 * 60;

    public static ResumeFile? Load()
    {
        var file = new ConfigFile();
        if (!Godot.FileAccess.FileExists(Path) || file.Load(Path) != Error.Ok) return null;
        double age = Time.GetUnixTimeFromSystem() - file.GetValue("seat", "time", 0).AsDouble();
        if (age is < 0 or > KeepSeconds || !ulong.TryParse(file.GetValue("seat", "token", "").AsString(), out ulong token)) { Delete(); return null; }
        return new(file.GetValue("seat", "host", "").AsString(), file.GetValue("seat", "port", 0).AsInt32(), token, file.GetValue("seat", "cert", "").AsString(), file.GetValue("seat", "home", "").AsString(),
            [.. file.GetValue("seat", "guests", "").AsString().Split(',').Select(s => ulong.TryParse(s, out ulong guest) ? guest : 0).Where(guest => guest != 0)],
            file.GetValue("seat", "room", "").AsString());
    }

    public void Save()
    {
        var file = new ConfigFile();
        file.SetValue("seat", "host", Host);
        file.SetValue("seat", "port", Port);
        // ConfigFile 只有有號整數，憑證用滿 64 位元
        file.SetValue("seat", "token", Token.ToString());
        file.SetValue("seat", "guests", string.Join(',', Guests));
        file.SetValue("seat", "cert", Cert);
        file.SetValue("seat", "home", Home);
        file.SetValue("seat", "room", Room);
        file.SetValue("seat", "time", Time.GetUnixTimeFromSystem());
        file.Store(Path);
    }

    public static void Delete()
    {
        if (Godot.FileAccess.FileExists(Path)) DirAccess.RemoveAbsolute(Path);
    }
}
