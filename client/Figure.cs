using Godot;

namespace Luckfall.Client;

/// <summary>自己現在的模樣：職業、顏色與跟班。</summary>
public partial class Figure(Settings settings, int scaling) : Control
{
    private float _since;

    public Figure() : this(new(), 1) { }

    public override void _Ready() => (CustomMinimumSize, MouseFilter) = (new Vector2(44, 36) * scaling, MouseFilterEnum.Ignore);

    public void Cheer() => _since = 0;

    public override void _Process(double delta)
    {
        _since += (float)delta;
        QueueRedraw();
    }

    public override void _Draw() { long t0 = System.Diagnostics.Stopwatch.GetTimestamp(); Draw0(); Perf.Drawn(GetType().Name, t0); }
    private void Draw0()
    {
        DrawSetTransform(Vector2.Zero, 0, Vector2.One * scaling);
        var feet = new Vector2(27, 35);
        PalView.Stand(this, settings.Pal, feet, _since);
        Art.DrawFigure(this, settings.Profession, settings.Dye == 0 ? null : Palette.Dyes[settings.Dye - 1], feet, _since);
    }
}
