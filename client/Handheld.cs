using Godot;

namespace Luckfall.Client;

/// <summary>手機與平板才有的事：瀏海、螢幕鍵盤、返回鍵與震動。</summary>
public static class Handheld
{
    /// <summary>在手機或平板上。電腦上加 --handheld 可以看手機版的介面。</summary>
    public static bool Is { get; } = OS.HasFeature("mobile") || OS.GetCmdlineUserArgs().Contains("--handheld");

    /// <summary>真的跑在安卓上。--handheld 只換介面，更新與安裝還是走電腦的那套。</summary>
    public static bool Android { get; } = OS.GetName() == "Android";

    /// <summary>左右兩側被瀏海或圓角吃掉多寬，以介面的單位計。</summary>
    public static (float Left, float Right) SafeSides(Viewport view)
    {
        int width = DisplayServer.WindowGetSize().X;
        if (!Is || width <= 0) return default;
        Rect2I safe = DisplayServer.GetDisplaySafeArea();
        // 有的系統問不到（沒有畫面時也是），當作沒有瀏海
        if (safe.Size.X <= 0) return default;
        float scale = view.GetVisibleRect().Size.X / width;
        return (Mathf.Max(0, safe.Position.X * scale), Mathf.Max(0, (width - safe.End.X) * scale));
    }

    /// <summary>省電時每秒畫 30 格，手機比較不燙。規則本來就是每秒 30 次，不影響勝負。</summary>
    public static void SavePower(bool on)
    {
        if (Is) Engine.MaxFps = on ? 30 : 0;
    }

    // 安卓 16 起，按一次返回鍵會通知兩次：按鍵一次、系統的返回一次。用滑的只有後者
    private static readonly System.Lazy<bool> BackTwice = new(() => Engine.HasSingleton("JavaClassWrapper")
        && Engine.GetSingleton("JavaClassWrapper").Call("wrap", "android.os.Build$VERSION").AsGodotObject()?.Get("SDK_INT").AsInt32() >= 36);
    private static ulong _backKeyAt;

    /// <summary>記下剛才那次返回是按鍵來的，它的兩次通知要少算一次，不然會連退兩頁，直接離開遊戲。</summary>
    public static void NoteBackKey(InputEvent e)
    {
        if (e is InputEventKey { PhysicalKeycode: Key.Back, Pressed: true, Echo: false } && BackTwice.Value) _backKeyAt = Time.GetTicksMsec();
    }

    /// <summary>系統的返回鍵當成 Esc，每一頁原本的返回與暫停就都能用。</summary>
    public static void PressBack()
    {
        ulong key = _backKeyAt;
        _backKeyAt = 0;
        if (key > 0 && Time.GetTicksMsec() - key < 1500) return;
        bool ignored = key == 0 && TouchPad.TakeStolen();
        // 自動測試看這一行
        GD.Print(ignored ? "BACK_IGNORED" : "BACK_TAKEN");
        if (ignored) return;
        foreach (bool pressed in (bool[])[true, false])
            Input.ParseInputEvent(new InputEventKey { Keycode = Key.Escape, PhysicalKeycode = Key.Escape, Pressed = pressed });
    }

    /// <summary>為了省電，安卓平常會丟掉不是專門寄給自己的封包，要先說一聲才收得到區網房間的公告。</summary>
    /// <returns>不用時要交給 <see cref="StopHearing"/>；不是安卓或拿不到時為 null。</returns>
    public static GodotObject? HearBroadcasts()
    {
        if (!Engine.HasSingleton("AndroidRuntime")) return null;
        var context = Engine.GetSingleton("AndroidRuntime").Call("getApplicationContext").AsGodotObject();
        var held = context?.Call("getSystemService", "wifi").AsGodotObject()?.Call("createMulticastLock", "luckfall").AsGodotObject();
        held?.Call("acquire");
        return held;
    }

    /// <summary>
    /// 剪貼簿的東西是不是剛複製的。安卓會把「讀了你的剪貼簿」跳出來給人看，複製很久的多半和遊戲無關，就不去讀。
    /// 看時間不算讀；電腦與查不到時間的舊手機一律當成是。
    /// </summary>
    public static bool JustCopied()
    {
        const long recent = 10 * 60 * 1000;
        if (!Engine.HasSingleton("AndroidRuntime")) return true;
        var clip = Engine.GetSingleton("AndroidRuntime").Call("getApplicationContext").AsGodotObject()?.Call("getSystemService", "clipboard").AsGodotObject();
        if (clip?.Call("getPrimaryClipDescription").AsGodotObject() is not { } about) return false;
        return !about.Call("has_java_method", "getTimestamp").AsBool() || DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - about.Call("getTimestamp").AsInt64() < recent;
    }

