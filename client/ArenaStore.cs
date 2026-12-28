using Godot;
using FileAccess = Godot.FileAccess;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>自己做的場地，一格一個檔案，內容就是分享用的代碼。</summary>
public static class ArenaStore
{
    public const int Slots = 6;

    /// <summary><see cref="Settings.Map"/> 指的是第幾格自己做的場地；不是的話回傳 null。</summary>
    public static int? Slot(int map) => map is < -1 and > Fresh ? -2 - map : null;
    public static int MapOf(int slot) => -2 - slot;
    /// <summary><see cref="Settings.Map"/> 是這個值時，每一局都現排一張新場地。</summary>
    public const int Fresh = -2 - Slots;
    /// <summary>今日場地：同一天每台電腦排出來的都是同一張。</summary>
    public const int Daily = Fresh - 1;
    private const string Folder = "user://arenas";
    private static string Path(int slot) => $"{Folder}/{slot + 1}.txt";

    /// <returns>這一格還沒做過，或檔案壞了，回傳 null。</returns>
    public static ArenaDraft? Load(int slot) =>
        FileAccess.FileExists(Path(slot)) ? ArenaDraft.FromCode(FileAccess.GetFileAsString(Path(slot))) : null;

    public static bool Save(int slot, ArenaDraft draft)
    {
        DirAccess.MakeDirRecursiveAbsolute(Folder);
        return SafeFile.Store(Path(slot), draft.ToCode());
    }

    public static void Delete(int slot) => DirAccess.RemoveAbsolute(Path(slot));

    /// <summary>這台裝置上所有場地的代碼。</summary>
    public static string[] Codes() => [.. Enumerable.Range(0, Slots).Select(i => Load(i)?.ToCode()).OfType<string>()];

    /// <summary>已經有一模一樣的場地。</summary>
    public static bool Has(ArenaMap map)
    {
        string code = ArenaDraft.From(map).ToCode();
        return Enumerable.Range(0, Slots).Any(i => Load(i)?.ToCode() == code);
    }

    /// <summary>把玩過的場地存進第一個空格，已經有一樣的就不重複存。</summary>
    /// <returns>要告訴玩家的話。</returns>
    public static string Keep(ArenaMap map)
    {
        if (Has(map)) return "已經留下來了";
        int free = Enumerable.Range(0, Slots).Where(i => Load(i) == null).DefaultIfEmpty(-1).First();
        if (free < 0) return $"{Slots} 格都滿了";
        return Save(free, ArenaDraft.From(map)) ? "已留在單機的場地" : "存不進去";
    }
}
