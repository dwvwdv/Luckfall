using System.Text;
using Godot;

namespace Luckfall.Client;

/// <summary>存檔先寫到旁邊的暫存檔，寫完才換上去。寫到一半閃退或斷電時，留下的是上一次的內容，不會是半個檔案。</summary>
public static class SafeFile
{
    /// <param name="durable">確定寫進磁碟才換上去，斷電也不會弄丟。會停頓一下，只給遺失了就找不回來的檔案用。</param>
    public static bool Store(string path, string text, bool durable = false)
    {
        string target = ProjectSettings.GlobalizePath(path), fresh = target + ".new";
        try
        {
            using (var stream = new FileStream(fresh, FileMode.Create, System.IO.FileAccess.Write))
            {
                stream.Write(Encoding.UTF8.GetBytes(text));
                stream.Flush(durable);
            }
            File.Move(fresh, target, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // 磁碟滿了或檔案被別的程式占住。舊的還在，下次存檔再試
            GD.Print($"存不了 {path}：{e.Message}");
            return false;
        }
    }

    public static bool Store(this ConfigFile file, string path, bool durable = false) => Store(path, file.EncodeToText(), durable);
}
