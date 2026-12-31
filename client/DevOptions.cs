using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>
/// 命令列參數（放在 -- 之後）。
/// 專用伺服器：--server --port=7777 --rooms=10 --per-ip=12。直接連線：--connect=位址 --port=7777 --name=名字 --room=房號 --ticket=票證。
/// --online=後端位址 以一次性帳號登入並立刻配對。
/// 自動更新內部使用：--apply-update=暫存資料夾、--update-failed=原因。--update-from=網址 改從別處取 update.json 與安裝檔，無畫面時也會更新。
/// 開發用：--match-seconds=N 縮短伺服器對局、--demo 自動對戰、--seed=N、--speed=N、--profession=0..7、--map=0..16（伺服器也適用，省略則輪替）、
/// --editor=1..6 打開自訂場地的編輯器、--bots=0..2 電腦難度、--teams=1 分隊對戰（伺服器也適用）、--weather=N 指定天候（`Weather` 的編號）、
/// --shots=資料夾 --shot-ticks=100,900 在指定 tick 截圖，結算畫面也會截一張後結束；
/// --handheld 在電腦上顯示手機版的介面、
/// --quit-on-finish 打完一場就結束，和 --update-from 一起用時則是確認沒有新版就結束，供 CI 使用。
/// </summary>
public sealed class DevOptions
{
    public bool Demo { get; private init; }
    public ulong? Seed { get; private init; }
    public double Speed { get; private init; } = 1;
    public bool Server { get; private init; }
    public int Port { get; private init; }
    public string? Connect { get; private init; }
    public string? Name { get; private init; }
    public Profession? Profession { get; private init; }
    public int? Map { get; private init; }
    /// <summary>專用伺服器最多幾間房。</summary>
    public int Rooms { get; private init; }
    /// <summary>專用伺服器允許同一位址的連線數。</summary>
    public int PerAddress { get; private init; }
    public string Room { get; private init; } = "";
    public string? Online { get; private init; }
    public string Ticket { get; private init; } = "";
    public BotLevel? Bots { get; private init; }
    /// <summary>直接打開第幾格自訂場地的編輯器，1 到 6。</summary>
    public int? Editor { get; private init; }
    public int? MatchSeconds { get; private init; }
    /// <summary>連線展示模式等大廳到齊幾人才準備。</summary>
    public int ReadyAt { get; private init; }
    /// <summary>連線時自動帶幾個人進房。</summary>
    public int Guests { get; private init; }
    /// <summary>分隊對戰；沒指定就照設定。</summary>
    public bool? Teams { get; private init; }
    /// <summary>指定天候；沒指定就用抽的。</summary>
    public Weather? Weather { get; private init; }
    public bool QuitOnFinish { get; private init; }
    public string? ApplyUpdate { get; private init; }
    public string? UpdateFailed { get; private init; }
    public string? UpdateFrom { get; private init; }
    private string? _shotDir;
    private HashSet<int> _shotTicks = [];

    public static DevOptions Parse(string[] args)
    {
        string? Get(string key) => args.FirstOrDefault(a => a.StartsWith($"--{key}="))?[(key.Length + 3)..];
        return new()
        {
            Demo = args.Contains("--demo"),
            Guests = int.Parse(Get("guests") ?? "0"),
            Seed = ulong.TryParse(Get("seed"), out ulong s) ? s : null,
            Speed = double.TryParse(Get("speed"), out double v) ? v : 1,
            QuitOnFinish = args.Contains("--quit-on-finish"),
            Server = args.Contains("--server"),
            Port = int.TryParse(Get("port"), out int port) ? port : Luckfall.Server.ServerNode.DefaultPort,
            Connect = Get("connect"),
            Name = Get("name"),
            Rooms = int.TryParse(Get("rooms"), out int rooms) && rooms > 0 ? rooms : 10,
            PerAddress = int.TryParse(Get("per-ip"), out int per) && per > 0 ? per : new GuardConfig().MaxPerAddress,
            Room = Wire.CleanRoom(Get("room")),
            Ticket = Get("ticket") ?? "",
            Online = Get("online"),
            Bots = int.TryParse(Get("bots"), out int bots) && bots >= 0 && bots < BotTuning.All.Count ? (BotLevel)bots : null,
            Map = int.TryParse(Get("map"), out int map) && map >= 0 && map < Maps.All.Count ? map : null,
            Editor = int.TryParse(Get("editor"), out int slot) && slot > 0 && slot <= ArenaStore.Slots ? slot - 1 : null,
            Profession = int.TryParse(Get("profession"), out int job) && job >= 0 && job < Professions.All.Count ? (Profession)job : null,
            ReadyAt = int.TryParse(Get("ready-at"), out int at) ? at : 1,
            Weather = int.TryParse(Get("weather"), out int sky) && Enum.IsDefined((Weather)sky) ? (Weather)sky : null,
            MatchSeconds = int.TryParse(Get("match-seconds"), out int sec) && sec > 0 ? sec : null,
            Teams = Get("teams") is { } teams ? teams != "0" : null,
            ApplyUpdate = Get("apply-update"),
            UpdateFailed = Get("update-failed"),
            UpdateFrom = Get("update-from"),
            _shotDir = Get("shots"),
            _shotTicks = [.. (Get("shot-ticks") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse)],
        };
    }

    /// <returns>true 表示這一幀要停下來，讓畫面對齊這個 tick。</returns>
    public bool OnTick(Node host, int tick, bool finished)
    {
        if (finished && QuitOnFinish)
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
