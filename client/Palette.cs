using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>紙、墨、硃砂、玉、金：全遊戲共用色。</summary>
public static class Palette
{
    public static readonly Color Paper = new("e6dcc3"), PaperShade = new("cfc2a3"), Ink = new("1d1b22"),
        InkSoft = new("4a4650"), Cinnabar = new("b8382c"), Jade = new("2f8574"), Gold = new("e0a030");

    // 明暗也錯開，紅綠色弱的人才分得出來。要改顏色時，先算過紅色弱、綠色弱看到的差距。
    private static readonly Color[] Solo =
    [
        new("c8392b"), new("2f6fb0"), new("348b7c"), new("d88518"),
        new("573898"), new("75b18a"), new("8d1e40"), new("4aa4eb"),
    ];
    /// <summary>分隊時同隊的人用相近的顏色，一眼看得出敵我，又分得出是誰。</summary>
    private static readonly Color[][] Sides =
    [
        [], [new("c8392b"), new("6a3b0f"), new("9e3452"), new("c9715b"), new("c89308")],
        [new("2f6fb0"), new("3fb6c8"), new("4e46a6"), new("6fa4f8"), new("0c93ce")],
    ];
    private static readonly Color[] Now = [.. Solo];

    /// <summary>這一局每個人的顏色，索引即玩家編號或大廳座位。</summary>
    public static IReadOnlyList<Color> Players => Now;
    private static int[] _suits = [];
    /// <summary>這個人用這個職業時是不是穿著名家裝。</summary>
    public static bool Suited(int player, Profession job) => (SuitsOf(player) >> (int)job & 1) != 0;
    public static int SuitsOf(int player) => player < _suits.Length ? _suits[player] : 0;
    /// <summary>每個人練成了、要穿名家裝的職業，見 <see cref="PlayerCard.Suits"/>。中途有人下場時會變。</summary>
    public static void Dress(IEnumerable<int> suits) => _suits = [.. suits];
    /// <summary>寫在紙上的字用的顏色：太亮的壓暗，才讀得清楚。</summary>
    public static Color Written(int player)
    {
        Color c = Now[player];
        return c.Darkened(Mathf.Max(0, 1 - .47f / c.Luminance));
    }
    public static Color Team(int team) => Sides[team][0];

    /// <summary>可以自己選的顏色。</summary>
    public static IReadOnlyList<Color> Dyes => Solo;

    /// <summary>進大廳與開局時重新分配顏色：分隊看隊伍，個人戰先給有指定的人，撞色時排前面的先拿。</summary>
    /// <param name="wishes">每個人想要第幾色，0 是都可以；沒列到的人也算都可以。</param>
    /// <param name="suits">每個人要穿名家裝的職業；沒給就都穿原本的衣服。</param>
    public static void Assign(IReadOnlyList<int> teams, IReadOnlyList<int>? wishes = null, IEnumerable<int>? suits = null)
    {
        Dress(suits ?? []);
        int[] dyes = Dyeing.Share(wishes ?? [], Solo.Length);
        for (int i = 0; i < Now.Length; i++)
        {
            int team = i < teams.Count ? teams[i] : Teams.None;
            Now[i] = team == Teams.None ? Solo[dyes[i]] : Sides[team][teams.Take(i).Count(t => t == team) % Sides[team].Length];
        }
    }
}
