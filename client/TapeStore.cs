using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>最近幾局的錄影，一局一個檔，跟著 <see cref="Journal"/> 的那一筆一起留、一起丟。</summary>
public static class TapeStore
{
    private const string Folder = "user://tapes";

    private static string PathOf(string name) => $"{Folder}/{name}.tape";

    /// <summary>在背景壓完寫檔，不讓結算頓一下。</summary>
    /// <param name="kept">還要留著的錄影，其他的刪掉。</param>
    public static void Keep(string name, MatchTape.Recorder tape, IReadOnlyCollection<string> kept) => Task.Run(() =>
    {
        try
        {
            string folder = ProjectSettings.GlobalizePath(Folder);
            Directory.CreateDirectory(folder);
            string path = ProjectSettings.GlobalizePath(PathOf(name)), half = $"{path}.new";
            // 寫到一半關掉遊戲也不會留下壞掉的錄影
            File.WriteAllBytes(half, tape.Finish());
            File.Move(half, path, true);
            // 只清比這一局早、已經不在紀錄裡的錄影：連著兩局寫檔時，另一局還在寫的暫存檔與比較新的錄影都不能刪
            long mine = long.TryParse(name, out long t) ? t : long.MaxValue;
            foreach (string old in Directory.GetFiles(folder, "*.tape"))
            {
                string stem = Path.GetFileNameWithoutExtension(old);
                if (!kept.Contains(stem) && (!long.TryParse(stem, out long when) || when < mine)) File.Delete(old);
            }
            // 寫到一半就關掉遊戲留下的暫存檔
            foreach (string stale in Directory.GetFiles(folder, "*.new"))
                if (File.GetLastWriteTimeUtc(stale) < DateTime.UtcNow.AddHours(-1)) File.Delete(stale);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { GD.PushWarning($"這一局沒有錄下來：{e.Message}"); }
    });

    /// <summary>有這一局的錄影，而且這一版看得懂。</summary>
    public static bool Has(string name)
    {
        using var file = Godot.FileAccess.Open(PathOf(name), Godot.FileAccess.ModeFlags.Read);
        return file != null && file.Get8() == Wire.Version;
    }

    public static Task<MatchTape?> Load(string name)
    {
        byte[] file = Godot.FileAccess.GetFileAsBytes(PathOf(name));
        return Task.Run(() => MatchTape.Load(file));
    }
}
