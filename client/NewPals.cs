using Godot;

namespace Luckfall.Client;

/// <summary>結算說得到新跟班時，在那行字前面畫出牠；不只一隻就輪流露臉。</summary>
public partial class NewPals(int[] pals) : Control
{
    private const float Each = .9f;
    private float _time;

    public NewPals() : this([1]) { }

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    public override void _Process(double delta)
    {
        _time += (float)delta;
        QueueRedraw();
    }

    public override void _Draw()
    {
        // 字是置中的，從字的左緣往右一格
        float text = GetParent<Label>().GetMinimumSize().X;
        PalView.Show(this, pals[(int)(_time / Each) % pals.Length], new((Size.X - text) / 2 + 24, Size.Y / 2), _time);
    }
}
