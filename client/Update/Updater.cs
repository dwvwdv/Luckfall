using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>回到主選單時檢查有沒有新的穩定版，有就下載、替換並重新開啟遊戲。</summary>
/// <param name="folder">測試用的更新來源；null 是 GitHub Releases。</param>
/// <param name="failed">剛才更新失敗的原因。這次開啟不再自動重試，否則會一直重開。</param>
/// <param name="checkedOnce">測試用：確認已是最新版或查不到時呼叫。</param>
public partial class Updater(string? folder, string? failed, Action<bool>? checkedOnce = null) : Node
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(10);
    private readonly UpdateSource _source = new(folder);
    private readonly CancellationTokenSource _closed = new();
    private readonly string _exe = OS.GetExecutablePath();
    private MainMenu? _menu;
    private DateTime _nextCheck;
    /// <summary>上次更新的收尾；做完之前不能開始下一次。</summary>
    private Task _settled = Task.CompletedTask;
    private bool _checking, _paused = failed != null;

    public static string Version => ProjectSettings.GetSetting("application/config/version").AsString();

    public Updater() : this(null, null) { }

    public override void _Ready() => _settled = Handheld.Is ? Task.CompletedTask : Task.Run(() => new UpdateInstaller(_exe.GetBaseDir()).Settle());

    public override void _ExitTree()
    {
        _closed.Cancel();
        _source.Dispose();
    }

    public void AtMenu(MainMenu menu)
    {
        _menu = menu;
        if (!_checking && DateTime.UtcNow >= _nextCheck) Check();
    }

    private async void Check()
    {
        _checking = true;
        try
        {
            UpdateManifest latest = await _source.Latest(_closed.Token);
            if (!latest.NewerThan(Version))
            {
                _nextCheck = DateTime.UtcNow + Interval;
                await _settled;
                checkedOnce?.Invoke(true);
                return;
            }
            string name = $"有新版 {latest.Version}";
            bool possible = UpdateInstaller.Platform is { } platform && latest.Files.ContainsKey(platform) && _exe.GetFile() == UpdateInstaller.ExeName;
            bool early = possible && await TooEarly(latest.Protocol);
            await _settled;
            // 正在改設定、按鍵或看新東西時不要蓋上去
            while (_menu is { } m && IsInstanceValid(m) && m.GetChildren().Any(page => page is OptionsMenu or NewsMenu)) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            // 查詢途中已經開始玩了，回到主選單再說
            if (_menu is not { } menu || !IsInstanceValid(menu) || menu.IsQueuedForDeletion()) return;
            string now = $"{name}，現在更新";
            if (_paused) checkedOnce?.Invoke(false);
            // 安卓的程式不能自己換掉自己，下載後由系統安裝
            if (Handheld.Is && latest.Files.TryGetValue("android", out UpdateFile? apk)) menu.ShowUpdate($"{name}，下載", "下載完點開安裝，設定和成績都會留著", () => OS.ShellOpen(UpdateSource.LinkTo(latest, apk)));
            else if (!possible) menu.ShowUpdate($"{name}，前往下載", "這份遊戲不能自動更新", () => OS.ShellOpen($"https://{UpdateSource.Page}"));
            else if (_paused) menu.ShowUpdate(now, failed == null ? "" : $"剛才更新沒有成功：{failed}", () => Open(menu, latest));
            else if (early) menu.ShowUpdate(now, "線上伺服器換版後會自動更新", () => Open(menu, latest));
            else Open(menu, latest);
        }
        // 沒有網路也能玩，不打擾玩家
        catch (UpdateException e) { GD.Print($"檢查更新：{e.Message}"); checkedOnce?.Invoke(false); }
        catch (OperationCanceledException) { }
        finally { _checking = false; }
    }

    private void Open(MainMenu menu, UpdateManifest latest)
    {
        menu.ClearUpdate();
        var panel = new UpdatePanel(_source, latest, _exe.GetBaseDir());
        panel.Declined += () => { _paused = true; menu.ShowUpdate($"有新版 {latest.Version}，現在更新", "", () => Open(menu, latest)); };
        menu.AddChild(panel);
    }

    /// <summary>線上伺服器還在用我們這一版、不收新版的時候，先更新反而會連不上。</summary>
    private async Task<bool> TooEarly(int protocol)
    {
        if (protocol == Wire.Version) return false;
        try
        {
            AccountFile account = AccountFile.Load();
            if (account.Unconfigured) return false;
            var backend = new BackendClient(account.Url);
            return await backend.Resume(account.DeviceId, _closed.Token) && !backend.Profile!.Outdated && !await backend.Accepts(protocol, _closed.Token);
        }
        // 後端已經不在的話，等它也沒有意義
        catch (BackendException) { return false; }
    }
}

