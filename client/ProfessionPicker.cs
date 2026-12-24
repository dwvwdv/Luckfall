using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>四選一的職業牌，主選單與大廳共用。</summary>
public partial class ProfessionPicker(Settings settings) : VBoxContainer
{
    private Label _summary = null!;

    public event Action<Profession>? Picked;

    public ProfessionPicker() : this(new()) { }

    public override void _Ready()
    {
        AddThemeConstantOverride("separation", 10);
        var group = new ButtonGroup();
        AddChild(Ui.Row([.. Enum.GetValues<Profession>().Select(p => Card(p, group))]));
        AddChild(_summary = Ui.Centered("", 24, Palette.InkSoft));
        Describe();
    }

    private Button Card(Profession p, ButtonGroup group)
    {
        Button card = Ui.Button(p.Info().Name, () => Choose(p));
        card.Icon = Art.Portrait(p);
        card.IconAlignment = HorizontalAlignment.Center;
        card.VerticalIconAlignment = VerticalAlignment.Top;
        card.ExpandIcon = true;
        card.CustomMinimumSize = new(150, 170);
        (card.ToggleMode, card.ButtonGroup, card.ButtonPressed) = (true, group, p == settings.Profession);
        card.AddThemeFontSizeOverride("font_size", 24);
        foreach (string state in (string[])["font_color", "font_hover_color", "font_focus_color"])
            card.AddThemeColorOverride(state, Palette.Ink);
        card.AddThemeColorOverride("font_hover_pressed_color", Palette.Paper);
        card.AddThemeStyleboxOverride("normal", Ui.Box(Palette.PaperShade, 8));
        card.AddThemeStyleboxOverride("hover", Ui.Box(Palette.Paper.Lightened(.4f), 8));
        card.AddThemeStyleboxOverride("pressed", Ui.Box(Palette.Jade, 8));
        card.AddThemeStyleboxOverride("hover_pressed", Ui.Box(Palette.Jade, 8));
        card.AddThemeStyleboxOverride("focus", Ui.Box(Colors.Transparent, 8, Palette.Gold));
        return card;
    }

    private void Choose(Profession p)
    {
        if (settings.Profession == p) return;
        settings.Profession = p;
        settings.Save();
        Describe();
        Picked?.Invoke(p);
    }

    private void Describe()
    {
        ProfessionInfo info = settings.Profession.Info();
        _summary.Text = $"{info.Skill}：{info.Summary}（冷卻 {info.CooldownTicks / MatchConfig.TickRate} 秒）";
    }
}
