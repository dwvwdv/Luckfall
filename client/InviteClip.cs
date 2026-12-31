using Godot;

namespace Luckfall.Client;

/// <summary>剪貼簿裡朋友傳來的房間邀請、好友代碼或場地。提過的、自己複製給別人的不再提。</summary>
public static class InviteClip
{
    private const string Path = "user://invite.cfg";
    /// <summary>這次開遊戲已經提過的那段文字。</summary>
    private static string _seen = "";
    /// <summary>處理過的邀請，重開遊戲後還是不提。只記是哪一個，不把剪貼簿的內容存下來。</summary>
    private static string? _done;
    /// <summary>點連結打開遊戲帶來的邀請，不在剪貼簿裡。還沒處理就留著，沒有就是空的。</summary>
    private static string _link = "";
    private static string Done => _done ??= Godot.FileAccess.FileExists(Path) ? Godot.FileAccess.GetFileAsString(Path) : "";

    /// <summary>有沒有點連結打開遊戲、還沒處理的邀請。</summary>
    public static bool Linked
    {
        get
        {
            if (Handheld.TakeLink() is { } link && RoomInvite.FromLink(link) is { } text) _link = text;
            return _link != "";
        }
    }

    /// <summary>還沒提過的邀請，沒有就是 null。看過不算提過，要另外呼叫 <see cref="See"/>。</summary>
    /// <param name="any">好友代碼與場地也算，不只是房間邀請。</param>
    /// <param name="old">很久以前複製的也算。主選單沒人問就去讀，只看剛複製的；到了「線上配對」是要找朋友玩，
    /// 先複製邀請、再去裝遊戲的新玩家，打開時早就過了十分鐘。</param>
    public static string? Look(bool any = false, bool old = false)
    {
        // 特地點了連結的一定要提，就算是處理過的同一間房
        if (Linked && (any || RoomInvite.IsFromFriend(_link))) return _link;
        if (!DisplayServer.HasFeature(DisplayServer.Feature.Clipboard) || !old && !Handheld.JustCopied()) return null;
        string text = DisplayServer.ClipboardGet();
        return text != _seen && (RoomInvite.IsFromFriend(text) || any && (FriendCode.Parse(text) != null || ArenaGift.Parse(text) != null)) && Name(text) != Done ? text : null;
    }

    public static void See(string text)
    {
        if (text != _link) { _seen = text; return; }
        _link = "";
        // 連結是最後點的，之前複製的別再蓋過它；處理過哪個剪貼簿的邀請也不動
        if (DisplayServer.HasFeature(DisplayServer.Feature.Clipboard) && Handheld.JustCopied()) _seen = DisplayServer.ClipboardGet();
    }

    /// <summary>不必再提：已經按了加入、放著不理，或是自己複製給別人的。</summary>
    public static void Finish(string text)
    {
        bool link = text == _link;
        See(text);
        if (!link) SafeFile.Store(Path, _done = Name(text));
    }

    private static string Name(string text) => FriendCode.Parse(text) is { } f ? $"好友 {f.Code}@{f.Server}" : RoomInvite.Parse(text) is { } i ? $"{i.Room}@{i.Server}" : ArenaGift.Parse(text)?.ToCode() ?? "";
}
