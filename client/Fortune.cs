using Godot;

namespace Luckfall.Client;

/// <summary>奪冠時從天而降的銅錢、元寶與紅紙。灑完就自己消失，不長時間擋住成績表。</summary>
public partial class Fortune : Control
{
    private const int Scaling = 2, Pieces = 90;
    /// <summary>最後一片在這時才開始落下。</summary>
    private const float Pour = 2.2f;
    private const float Gravity = 260;
    private float _time;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public override void _Process(double delta)
    {
        _time += (float)delta;
        QueueRedraw();
    }

    public override void _Draw() { long t0 = System.Diagnostics.Stopwatch.GetTimestamp(); Draw0(); Perf.Drawn(GetType().Name, t0); }
    private void Draw0()
    {
        DrawSetTransform(Vector2.Zero, 0, Vector2.One * Scaling);
        Vector2 view = Size / Scaling;
        bool falling = false;
        for (int i = 0; i < Pieces; i++)
        {
            // 每片的位置、起點與快慢都由編號決定；一開始灑得密，之後漸疏
            float order = i / (float)Pieces, t = _time - order * order * Pour;
            bool paper = i % 3 == 0;
            float speed = 70 + i * 37 % 60;
            float y = -12 + speed * t + (paper ? 0 : Gravity * t * t / 2);
            if (t < 0 || y < view.Y + 12) falling = true;
            if (t < 0 || y > view.Y + 12) continue;
            float x = i * .6180f % 1 * view.X;
            if (paper)
            {
                x += Mathf.Sin(t * 5 + i) * 8;
                // 紙片翻面時變窄
                float width = Mathf.Abs(Mathf.Cos(t * 7 + i)) > .5f ? 4 : 2;
                DrawRect(new Rect2(new Vector2(x, y).Round(), width, 3), i % 2 == 0 ? Palette.Cinnabar : Palette.Gold);
            }
            else Art.DrawItem(this, i % 7 == 1 ? Art.Item.Ingot : Art.Item.Coin, new(x, y));
        }
        if (!falling) QueueFree();
    }
}
