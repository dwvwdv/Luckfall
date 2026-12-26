using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Luckfall.Client;

namespace Luckfall.Tests;

// 下載要用到執行緒池，和大量模擬對局的測試同時跑會等到逾時
[Collection(nameof(NetworkTests))]
public sealed class UpdateTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("luckfall-update").FullName;
    private string Game => Path.Combine(_root, "遊戲 資料夾");
    private string Work => Path.Combine(Game, ".update");

    public void Dispose() => Directory.Delete(_root, true);

    private static string Json(string version = "1.2.3", string name = "a.zip", long size = 5, string? hash = null) =>
        $$"""{"version":"{{version}}","protocol":18,"files":{"linux":{"name":"{{name}}","size":{{size}},"sha256":"{{hash ?? new string('a', 64)}}"} } }""";

    [Theory]
    [InlineData("1.0.10", "1.0.9", true)]
    [InlineData("1.0.9", "1.0.10", false)]
    [InlineData("1.0.9", "1.0.9", false)]
    [InlineData("1.0.9", "dev", false)]
    public void Only_newer_versions_are_offered(string latest, string current, bool newer) =>
        Assert.Equal(newer, UpdateManifest.Parse(Json(latest)).NewerThan(current));

    [Fact]
    public void Malformed_manifests_are_rejected()
    {
        foreach (string bad in (string[])["", "null", "{}", "<html>", Json("1.0"), Json("1.0.6-beta"), Json("1.0.6\\n"), Json(name: "../a.zip"), Json(name: "a/b"), Json(size: 0), Json(size: 1L << 40), Json(hash: "abc"),
            """{"version":"1.0.6","protocol":18,"files":{"linux":null}}"""])
            Assert.Throws<UpdateException>(() => UpdateManifest.Parse(bad));
    }

    /// <summary>HttpListener 不能要系統挑埠，隨機挑的可能正被同時在跑的測試占用，就換一個。</summary>
    private static HttpListener Listen(out string url)
    {
        for (int tries = 0; ; tries++)
        {
            var web = new HttpListener();
            web.Prefixes.Add(url = $"http://127.0.0.1:{Random.Shared.Next(20000, 50000)}/");
            try { web.Start(); return web; }
            catch (HttpListenerException) when (tries < 20) { web.Close(); }
        }
    }

    [Fact]
    public async Task Download_must_match_size_and_hash()
    {
        byte[] body = Encoding.UTF8.GetBytes("hello");
        using HttpListener web = Listen(out string url);
        // 自己用一條執行緒，其他測試占滿執行緒池時才不會等到逾時
        _ = Task.Factory.StartNew(() => { while (web.IsListening) { var c = web.GetContext(); c.Response.OutputStream.Write(body); c.Response.Close(); } }, TaskCreationOptions.LongRunning);
        using var source = new UpdateSource(url);
        string hash = Convert.ToHexStringLower(SHA256.HashData(body)), path = Path.Combine(_root, "package");
        UpdateManifest m = UpdateManifest.Parse(Json());
        long seen = 0;
        await source.Download(m, new("a", 5, hash), path, n => seen = n);
        Assert.Equal((5, "hello"), (seen, File.ReadAllText(path)));
        // 手機重開後不必再下載一次，但只有完全相同的檔案才算
        Assert.True(await UpdateSource.Matches(new("a", 5, hash), path));
        Assert.False(await UpdateSource.Matches(new("a", 5, new('a', 64)), path));
        Assert.False(await UpdateSource.Matches(new("a", 4, hash), path));
        Assert.False(await UpdateSource.Matches(new("a", 5, hash), path + ".missing"));
        foreach (UpdateFile wrong in (UpdateFile[])[new("a", 5, new('a', 64)), new("a", 4, hash), new("a", 6, hash)])
            await Assert.ThrowsAsync<UpdateException>(() => source.Download(m, wrong, path));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => source.Download(m, new("a", 5, hash), path, cancel: new(true)));
        web.Stop();
        await Assert.ThrowsAsync<UpdateException>(() => source.Latest());
    }

    // 以下用 shell 腳本代替遊戲，真正的程式由 CI 的「自動更新」步驟驗證

    /// <summary>建立舊版與替換到一半的狀態，等同 HandOver 啟動新版的那一刻。</summary>
    private void Stage(string newGame)
    {
        Write(Game, "old", "#!/bin/sh\necho \"$@\" > \"$(dirname \"$0\")/old-started\"\n");
        File.WriteAllText(Path.Combine(Game, "server.cfg"), "mine");
        Directory.CreateDirectory(Work);
        Write(Path.Combine(Work, "next"), "new", newGame);
        using Process gone = Process.Start("true");
        gone.WaitForExit();
        File.WriteAllText(Path.Combine(Work, "job.json"), System.Text.Json.JsonSerializer.Serialize(new { Install = Game, Version = "2.0.0", Pid = gone.Id, Args = new[] { "--headless" } }));

        void Write(string dir, string which, string script)
        {
            Directory.CreateDirectory(Path.Combine(dir, "data"));
            File.WriteAllText(Path.Combine(dir, "data", which), which);
            string exe = Path.Combine(dir, UpdateInstaller.ExeName);
            File.WriteAllText(exe, script);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(exe, (UnixFileMode)0b111_101_101);
        }
    }

    private bool Has(string path) => File.Exists(Path.Combine(Game, path));

    [Fact]
    public async Task New_version_replaces_the_old_and_keeps_the_players_files()
    {
        if (!OperatingSystem.IsLinux()) return;
        Stage("#!/bin/sh\necho \"$@\" > \"$(dirname \"$0\")/new-started\"\n: > \"$(dirname \"$0\")/.update/ok\"\n");
        UpdateInstaller.Apply(Work, "2.0.0");
        Assert.True(Has("data/new") && !Has("data/old") && !Has("old-started"));
        Assert.Equal("--headless\n", File.ReadAllText(Path.Combine(Game, "new-started")));
        Assert.Equal("mine", File.ReadAllText(Path.Combine(Game, "server.cfg")));
        await new UpdateInstaller(Game).Settle();
        Assert.False(Directory.Exists(Work));
    }

    [Theory]
    [InlineData("#!/bin/sh\nexit 3\n")]
    [InlineData("不是程式")]
    public async Task A_version_that_does_not_start_is_rolled_back(string broken)
    {
        if (!OperatingSystem.IsLinux()) return;
        Stage(broken);
        UpdateInstaller.Apply(Work, "2.0.0");
        for (int i = 0; i < 50 && !Has("old-started"); i++) await Task.Delay(100);
        await Task.Delay(100);
        Assert.True(Has("data/old") && !Has("data/new"));
        Assert.StartsWith("--headless -- --update-failed=", File.ReadAllText(Path.Combine(Game, "old-started")));
    }

    [Fact]
    public void Wrong_version_touches_nothing()
    {
        if (!OperatingSystem.IsLinux()) return;
        Stage("");
        Assert.Throws<UpdateException>(() => UpdateInstaller.Apply(Work, "1.9.9"));
        Assert.True(Has("data/old") && !Has(".update/ready"));
    }

    [Fact]
    public void Two_windows_do_not_update_at_once()
    {
        Directory.CreateDirectory(Game);
        using var first = new UpdateInstaller(Game);
        first.Prepare();
        using (var second = new UpdateInstaller(Game)) Assert.Throws<UpdateException>(second.Prepare);
        first.Dispose();
        Assert.False(Directory.Exists(Work));
    }
}
