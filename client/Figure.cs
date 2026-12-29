using Godot;

namespace Luckfall.Client;

/// <summary>自己現在的模樣：職業、顏色與跟班。</summary>
public partial class Figure(Settings settings, int scaling) : Control
{
    private float _since;
    private int _suits;
    /// <summary>還沒練成也先套上名家裝看看。</summary>
    public bool Trying { get; set; }

    public Figure() : this(new(), 1) { }

    public override void _Ready() => (CustomMinimumSize, MouseFilter, _suits) = (new Vector2(44, 36) * scaling, MouseFilterEnum.Ignore, Career.Suits(settings));

    /// <summary>換好裝扮，高興一下。</summary>
    public void Cheer() => (_since, _suits) = (0, Career.Suits(settings));

    public override void _Process(double delta)
    {
        _since += (float)delta;
        QueueRedraw();
    }

    public override void _Draw()
    {
        DrawSetTransform(Vector2.Zero, 0, Vector2.One * scaling);
        var feet = new Vector2(27, 35);
        PalView.Stand(this, settings.Pal, feet, _since);
        Art.DrawFigure(this, settings.Profession, Trying || (_suits >> (int)settings.Profession & 1) != 0, settings.Dye == 0 ? null : Palette.Dyes[settings.Dye - 1], feet, _since);
    }
}
