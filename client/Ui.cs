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
        b.AddThemeStyleboxOverride("disabled", Box(Palette.InkSoft, 12));
        b.Pressed += pressed;
        b.Pressed += () => Audio.Instance?.Play(Audio.Sound.Click);
        return b;
    }

    /// <summary>每按一次換下一段音量的按鈕。</summary>
    public static Button VolumeButton(string label, Func<float> get, Action<float> set)
    {
        Button b = null!;
        string Text() => get() == 0 ? $"{label}　關" : $"{label}　{get() * 100:0}%";
        b = Button("", () =>
        {
            float[] steps = [0, .2f, .4f, .6f, .8f, 1];
            set(get() >= .99f ? 0 : steps.First(s => s > get() + .01f));
            b.Text = Text();
        });
        b.Text = Text();
        b.AddThemeFontSizeOverride("font_size", 24);
        return b;
    }

    public static HBoxContainer VolumeRow(Settings settings) => Row(
        VolumeButton("音效", () => settings.SoundVolume, v => { settings.SoundVolume = v; settings.Save(); }),
        VolumeButton("音樂", () => settings.MusicVolume, v => { settings.MusicVolume = v; settings.Save(); }));

    public static Button ControlsButton(Node host, Settings settings)
    {
        Button b = Button("按鍵設定", () => host.AddChild(new ControlsMenu(settings)));
        b.AddThemeFontSizeOverride("font_size", 24);
        return b;
    }

    /// <summary>鋪滿畫面的紙底選單，回傳置中的直排容器。</summary>
    public static VBoxContainer Screen(Panel panel, float opacity = 1)
    {
        panel.AddThemeStyleboxOverride("panel", Box(new Color(Palette.Paper, opacity), 0));
        panel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var center = new CenterContainer();
        center.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        panel.AddChild(center);
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 20);
        center.AddChild(box);
        return box;
    }

    public static HBoxContainer Row(params Control[] items)
    {
        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        row.AddThemeConstantOverride("separation", 16);
        foreach (Control item in items) row.AddChild(item);
        return row;
    }

    public static LineEdit Field(string text, int maxLength, Action<string> changed)
    {
        var field = new LineEdit { Text = text, MaxLength = maxLength, CustomMinimumSize = new(240, 0) };
        field.AddThemeFontSizeOverride("font_size", 24);
        field.AddThemeColorOverride("font_color", Palette.Ink);
        field.AddThemeColorOverride("font_placeholder_color", new Color(Palette.InkSoft, .6f));
        field.AddThemeColorOverride("caret_color", Palette.Cinnabar);
        field.AddThemeStyleboxOverride("normal", Box(Colors.White with { A = .6f }, 10));
        field.AddThemeStyleboxOverride("focus", Box(Colors.Transparent, 10, Palette.Gold));
        field.TextChanged += t => changed(t);
        return field;
    }
}
