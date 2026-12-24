using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>存在本機的玩家設定。</summary>
public sealed class Settings
{
    private const string Path = "user://settings.cfg";
    public string PlayerName { get; set; } = "無名氏";
    public string Address { get; set; } = "127.0.0.1";
    /// <summary>空白為快速配對。</summary>
    public string Room { get; set; } = "";
    public int PlayerCount { get; set; } = MatchSim.MaxPlayers;

    public Profession Profession { get; set; } = Profession.Commoner;

    /// <summary>單機使用的地圖編號；-1 為隨機。</summary>
    public int Map { get; set; } = -1;
    public BotLevel BotLevel { get; set; } = BotLevel.Easy;
    public bool TutorialDone { get; set; }
    /// <summary>0–1。</summary>
    public float SoundVolume { get; set; } = .8f;
    public float MusicVolume { get; set; } = .4f;

    public static Settings Load()
    {
        var file = new ConfigFile();
        var s = new Settings();
        if (file.Load(Path) != Error.Ok) return s;
        s.PlayerName = Wire.CleanName(file.GetValue("player", "name", s.PlayerName).AsString());
        s.Address = file.GetValue("net", "address", s.Address).AsString();
        s.PlayerCount = Math.Clamp(file.GetValue("solo", "players", s.PlayerCount).AsInt32(), MatchSim.MinPlayers, MatchSim.MaxPlayers);
        s.SoundVolume = Math.Clamp(file.GetValue("audio", "sound", s.SoundVolume).AsSingle(), 0, 1);
        s.MusicVolume = Math.Clamp(file.GetValue("audio", "music", s.MusicVolume).AsSingle(), 0, 1);
        s.Map = Math.Clamp(file.GetValue("solo", "map", s.Map).AsInt32(), -1, Maps.All.Count - 1);
        s.BotLevel = (BotLevel)Math.Clamp(file.GetValue("solo", "level", (int)s.BotLevel).AsInt32(), 0, BotTuning.All.Count - 1);
        s.TutorialDone = file.GetValue("player", "tutorial_done", false).AsBool();
        s.Room = Wire.CleanRoom(file.GetValue("net", "room", "").AsString());
        int job = file.GetValue("player", "profession", (int)s.Profession).AsInt32();
        if (job >= 0 && job < Professions.All.Count) s.Profession = (Profession)job;
        return s;
    }

    public void Save()
    {
        var file = new ConfigFile();
        file.SetValue("player", "name", PlayerName);
        file.SetValue("player", "profession", (int)Profession);
        file.SetValue("player", "tutorial_done", TutorialDone);
        file.SetValue("net", "address", Address);
        file.SetValue("net", "room", Room);
        file.SetValue("solo", "players", PlayerCount);
        file.SetValue("solo", "map", Map);
        file.SetValue("solo", "level", (int)BotLevel);
        file.SetValue("audio", "sound", SoundVolume);
        file.SetValue("audio", "music", MusicVolume);
        file.Save(Path);
    }
}
