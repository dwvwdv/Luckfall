using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>紙、墨、硃砂、玉、金：全遊戲共用色。</summary>
public static class Palette
{
    public static readonly Color Paper = new("e6dcc3"), PaperShade = new("cfc2a3"), Ink = new("1d1b22"),
        InkSoft = new("4a4650"), Cinnabar = new("b8382c"), Jade = new("2f8574"), Gold = new("e0a030");

    private static readonly Color[] Solo =
    [
        new("c8392b"), new("2f6fb0"), new("2f8574"), new("d08a1d"),
        new("7d4aa0"), new("4f7a2a"), new("b5507f"), new("3d8fa8"),
    ];
    /// <summary>分隊時同隊的人用相近的顏色，一眼看得出敵我，又分得出是誰。</summary>
    private static readonly Color[][] Sides =
    [
        [], [new("c8392b"), new("d9652a"), new("b5406a"), new("a3402f"), new("cc8a35")],
        [new("2f6fb0"), new("2f93a8"), new("5358b8"), new("2b5a8c"), new("4a9ad0")],
    ];
    private static readonly Color[] Now = [.. Solo];

    /// <summary>這一局每個人的顏色，索引即玩家編號或大廳座位。</summary>
    public static IReadOnlyList<Color> Players => Now;
    public static Color Team(int team) => Sides[team][0];

    /// <summary>進大廳與開局時依隊伍重新分配顏色。</summary>
    public static void Assign(IReadOnlyList<int> teams)
    {
        for (int i = 0; i < Now.Length; i++)
        {
            int team = i < teams.Count ? teams[i] : Teams.None;
            Now[i] = team == Teams.None ? Solo[i] : Sides[team][teams.Take(i).Count(t => t == team) % Sides[team].Length];
        }
    }
}
