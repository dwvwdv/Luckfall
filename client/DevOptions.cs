using Godot;

namespace Luckfall.Client;

/// <summary>
/// 開發用命令列參數（放在 -- 之後）：--demo 自動對戰、--seed=N、--speed=N、
/// --shots=資料夾 --shot-ticks=100,900 在指定 tick 截圖，結算畫面也會截一張後結束；
/// --quit-on-finish 打完一場就結束，供 CI 使用。
/// </summary>
public sealed class DevOptions
{
    public bool Demo { get; private init; }
    public ulong? Seed { get; private init; }
    public double Speed { get; private init; } = 1;
    private bool _quitOnFinish;
    private string? _shotDir;
    private HashSet<int> _shotTicks = [];

    public static DevOptions Parse(string[] args)
    {
        string? Get(string key) => args.FirstOrDefault(a => a.StartsWith($"--{key}="))?[(key.Length + 3)..];
        return new()
        {
            Demo = args.Contains("--demo"),
            Seed = ulong.TryParse(Get("seed"), out ulong s) ? s : null,
            Speed = double.TryParse(Get("speed"), out double v) ? v : 1,
            _quitOnFinish = args.Contains("--quit-on-finish"),
            _shotDir = Get("shots"),
            _shotTicks = [.. (Get("shot-ticks") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse)],
        };
    }

    /// <returns>true 表示這一幀要停下來，讓畫面對齊這個 tick。</returns>
    public bool OnTick(Node host, int tick, bool finished)
    {
        if (finished && _quitOnFinish)
        {
            GD.Print($"MATCH_FINISHED tick={tick}");
            host.GetTree().Quit();
            return true;
        }
        if (_shotDir == null || !(finished || _shotTicks.Contains(tick))) return false;
        Capture(host, finished ? "result" : $"tick{tick:00000}", finished);
        return true;
    }

    private async void Capture(Node host, string name, bool quit)
    {
        for (int i = 0; i < 2; i++) await host.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        host.GetViewport().GetTexture().GetImage().SavePng($"{_shotDir}/{name}.png");
        if (quit) host.GetTree().Quit();
    }
}
