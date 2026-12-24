using Godot;

namespace Luckfall.Client;

/// <summary>介面元件的共用樣式。字級一律用 12 的倍數，像素字才會銳利。</summary>
public static class Ui
{
    public static Label Text(string text, int size, Color color, Color? outline = null) => new()
    {
        Text = text,
        MouseFilter = Control.MouseFilterEnum.Ignore,
        LabelSettings = new() { FontSize = size, FontColor = color, OutlineColor = outline ?? new Color(Palette.Gold, .45f), OutlineSize = outline == null ? 0 : 8 },
    };

    public static Label Centered(string text, int size, Color color)
    {
        Label label = Text(text, size, color);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        return label;
    }

    /// <summary>紙底墨框的資訊牌。</summary>
    public static PanelContainer Plate(Control content)
    {
        var plate = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        plate.AddThemeStyleboxOverride("panel", Box(new Color(Palette.Paper, .9f), 10));
        plate.AddChild(content);
        return plate;
    }

    public static StyleBoxFlat Box(Color fill, int margin, Color? border = null)
    {
        var box = new StyleBoxFlat { BgColor = fill, BorderColor = border ?? Palette.Ink };
        box.SetBorderWidthAll(margin > 0 ? 3 : 0);
        box.SetContentMarginAll(margin);
        return box;
    }

    public static Button Button(string text, Action pressed)
    {
        var b = new Button { Text = text, CustomMinimumSize = new(220, 0) };
        b.AddThemeFontSizeOverride("font_size", 36);
        foreach (string state in (string[])["font_color", "font_hover_color", "font_focus_color", "font_pressed_color"])
            b.AddThemeColorOverride(state, Palette.Paper);
        b.AddThemeStyleboxOverride("normal", Box(Palette.Ink, 12));
        b.AddThemeStyleboxOverride("hover", Box(Palette.Cinnabar, 12));
        b.AddThemeStyleboxOverride("pressed", Box(Palette.Cinnabar.Darkened(.3f), 12));
        b.AddThemeStyleboxOverride("focus", Box(Palette.Cinnabar, 12, Palette.Gold));
        b.Pressed += pressed;
        return b;
    }
}
