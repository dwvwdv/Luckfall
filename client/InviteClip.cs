using Godot;

namespace Luckfall.Client;

/// <summary>剪貼簿裡朋友傳來的房間邀請或好友代碼。提過的、自己複製給別人的不再提。</summary>
public static class InviteClip
{
    private const string Path = "user://invite.cfg";
    /// <summary>這次開遊戲已經提過的那段文字。</summary>
    private static string _seen = "";
    /// <summary>處理過的邀請，重開遊戲後還是不提。只記房號與伺服器，不把剪貼簿的內容存下來。</summary>
    private static string? _done;
    private static string Done => _done ??= Godot.FileAccess.FileExists(Path) ? Godot.FileAccess.GetFileAsString(Path) : "";

    /// <summary>還沒提過的邀請，沒有就是 null。看過不算提過，要另外呼叫 <see cref="See"/>。</summary>
    /// <param name="friends">好友代碼也算。</param>
    public static string? Look(bool friends = false)
    {
        if (!DisplayServer.HasFeature(DisplayServer.Feature.Clipboard) || !Handheld.JustCopied()) return null;
        string text = DisplayServer.ClipboardGet();
        return text != _seen && (RoomInvite.IsFromFriend(text) || friends && FriendCode.Parse(text) != null) && Name(text) != Done ? text : null;
    }

    public static void See(string text) => _seen = text;

    /// <summary>不必再提：已經按了加入、放著不理，或是自己複製給別人的。</summary>
    public static void Finish(string text)
    {
        _seen = text;
        SafeFile.Store(Path, _done = Name(text));
    }

    private static string Name(string text) => FriendCode.Parse(text) is { } f ? $"好友 {f.Code}@{f.Server}" : RoomInvite.Parse(text) is { } i ? $"{i.Room}@{i.Server}" : "";
}
