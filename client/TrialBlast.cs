using Godot;

namespace Luckfall.Client;

/// <summary>稱號簿旁邊的試炸台：自己往頭上拋一顆爆竹，看戴著這個稱號會炸出什麼花樣。一直重播。</summary>
public partial class TrialBlast(Settings settings) : VBoxContainer
{
    private const float Toss = .55f, BlastLife = .56f, BloomLife = 1.5f, Round = 3f;
    private const int Scaling = 2;
    private static readonly Vector2 Stage = new(126, 128), Feet = new(63, 121), Burst = new(63, 74);
    private static readonly Texture2D Blast = GD.Load<Texture2D>("res://assets/fx/blast.png"), Night = GD.Load<Texture2D>("res://assets/backgrounds/lantern_festival.png");

    private readonly Control _scene = new() { MouseFilter = MouseFilterEnum.Ignore, ClipContents = true };
    private readonly Label _name = Ui.Centered("", 24, Palette.Cinnabar);
    private Figure _figure = null!;
    private int? _frame;
    private float _time;

    public TrialBlast() : this(new()) { }

    public override void _Ready()
    {
        SizeFlagsVertical = SizeFlags.ShrinkCenter;
        AddThemeConstantOverride("separation", 6);
        _scene.CustomMinimumSize = Stage * Scaling;
        _scene.Draw += Paint;
        _figure = new(settings, Scaling);
        _scene.AddChild(_figure);
        // Figure 的腳在自己的 (27, 35)
        _figure.Position = (Feet - new Vector2(27, 35)) * Scaling;
        AddChild(Ui.Plate(_scene, "inset", 6));
        AddChild(_name);
    }

    /// <summary>換一種花樣，從拋出去開始重播；正在看的就接著看。</summary>
    /// <param name="title">空的就是沒有花樣的爆竹。</param>
    public void Try(string title, bool again = false)
    {
        int? frame = Flourish.Of(title);
        if (!again && frame == _frame && _name.Text != "") return;
        _frame = frame;
        _name.Text = frame == null ? "沒戴稱號" : title;
        _time = 0;
        _figure.Cheer();
    }

    public override void _Process(double delta)
    {
        if (!IsVisibleInTree()) return;
        _time += (float)delta;
        if (_time >= Round)
        {
            _time = 0;
            _figure.Cheer();
        }
        _scene.QueueRedraw();
    }

    private void Paint()
    {
        _scene.DrawSetTransform(Vector2.Zero, 0, Vector2.One * Scaling);
        _scene.DrawTextureRectRegion(Night, new(Vector2.Zero, Stage), new(new(250, 190), Stage));
        _scene.DrawRect(new(0, Feet.Y, Stage.X, Stage.Y - Feet.Y), Palette.Ink);
        _scene.DrawRect(new(0, Feet.Y, Stage.X, 1), Palette.InkSoft);
        if (_time < Toss)
        {
            float t = _time / Toss;
            // 越往上越慢，到頂就炸
            Art.DrawItem(_scene, Art.Item.Firecracker, new(Burst.X, Mathf.Lerp(Feet.Y - 24, Burst.Y, 1 - (1 - t) * (1 - t))));
            return;
        }
        float age = _time - Toss;
        int cell = Blast.GetHeight();
        if (age < BlastLife)
            _scene.DrawTextureRectRegion(Blast, new(Burst - Vector2.One * cell / 2, cell, cell), new((int)(age / BlastLife * (Blast.GetWidth() / cell)) * cell, 0, cell, cell));
        if (_frame is not { } frame || age >= BloomLife) return;
        for (int i = 0; i < Effects.BloomCount; i++)
            Flourish.Draw(_scene, frame, Burst + Effects.BloomOffset(i, Effects.BloomCount, age), Mathf.Min(1, (BloomLife - age) * 3));
    }
}
