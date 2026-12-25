using Godot;
using FileAccess = Godot.FileAccess;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>自己做的場地，一格一個檔案，內容就是分享用的代碼。</summary>
public static class ArenaStore
{
    public const int Slots = 3;

    /// <summary><see cref="Settings.Map"/> 指的是第幾格自己做的場地；不是的話回傳 null。</summary>
    public static int? Slot(int map) => map is < -1 and > Fresh ? -2 - map : null;
    public static int MapOf(int slot) => -2 - slot;
    /// <summary><see cref="Settings.Map"/> 是這個值時，每一局都現排一張新場地。</summary>
    public const int Fresh = -2 - Slots;
    private const string Folder = "user://arenas";
    private static string Path(int slot) => $"{Folder}/{slot + 1}.txt";

    /// <returns>這一格還沒做過，或檔案壞了，回傳 null。</returns>
    public static ArenaDraft? Load(int slot) =>
        FileAccess.FileExists(Path(slot)) ? ArenaDraft.FromCode(FileAccess.GetFileAsString(Path(slot))) : null;

    public static bool Save(int slot, ArenaDraft draft)
    {
        DirAccess.MakeDirRecursiveAbsolute(Folder);
        using FileAccess? file = FileAccess.Open(Path(slot), FileAccess.ModeFlags.Write);
        return file?.StoreString(draft.ToCode()) == true;
    }
}
