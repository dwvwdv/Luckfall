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
            foreach (string old in Directory.GetFiles(folder))
                if (!kept.Contains(Path.GetFileNameWithoutExtension(old))) File.Delete(old);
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
