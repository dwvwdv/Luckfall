using Godot;
using FileAccess = Godot.FileAccess;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>自己做的場地，一格一個檔案，內容就是分享用的代碼。</summary>
public static class ArenaStore
{
    public const int Slots = 3;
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
