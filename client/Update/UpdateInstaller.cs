using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Luckfall.Client;

/// <summary>可以直接顯示給玩家的更新錯誤。</summary>
public sealed class UpdateException(string message, Exception? inner = null) : Exception(message, inner);

public sealed record UpdateFile(string Name, long Size, string Sha256);

/// <summary>每個 Release 附的 update.json。</summary>
/// <param name="Protocol">這一版的 Wire.Version；和線上伺服器不同就連不進去。</param>
/// <param name="Files">以平台（windows、linux、android）查安裝檔。</param>
public sealed partial record UpdateManifest(string Version, int Protocol, Dictionary<string, UpdateFile> Files)
{
    private const long MaxSize = 1L << 30;

    public static UpdateManifest Parse(string json)
    {
        UpdateManifest? m;
        try { m = JsonSerializer.Deserialize<UpdateManifest>(json, JsonSerializerOptions.Web); }
        catch (JsonException e) { throw new UpdateException("更新資訊看不懂", e); }
        if (m is not { Version: not null, Files: not null } || !Stable().IsMatch(m.Version) || m.Files.Values.Any(f => !Valid(f))) throw new UpdateException("更新資訊看不懂");
        return m;
    }

    // 檔名會接進網址，雜湊決定要不要執行下載的程式，格式不對就整份不用
    private static bool Valid(UpdateFile? f) => f is { Name: not null, Sha256: not null, Size: > 0 and < MaxSize } && FileName().IsMatch(f.Name) && Hash().IsMatch(f.Sha256);

    /// <summary>只往新的換；看不懂目前版本時不換。</summary>
    public bool NewerThan(string current) => Stable().IsMatch(current) && System.Version.Parse(Version) > System.Version.Parse(current);

    [GeneratedRegex(@"^\d{1,5}\.\d{1,5}\.\d{1,5}\z")] private static partial Regex Stable();
    [GeneratedRegex(@"^[0-9A-Za-z][0-9A-Za-z._-]*\z")] private static partial Regex FileName();
    [GeneratedRegex(@"^[0-9a-f]{64}\z")] private static partial Regex Hash();
}

/// <summary>更新從哪裡來。預設是 GitHub 最新的公開 Release，草稿與預覽版不算。</summary>
public sealed class UpdateSource : IDisposable
{
    private const string Releases = "https://github.com/dwvwdv/Luckfall/releases";
    /// <summary>不能自動更新時請玩家去的頁面。</summary>
    public const string Page = "github.com/dwvwdv/Luckfall/releases";
    private static readonly TimeSpan Stall = TimeSpan.FromSeconds(30);
    // 整包下載可能要好幾分鐘，所以只限制多久沒有進度
    private readonly HttpClient _http = new() { Timeout = Timeout.InfiniteTimeSpan };
    private readonly string? _folder;

    /// <param name="folder">測試用：放著 update.json 與安裝檔的網址。</param>
    public UpdateSource(string? folder = null)
    {
        _folder = folder?.TrimEnd('/');
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Luckfall");
    }

    public async Task<UpdateManifest> Latest(CancellationToken cancel = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(Stall);
        try { return UpdateManifest.Parse(await _http.GetStringAsync($"{_folder ?? $"{Releases}/latest/download"}/update.json", limit.Token)); }
        catch (Exception e) when (Offline(e, cancel)) { throw new UpdateException("查不到有沒有新版", e); }
    }

