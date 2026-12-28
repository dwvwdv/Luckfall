using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>主頁上自己的牌子：現在的模樣、名字與戴著的稱號，按下去換裝扮。</summary>
public partial class MyPlate(Settings settings) : PanelContainer
{
    private readonly Label _name = Ui.Text("", 24, Palette.Paper), _title = Ui.Text("", 24, new("f0c860"));
    private readonly TextureRect _badge = Flourish.Picture("");
    private string? _worn;

    public MyPlate() : this(new()) { }

    public override void _Ready()
    {
        AddThemeStyleboxOverride("panel", Ui.Skin("button", 10));
        var figure = new Figure(settings, 2);
        HBoxContainer title = Ui.Row(_badge, _title);
        title.Alignment = BoxContainer.AlignmentMode.Begin;
        title.AddThemeConstantOverride("separation", 6);
        _badge.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        var words = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        words.AddThemeConstantOverride("separation", 0);
        words.AddChild(_name);
        words.AddChild(title);
        AddChild(Ui.Row(Ui.Plate(figure, "inset", 6), words));
        // 換好回來先高興一下
        Press = Ui.Cover(this, () => GetParent().AddChild(new PalBook(settings, figure.Cheer)));
    }

    public Button Press { get; private set; } = null!;

    /// <summary>名字與稱號在別頁改了，回來就要是新的。</summary>
    public override void _Process(double delta)
    {
        if (_name.Text == settings.PlayerName && _worn == settings.Title) return;
        _name.Text = settings.PlayerName;
        _worn = settings.Title;
        _title.Text = _worn == "" ? "換裝扮" : _worn;
        _badge.Texture = Flourish.Picture(_worn).Texture;
        _badge.Visible = Flourish.Of(_worn) != null;
    }
}