    /// <summary>點 luckfall:// 連結打開遊戲時的那個網址，只給一次；沒有就是 null。哪些連結會打開遊戲寫在 tools/steady_android_template.py。</summary>
    public static string? TakeLink()
    {
        const int fromHistory = 0x100000; // FLAG_ACTIVITY_LAUNCHED_FROM_HISTORY
        if (!Engine.HasSingleton("AndroidRuntime")) return null;
        if (Engine.GetSingleton("AndroidRuntime").Call("getActivity").AsGodotObject()?.Call("getIntent").AsGodotObject() is not { } intent) return null;
        string link = intent.Call("getDataString").AsString();
        if (link == "") return null;
        // 從「最近使用的程式」重新打開時，系統會把上次的連結再給一次
        bool old = (intent.Call("getFlags").AsInt32() & fromHistory) != 0;
        // 只寫 default 會變成沒有參數，清不掉
        intent.Call("setData", default(Variant));
        return old ? null : link;
    }

    /// <summary>「複製」類按鈕上寫的字：手機可以直接交給聊天軟體。</summary>
    public static string GiveLabel(string copy) => Is ? "傳給朋友" : copy;

    /// <summary>把一段文字給朋友：放進剪貼簿，手機上再打開系統的分享清單。</summary>
    public static void Give(string text)
    {
        DisplayServer.ClipboardSet(text);
        Share("text/plain", (send, _) => send.Call("putExtra", "android.intent.extra.TEXT", text));
    }

    /// <summary>把存好的圖片給朋友：打開系統的分享清單。</summary>
    public static void GiveFiles(string[] paths) => Share("image/*", (send, activity) =>
    {
        GodotObject all = JavaClassWrapper.Singleton.Wrap("java.util.ArrayList").Call("ArrayList").AsGodotObject();
        foreach (string path in paths) all.Call("add", UriOf(activity, path));
        if (paths.Length > 1) send.Call("setAction", "android.intent.action.SEND_MULTIPLE");
        if (paths.Length > 1) send.Call("putParcelableArrayListExtra", "android.intent.extra.STREAM", all);
        else send.Call("putExtra", "android.intent.extra.STREAM", all.Call("get", 0));
        send.Call("addFlags", GrantRead);
    });

    /// <summary>打開行事曆，填好一件從 <paramref name="at"/> 開始、半小時的事，由玩家自己按儲存；遊戲沒開著也會提醒。</summary>
    /// <returns>手機上沒有行事曆時為 false。</returns>
    public static bool AddToCalendar(string title, DateTimeOffset at)
    {
        if (!Engine.HasSingleton("AndroidRuntime")) return false;
        GodotObject? activity = Engine.GetSingleton("AndroidRuntime").Call("getActivity").AsGodotObject();
        // 時間要用 long 傳，直接呼叫 putExtra 分不出是哪一種整數，所以寫成網址
        string uri = "intent://com.android.calendar/events#Intent;scheme=content;action=android.intent.action.INSERT;type=vnd.android.cursor.dir/event;"
            + $"S.title={Uri.EscapeDataString(title)};l.beginTime={at.ToUnixTimeMilliseconds()};l.endTime={at.AddMinutes(30).ToUnixTimeMilliseconds()};end";
        GodotObject? add = JavaClassWrapper.Singleton.Wrap("android.content.Intent").Call("parseUri", uri, 0).AsGodotObject();
        if (activity == null || add == null) return false;
        // 印出系統讀到的內容，自動測試用它確認標題與時間；沒登入 Google 的日曆不讓人看到填好的畫面
        GD.Print($"CALENDAR {add.Call("getStringExtra", "title")} {add.Call("getLongExtra", "beginTime", 0)} {add.Call("getLongExtra", "endTime", 0)}");
        activity.Call("startActivity", add);
        return JavaClassWrapper.Singleton.GetException() == null;
    }

    /// <summary>打開系統的安裝畫面；還沒允許遊戲安裝程式時，系統會自己先問。</summary>
    public static void InstallApk(string path)
    {
        if (!Engine.HasSingleton("AndroidRuntime")) return;
        GodotObject? activity = Engine.GetSingleton("AndroidRuntime").Call("getActivity").AsGodotObject();
        GodotObject? view = JavaClassWrapper.Singleton.Wrap("android.content.Intent").Call("Intent").AsGodotObject();
        if (activity == null || view == null) return;
        view.Call("setAction", "android.intent.action.VIEW");
        view.Call("setDataAndType", UriOf(activity, path), "application/vnd.android.package-archive");
        view.Call("addFlags", GrantRead);
        activity.Call("startActivity", view);
    }

    private const int GrantRead = 1; // FLAG_GRANT_READ_URI_PERMISSION

