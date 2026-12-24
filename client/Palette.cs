using Godot;

namespace Luckfall.Client;

/// <summary>紙、墨、硃砂、玉、金：全遊戲共用色。</summary>
public static class Palette
{
    public static readonly Color Paper = new("e6dcc3"), PaperShade = new("cfc2a3"), Ink = new("1d1b22"),
        InkSoft = new("4a4650"), Cinnabar = new("b8382c"), Jade = new("2f8574"), Gold = new("e0a030");

    public static readonly Color[] Players =
    [
        new("c8392b"), new("2f6fb0"), new("2f8574"), new("d08a1d"),
        new("7d4aa0"), new("4f7a2a"), new("b5507f"), new("3d8fa8"),
    ];
}
