using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>
/// 同一個帳號在別台裝置上的成績：稱號、生涯、單機最高氣運與闖關。每台裝置只上傳自己的數字，讀的時候才合起來：
/// 次數相加、紀錄取最高，所以不會重複算，也不會互相蓋掉。正在闖的那一輪與今日場地留在各自的裝置上。
/// 自己畫的場地也各存一份，在編輯器的「換底稿」拿得到別台的。
/// 只有可能在兩台裝置上登入的帳號才同步：綁了信箱，或用代碼登入過另一台。
/// </summary>
public static class Elsewhere
{
    private const string Path = "user://elsewhere.cfg", Me = "me", Drawn = "arenas", Daily = "今日", Owner = "account";
    private const ulong RetryMsec = 60_000, RefreshMsec = 10 * 60_000;
    private static readonly (string File, string[] Sections)[] Kept =
        [("career", ["total", "played", "won"]), ("solo", ["total", "best", "beaten", "feat"]), ("titles", ["earned"]), ("trail", ["total"])];

    private static readonly ConfigFile Store = Open();
    private static string _sent = "";
    private static ulong _next;
    private static bool _busy;

    /// <summary>別台裝置上自己畫的場地，這台已經有的不算。</summary>
    public static ArenaDraft[] Arenas()
    {
        string[] here = ArenaStore.Codes();
        return [.. Store.GetValue(Me, Drawn, System.Array.Empty<string>()).AsStringArray().Except(here).Select(ArenaDraft.FromCode).OfType<ArenaDraft>()];
    }

    /// <summary>別台裝置加起來的次數。</summary>
    public static int Sum(string file, string section, string key) => Each(file, section, key).Sum();

    /// <summary>別台裝置最高的紀錄，都沒有就是 <paramref name="none"/>。</summary>
    public static int Most(string file, string section, string key, int none = 0) => Each(file, section, key).DefaultIfEmpty(none).Max();

    private static IEnumerable<int> Each(string file, string section, string key)
    {
        string name = $"{file}/{section}/{key}";
        return Store.GetSections().Where(s => s != Me && Store.HasSectionKey(s, name)).Select(s => Store.GetValue(s, name).AsInt32());
    }

    /// <summary>送出這台的、收下別台的。常常呼叫也沒關係，沒有新成績時十分鐘才問一次。</summary>
    /// <param name="ahead">馬上會有另一台登入，還只有一台也先送。</param>
    public static async void Sync(BackendClient backend, CancellationToken cancel, bool ahead = false)
    {
        if (_busy || backend.Profile is not { } profile) return;
        string who = $"{backend.Url} {backend.UserId}";
        // 換了帳號就先把上一個帳號別台的成績與場地清掉；新帳號不必同步時也一樣，否則一直留著算進這個帳號
        string was = Store.GetValue(Me, Owner, "").AsString();
        if (was != who)
        {
            if (was != "")
            {
                foreach (string old in Store.GetSections().Where(s => s != Me)) Store.EraseSection(old);
                Store.SetValue(Me, Drawn, System.Array.Empty<string>());
            }
            Store.SetValue(Me, Owner, who);
            Store.Store(Path);
        }
        if (!ahead && profile.Email == "" && profile.Devices < 2) return;
        // 換了帳號要馬上問；不然先看時間，不必每次都讀檔
        bool same = _sent.StartsWith(who + "\n");
        if (same && Time.GetTicksMsec() < _next) return;
        Dictionary<string, int> mine = Mine();
        string[] arenas = ArenaStore.Codes();
        string now = $"{who}\n{string.Join('\n', mine.Select(p => $"{p.Key}={p.Value}").Concat(arenas))}";
        if (now == _sent && Time.GetTicksMsec() < _next + RefreshMsec - RetryMsec) return;
        _busy = true;
        (_sent, _next) = (now, Time.GetTicksMsec() + RetryMsec);
        try
        {
            var others = await backend.Progress(Device(), mine, cancel);
            // 整批換掉，換過帳號才不會留著上一個帳號的
            foreach (string old in Store.GetSections().Where(s => s != Me)) Store.EraseSection(old);
            foreach (var (device, values) in others)
                foreach (var (name, value) in values) Store.SetValue(device, name, value);
            if (!same) Store.SetValue(Me, Drawn, System.Array.Empty<string>());
            Store.Store(Path);
            // 後端還沒更新時只有這一步會失敗，成績已經存好
            Store.SetValue(Me, Drawn, await backend.Arenas(Device(), arenas, cancel));
            Store.Store(Path);
        }
        // 在背後做的事，伺服器還沒更新或連不上都不打擾玩家，晚點再試
        catch (Exception e) when (e is BackendException or OperationCanceledException) { }
        finally { _busy = false; }
    }

    private static Dictionary<string, int> Mine()
    {
        var all = new Dictionary<string, int>();
        foreach (var (name, sections) in Kept)
        {
            var file = new ConfigFile();
            if (file.Load($"user://{name}.cfg") != Error.Ok) continue;
            foreach (string section in sections.Where(file.HasSection))
                foreach (string key in file.GetSectionKeys(section))
                    if (!key.StartsWith(Daily)) all[$"{name}/{section}/{key}"] = file.GetValue(section, key).AsInt32();
        }
        return all;
    }

    /// <summary>這台裝置在成績裡的代號。登入用的裝置編號等同密碼，不能拿來用。</summary>
    private static string Device()
    {
        if (!Store.HasSectionKey(Me, "id"))
        {
            Store.SetValue(Me, "id", Guid.NewGuid().ToString());
            // 先存再送：伺服器收下了、回覆卻沒送到時，重開後才不會用新代號把自己又算成別台
            Store.Store(Path);
        }
        return Store.GetValue(Me, "id").AsString();
    }

    private static ConfigFile Open()
    {
        var file = new ConfigFile();
        // 讀不到就當作還沒有別台
        file.Load(Path);
        return file;
    }
}