    /// <summary>別的程式讀不到遊戲的檔案，要換成系統認得的網址，並允許對方讀。</summary>
    private static Variant UriOf(GodotObject activity, string path) =>
        JavaClassWrapper.Singleton.Wrap("androidx.core.content.FileProvider").Call("getUriForFile", activity, activity.Call("getPackageName").AsString() + ".fileprovider",
            JavaClassWrapper.Singleton.Wrap("java.io.File").Call("File", path));

    /// <summary>請系統看一下新存的圖片；不說的話，相簿要等很久才會出現。</summary>
    public static void ShowInAlbum(string path)
    {
        if (!Engine.HasSingleton("AndroidRuntime")) return;
        Variant context = Engine.GetSingleton("AndroidRuntime").Call("getApplicationContext");
        JavaClassWrapper.Singleton.Wrap("android.media.MediaScannerConnection").Call("scanFile", context, (string[])[path], (string[])[$"image/{path.GetExtension()}"], default);
    }

    /// <param name="fill">把要給的東西放進 Intent；第二個參數是遊戲的畫面。</param>
    private static void Share(string type, Action<GodotObject, GodotObject> fill)
    {
        if (!Engine.HasSingleton("AndroidRuntime")) return;
        GodotObject? activity = Engine.GetSingleton("AndroidRuntime").Call("getActivity").AsGodotObject();
        GodotObject kind = JavaClassWrapper.Singleton.Wrap("android.content.Intent");
        GodotObject? send = kind.Call("Intent").AsGodotObject();
        if (activity == null || send == null) return;
        send.Call("setAction", "android.intent.action.SEND");
        send.Call("setType", type);
        fill(send, activity);
        activity.Call("startActivity", kind.Call("createChooser", send, "傳給朋友"));
    }

    private static int _keepers;

    /// <summary>
    /// 對局中請系統不要把左右兩邊下半部的滑動當成返回，推圓盤時人才不會突然停住。
    /// 安卓每一邊最多只給 200dp，從下面算起；安卓 9 以前沒有這種手勢，也沒有這個功能。
    /// </summary>
    /// <param name="on">每個要用的畫面開一次、關一次；再來一局時新的比舊的先出現，數著才不會被舊的關掉。</param>
    public static void KeepEdges(bool on)
    {
        _keepers += on ? 1 : -1;
        if (_keepers != (on ? 1 : 0)) return;
        if (!Engine.HasSingleton("AndroidRuntime")) return;
        GodotObject? view = Engine.GetSingleton("AndroidRuntime").Call("getActivity").AsGodotObject()?.Call("getWindow").AsGodotObject()?.Call("getDecorView").AsGodotObject();
        if (view == null || !view.Call("has_java_method", "setSystemGestureExclusionRects").AsBool()) return;
        GodotObject all = JavaClassWrapper.Singleton.Wrap("java.util.ArrayList").Call("ArrayList").AsGodotObject();
        if (on)
        {
            int wide = view.Call("getWidth").AsInt32(), tall = view.Call("getHeight").AsInt32();
            float dp = DisplayServer.ScreenGetDpi() / 160f;
            int side = (int)(48 * dp), top = Math.Max(0, tall - (int)(200 * dp));
            JavaClass rect = JavaClassWrapper.Singleton.Wrap("android.graphics.Rect");
            all.Call("add", rect.Call("Rect", 0, top, side, tall));
            all.Call("add", rect.Call("Rect", wide - side, top, wide, tall));
        }
        view.Call("setSystemGestureExclusionRects", all);
        // 自動測試看得到這一行才開始滑
        if (on) GD.Print("EDGES_KEPT");
    }

    public static void StopHearing(GodotObject? held) => held?.Call("release");
}

/// <summary>螢幕鍵盤蓋住正在打字的欄位時，把整個畫面往上推。</summary>
public partial class KeyboardRoom : Node
{
    /// <summary>換欄位時鍵盤會短暫收起，這麼久都沒回來才算真的不打了。</summary>
    private const double Gone = .4;
    private bool _open;
    private double _closed;

    public override void _Process(double delta)
    {
        int keyboard = DisplayServer.VirtualKeyboardGetHeight();
        Viewport view = GetViewport();
        var field = view.GuiGetFocusOwner() as LineEdit;
        float push = 0;
        if (keyboard > 0)
        {
            (_open, _closed) = (true, 0);
            float height = view.GetVisibleRect().Size.Y, covered = keyboard * height / Mathf.Max(1, DisplayServer.WindowGetSize().Y);
            if (field != null) push = Mathf.Max(0, field.GetGlobalRect().End.Y + 16 - (height - covered));
        }
        else if (_open && (_closed += delta) > Gone)
        {
            // 用返回鍵收起鍵盤就是不打了，聊天的輸入框也要跟著收
            _open = false;
            field?.ReleaseFocus();
        }
        var shift = new Transform2D(0, new(0, -push));
        if (view.GlobalCanvasTransform != shift) view.GlobalCanvasTransform = shift;
    }
}