    /// <summary>下載並核對大小與 SHA-256，不符就丟 <see cref="UpdateException"/>。</summary>
    /// <param name="progress">已下載的位元組數。</param>
    public async Task Download(UpdateManifest manifest, UpdateFile file, string path, Action<long>? progress = null, CancellationToken cancel = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(Stall);
        try
        {
            // 用版本號而不是 latest，下載途中又出新版也不會拿到別的檔案
            using HttpResponseMessage reply = await _http.GetAsync($"{_folder ?? $"{Releases}/download/v{manifest.Version}"}/{file.Name}", HttpCompletionOption.ResponseHeadersRead, limit.Token);
            reply.EnsureSuccessStatusCode();
            await using Stream from = await reply.Content.ReadAsStreamAsync(limit.Token);
            await using FileStream to = File.Create(path);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            byte[] buffer = new byte[1 << 16];
            long total = 0;
            while (await from.ReadAsync(buffer, limit.Token) is > 0 and int read)
            {
                limit.CancelAfter(Stall);
                if ((total += read) > file.Size) break;
                hash.AppendData(buffer, 0, read);
                await to.WriteAsync(buffer.AsMemory(0, read), limit.Token);
                progress?.Invoke(total);
            }
            if (total != file.Size || Convert.ToHexStringLower(hash.GetHashAndReset()) != file.Sha256) throw new UpdateException("下載的檔案不完整或內容不符，沒有安裝");
        }
        catch (Exception e) when (Offline(e, cancel)) { throw new UpdateException("下載中斷，請確認網路", e); }
    }

    /// <summary>這個檔案是不是已經完整下載過。</summary>
    public static async Task<bool> Matches(UpdateFile file, string path, CancellationToken cancel = default)
    {
        if (!File.Exists(path) || new FileInfo(path).Length != file.Size) return false;
        await using FileStream from = File.OpenRead(path);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(from, cancel)) == file.Sha256;
    }

    private static bool Offline(Exception e, CancellationToken asked) => e is HttpRequestException or HttpIOException || e is OperationCanceledException && !asked.IsCancellationRequested;

    public void Dispose() => _http.Dispose();
}

/// <summary>
/// 把下載好的新版換進遊戲資料夾，不依賴 Godot。
/// Windows 不能覆寫執行中的程式，所以由解壓縮出來的新版（見 <see cref="Apply"/>）等舊版結束後替換；
/// 新版在這台電腦上跑不起來時，舊版因此完全不會被動到。
/// 所有暫存檔放在遊戲資料夾的 .update，和遊戲在同一個磁碟，替換只需要改名。
/// </summary>
public sealed class UpdateInstaller : IDisposable
{
    public static string? Platform => !Environment.Is64BitProcess ? null : OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsLinux() ? "linux" : null;
    public static string ExeName => OperatingSystem.IsWindows() ? "Luckfall.exe" : "Luckfall.x86_64";
    public const string ApplyOption = "--apply-update=", FailedOption = "--update-failed=";
    private const string WorkName = ".update";
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(90);

    /// <param name="Args">重新開啟遊戲時要沿用的參數。</param>
    private sealed record Job(string Install, string Version, int Pid, string[] Args);

    private readonly string _install, _work;
    private FileStream? _lock;

    /// <param name="install">執行檔所在的資料夾。</param>
    public UpdateInstaller(string install) => (_install, _work) = (install, Path.Combine(install, WorkName));

    /// <summary>安裝檔要先下載到這裡。</summary>
    public string PackagePath => Path.Combine(_work, "package");

    /// <summary>清掉上次的暫存檔並占住資料夾，同時開兩個遊戲時只有一個會更新。</summary>
    public void Prepare()
    {
        try
        {
            Directory.CreateDirectory(_work);
            _lock = TryLock(_work) ?? throw new UpdateException("另一個遊戲視窗正在更新");
            Clear(_work);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new UpdateException("沒有權限寫入遊戲資料夾", e); }
    }