/// <summary>蓋在主選單上的更新進度。關掉就取消，已經下載的部分不保留。</summary>
public partial class UpdatePanel(UpdateSource source, UpdateManifest latest, string install) : Panel
{
    private const float Megabyte = 1 << 20;
    private readonly CancellationTokenSource _closed = new();
    private readonly UpdateFile _file = latest.Files[UpdateInstaller.Platform!];
    private Label _status = null!;
    private ProgressBar _bar = null!;
    private Button _later = null!;
    private Action _close = null!;
    private long _received;
    private bool _downloading = true;

    public event Action? Declined;

    public UpdatePanel() : this(null!, new("0.0.0", 0, new() { [UpdateInstaller.Platform!] = new("", 0, "") }), "") { }

    public override void _Ready()
    {
        _close = Ui.Cover(this);
        VBoxContainer box = Ui.Screen(this);
        box.AddChild(Ui.Centered($"更新到 {latest.Version}", 48, Palette.Cinnabar));
        _status = Ui.Centered("", 24, Palette.Ink);
        // 錯誤訊息長短不一，固定寬度讓它換行
        (_status.AutowrapMode, _status.CustomMinimumSize) = (TextServer.AutowrapMode.WordSmart, new(640, 0));
        box.AddChild(_status);
        _bar = new() { MaxValue = 1, Step = 0, ShowPercentage = false, CustomMinimumSize = new(640, 28) };
        _bar.AddThemeStyleboxOverride("background", Ui.Box(new Color(Palette.Ink, .15f), 0));
        _bar.AddThemeStyleboxOverride("fill", Ui.Box(Palette.Cinnabar, 0));
        box.AddChild(_bar);
        _later = Ui.Small("這次先不更新", Decline);
        box.AddChild(Ui.Row(_later));
        _later.GrabFocus();
        Run();
    }

    public override void _ExitTree() => _closed.Cancel();

    public override void _Process(double delta)
    {
        if (!_downloading) return;
        long received = Interlocked.Read(ref _received);
        _bar.Value = (double)received / _file.Size;
        _status.Text = $"下載中 {received / Megabyte:0} / {_file.Size / Megabyte:0} MB，完成後會自動重新開啟";
    }

    private async void Run()
    {
        // 結束遊戲前都要留著，資料夾才不會被另一個視窗拿去用
        var installer = new UpdateInstaller(install);
        try
        {
            await Task.Run(async () =>
            {
                installer.Prepare();
                await source.Download(latest, _file, installer.PackagePath, n => Interlocked.Exchange(ref _received, n), _closed.Token);
            });
            (_downloading, _bar.Value) = (false, 1);
            _status.Text = "安裝中，馬上重新開啟……";
            // Godot 會把自己認得的 --headless 從清單拿掉
            string[] engine = [.. DisplayServer.GetName() == "headless" ? (string[])["--headless"] : [], .. OS.GetCmdlineArgs()], user = [.. OS.GetCmdlineUserArgs().Where(a => !a.StartsWith(UpdateInstaller.FailedOption))];
            await Task.Run(async () =>
            {
                installer.Unpack(_closed.Token);
                await installer.HandOver(latest.Version, user.Length == 0 ? engine : [.. engine, "--", .. user], _closed.Token);
            });
            GD.Print($"更新到 {latest.Version}，重新開啟");
            GetTree().Quit();
            return;
        }
        catch (OperationCanceledException) { }
        catch (UpdateException e)
        {
            GD.PrintErr($"更新失敗：{e.Message}（{e.InnerException?.Message}）");
            if (!_closed.IsCancellationRequested)
            {
                _downloading = _bar.Visible = false;
                _status.Text = $"{e.Message}。也可以到 {UpdateSource.Page} 下載";
                _later.Text = "先用目前的版本";
            }
        }
        await Task.Run(installer.Dispose);
    }

    private void Decline()
    {
        _closed.Cancel();
        _close();
        Declined?.Invoke();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!e.IsActionPressed(PlayerInput.Menu)) return;
        GetViewport().SetInputAsHandled();
        Decline();
    }
}
