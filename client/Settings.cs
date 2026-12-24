using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>存在本機的玩家設定。</summary>
public sealed class Settings
{
    private const string Path = "user://settings.cfg";
    public string PlayerName { get; set; } = "無名氏";
    public string Address { get; set; } = "127.0.0.1";
    public int PlayerCount { get; set; } = MatchSim.MaxPlayers;

    public static Settings Load()
    {
        var file = new ConfigFile();
        var s = new Settings();
        if (file.Load(Path) != Error.Ok) return s;
        s.PlayerName = Wire.CleanName(file.GetValue("player", "name", s.PlayerName).AsString());
        s.Address = file.GetValue("net", "address", s.Address).AsString();
        s.PlayerCount = Math.Clamp(file.GetValue("solo", "players", s.PlayerCount).AsInt32(), MatchSim.MinPlayers, MatchSim.MaxPlayers);
        return s;
    }

    public void Save()
    {
        var file = new ConfigFile();
        file.SetValue("player", "name", PlayerName);
        file.SetValue("net", "address", Address);
        file.SetValue("solo", "players", PlayerCount);
        file.Save(Path);
    }
}
