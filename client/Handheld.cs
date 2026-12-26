using Godot;

namespace Luckfall.Client;

/// <summary>手機與平板才有的事：瀏海、螢幕鍵盤、返回鍵與震動。</summary>
public static class Handheld
{
    /// <summary>在手機或平板上。電腦上加 --handheld 可以看手機版的介面。</summary>
    public static bool Is { get; } = OS.HasFeature("mobile") || OS.GetCmdlineUserArgs().Contains("--handheld");

    /// <summary>左右兩側被瀏海或圓角吃掉多寬，以介面的單位計。</summary>
    public static (float Left, float Right) SafeSides(Viewport view)
    {
        int width = DisplayServer.WindowGetSize().X;
        if (!Is || width <= 0) return default;
        Rect2I safe = DisplayServer.GetDisplaySafeArea();
        float scale = view.GetVisibleRect().Size.X / width;
        return (Mathf.Max(0, safe.Position.X * scale), Mathf.Max(0, (width - safe.End.X) * scale));
    }

    /// <summary>系統的返回鍵當成 Esc，每一頁原本的返回與暫停就都能用。</summary>
    public static void PressBack()
    {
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

    /// <summary>「複製」類按鈕上寫的字：手機可以直接交給聊天軟體。</summary>
    public static string GiveLabel(string copy) => Is ? "傳給朋友" : copy;

    /// <summary>把一段文字給朋友：放進剪貼簿，手機上再打開系統的分享清單。</summary>
    public static void Give(string text)
    {
        DisplayServer.ClipboardSet(text);
        if (!Engine.HasSingleton("AndroidRuntime")) return;
        GodotObject? activity = Engine.GetSingleton("AndroidRuntime").Call("getActivity").AsGodotObject();
        GodotObject kind = JavaClassWrapper.Singleton.Wrap("android.content.Intent");
        GodotObject? send = kind.Call("Intent").AsGodotObject();
        if (activity == null || send == null) return;
        send.Call("setAction", "android.intent.action.SEND");
        send.Call("putExtra", "android.intent.extra.TEXT", text);
        send.Call("setType", "text/plain");
        activity.Call("startActivity", kind.Call("createChooser", send, "傳給朋友"));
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