    public void Unpack(CancellationToken cancel = default)
    {
        string staged = Path.Combine(_work, "staged");
        try
        {
            Directory.CreateDirectory(staged);
            using (FileStream package = File.OpenRead(PackagePath))
            {
                Span<byte> magic = stackalloc byte[2];
                package.ReadExactly(magic);
                package.Position = 0;
                if (magic.SequenceEqual("PK"u8)) ZipFile.ExtractToDirectory(package, staged);
                else
                {
                    using var gzip = new GZipStream(package, CompressionMode.Decompress);
                    TarFile.ExtractToDirectory(gzip, staged, overwriteFiles: false);
                }
            }
            File.Delete(PackagePath);
            cancel.ThrowIfCancellationRequested();
            // 替換時只改名，所以先多備一份：staged 裡的那份要負責執行替換，不能搬走
            Copy(Root(staged), Path.Combine(_work, "next"), cancel);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { throw new UpdateException("解壓縮失敗，磁碟空間可能不夠", e); }
    }

    /// <summary>啟動新版來接手。成功回傳之後，呼叫端要立刻結束遊戲。</summary>
    public async Task HandOver(string version, IEnumerable<string> args, CancellationToken cancel = default)
    {
        Process? helper = null;
        bool ready = false;
        try
        {
            File.WriteAllText(Path.Combine(_work, "job.json"), JsonSerializer.Serialize(new Job(_install, version, Environment.ProcessId, [.. args])));
            helper = Start(Path.Combine(Root(Path.Combine(_work, "staged")), ExeName), ["--headless", "--", ApplyOption + _work]);
            string signal = Path.Combine(_work, "ready");
            for (long since = Stopwatch.GetTimestamp(); !(ready = File.Exists(signal)) && !helper.HasExited && Stopwatch.GetElapsedTime(since) < Patience;) await Task.Delay(100, cancel);
            if (!ready) throw new UpdateException("新版在這台電腦上無法執行，繼續使用目前的版本");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { throw new UpdateException("新版無法啟動，可能被防毒軟體擋下", e); }
        finally
        {
            if (!ready && helper is { HasExited: false }) helper.Kill();
            helper?.Dispose();
        }
    }

    /// <summary>由新版在 staged 裡執行：等舊版結束、替換檔案、開啟新版。替換或啟動失敗就還原並重開舊版。</summary>
    /// <param name="running">執行這段程式的版本，要和預期的相同，免得裝完又被當成舊版而一直重裝。</param>
    public static void Apply(string work, string running)
    {
        Job job = JsonSerializer.Deserialize<Job>(File.ReadAllText(Path.Combine(work, "job.json")))!;
        if (running != job.Version) throw new UpdateException($"安裝檔的版本是 {running}，不是 {job.Version}");
        File.WriteAllText(Path.Combine(work, "ready"), "");
        if (!Exited(job.Pid)) throw new UpdateException("舊版一直沒有結束");
        string exe = Path.Combine(job.Install, ExeName);
        FileStream? held = null;
        try
        {
            Retry(() => held = TryLock(work) ?? throw new IOException("更新資料夾被占用"));
            var swap = new Swap(Path.Combine(work, "next"), job.Install, Path.Combine(work, "old"));
            swap.Do();
            try
            {
                using Process game = Start(exe, job.Args);
                string ok = Path.Combine(work, "ok");
                for (long since = Stopwatch.GetTimestamp(); !File.Exists(ok) && !game.HasExited && Stopwatch.GetElapsedTime(since) < Patience;) Thread.Sleep(100);
                // 還沒到主選單就異常結束，當作新版不能用
                if (!File.Exists(ok) && game.HasExited && game.ExitCode != 0) throw new UpdateException("新版開啟後就異常結束");
            }
            catch (Exception) { swap.Undo(); throw; }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or UpdateException)
        {
            string reason = e is UpdateException ? e.Message : "遊戲的檔案正在使用中，或被防毒軟體擋下";
            Start(exe, [.. job.Args, .. job.Args.Contains("--") ? (string[])[] : ["--"], FailedOption + reason]).Dispose();
        }
        finally { held?.Dispose(); }
    }

    /// <summary>遊戲已經正常開到主選單：告訴還在等的更新程式，並清掉暫存檔。</summary>
    public async Task Settle()
    {
        if (!Directory.Exists(_work)) return;
        // 更新程式看到 ok 才會結束並放開檔案；別的視窗正在下載時則永遠等不到，留給它自己清
        for (int i = 0; i < 20; i++)
        {
            try
            {
                if (File.Exists(Path.Combine(_work, "ready"))) File.WriteAllText(Path.Combine(_work, "ok"), "");
                using (FileStream? held = TryLock(_work))
                {
                    if (held == null) throw new IOException();
                    Clear(_work);
                }
                Directory.Delete(_work, true);
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { await Task.Delay(500); }
        }
    }

    /// <summary>放棄這次更新。</summary>
    public void Dispose()
    {
        if (_lock == null) return;
        _lock.Dispose();
        _lock = null;
        try { Directory.Delete(_work, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* 下次開啟遊戲時再清 */ }
    }

    // ---- 檔案 ----

    /// <summary>用改名把 next 的每一項換進遊戲資料夾，原本的移到 old。遊戲資料夾裡的其他檔案（例如 server.cfg）不動。</summary>
    private sealed class Swap(string next, string install, string old)
    {
        private readonly Stack<(string Name, bool Replaced)> _done = new();

        public void Do()
        {
            Directory.CreateDirectory(old);
            try
            {
                // 執行檔最後換
                foreach (string name in Directory.EnumerateFileSystemEntries(next).Select(p => Path.GetFileName(p)).OrderBy(n => n == ExeName).ToArray())
                {
                    string target = Path.Combine(install, name);
                    bool replaced = Path.Exists(target);
                    if (replaced) Retry(() => Directory.Move(target, Path.Combine(old, name)));
                    _done.Push((name, replaced));
                    Retry(() => Directory.Move(Path.Combine(next, name), target));
                }
            }
            catch (Exception) { Undo(); throw; }
        }

        public void Undo()
        {
            while (_done.TryPop(out var item))
            {
                string target = Path.Combine(install, item.Name);
                if (Path.Exists(target)) Retry(() => Directory.Move(target, Path.Combine(next, item.Name)));
                if (item.Replaced) Retry(() => Directory.Move(Path.Combine(old, item.Name), target));
            }
        }
    }

    /// <summary>安裝檔可能多包一層資料夾。</summary>
    private static string Root(string staged)
    {
        if (File.Exists(Path.Combine(staged, ExeName))) return staged;
        return Directory.GetDirectories(staged) is [string only] && File.Exists(Path.Combine(only, ExeName)) ? only : throw new UpdateException("安裝檔裡沒有遊戲");
    }

    private static void Copy(string from, string to, CancellationToken cancel)
    {
        Directory.CreateDirectory(to);
        foreach (string file in Directory.GetFiles(from))
        {
            cancel.ThrowIfCancellationRequested();
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        }
        foreach (string dir in Directory.GetDirectories(from)) Copy(dir, Path.Combine(to, Path.GetFileName(dir)), cancel);
    }

    private static FileStream? TryLock(string work)
    {
        try { return new(Path.Combine(work, "lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) when (Directory.Exists(work)) { return null; }
    }

    private static void Clear(string work)
    {
        foreach (string dir in Directory.GetDirectories(work)) Directory.Delete(dir, true);
        foreach (string file in Directory.GetFiles(work)) if (Path.GetFileName(file) != "lock") File.Delete(file);
    }

    /// <summary>程式剛結束或防毒軟體正在掃描時，檔案會被占用一下子。</summary>
    private static void Retry(Action action)
    {
        for (int i = 0; ; i++)
        {
            try { action(); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && i < 40) { Thread.Sleep(250); }
        }
    }

    private static bool Exited(int pid)
    {
        try
        {
            using Process old = Process.GetProcessById(pid);
            return old.WaitForExit(Patience);
        }
        catch (ArgumentException) { return true; }
    }

    private static Process Start(string exe, IEnumerable<string> args) => Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false })!;
}
