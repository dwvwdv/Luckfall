using Godot;

namespace Luckfall.Client;

/// <summary>「抽籤上陣」開場時搖一搖、跳出一支籤的籤筒。只是熱場，抽到誰早就由主機決定了。</summary>
public sealed partial class LotCup : Control
{
    /// <summary>搖多久才跳出籤；要和 lots.wav 最後那一聲對上。</summary>
    private const float Shaking = 1;
    private const int Zoom = 2;
    /// <summary>籤跳出來的高度與寬度（圖上的像素）。</summary>
    private const int Rise = 17, Width = 3;
    private static readonly Texture2D Cup = GD.Load<Texture2D>("res://assets/fx/lots.png");
    private float _time;
    /// <summary>籤筒的圖，左右補到和技能圖一樣寬。</summary>
    public static AtlasTexture Icon => new() { Atlas = Cup, Region = new(Vector2.Zero, Cup.GetSize()), Margin = new((48 - Cup.GetWidth()) / 2, 0, 48 - Cup.GetWidth(), 0) };

    public LotCup()
    {
        CustomMinimumSize = new Vector2(Cup.GetWidth() + 10, Cup.GetHeight()) * Zoom;
        SizeFlagsVertical = SizeFlags.ShrinkCenter;
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public override void _Ready() => Audio.Instance?.Play(Audio.Sound.Lots);

    public override void _Process(double delta)
    {
        _time += (float)delta;
        QueueRedraw();
        // 籤落定之後畫面不再變，整局都留在畫面上，別每一幀重畫
        if (_time > Shaking + .2f) SetProcess(false);
    }

    public override void _Draw()
    {
        float rattle = _time < Shaking ? Mathf.Sin(_time * 38) : 0;
        // 以筒底為軸左右晃，每晃一下整個往上跳一點
        DrawSetTransform(new Vector2(Size.X / 2, Size.Y - Mathf.Round(Mathf.Abs(rattle) * 2) * Zoom), rattle * .14f, Vector2.One * Zoom);
        int half = Cup.GetWidth() / 2, tall = Cup.GetHeight();
        if (_time >= Shaking)
        {
            // 衝過頭再落回來
            float t = Mathf.Min(1, (_time - Shaking) * 5), up = Mathf.Round(Rise * (1 + .35f * Mathf.Sin(t * Mathf.Pi)) * t);
            var stick = new Rect2(-1, -tall - up + 4, Width, up + 16);
            DrawRect(stick.Grow(1), Palette.Ink);
            DrawRect(stick, new("f0d490"));
            DrawRect(new Rect2(stick.Position + new Vector2(Width - 1, 0), 1, stick.Size.Y), new Color("c89a48"));
            DrawRect(new Rect2(stick.Position, Width, 5), Palette.Cinnabar);
        }
        DrawTexture(Cup, new(-half, -tall));
    }
}
