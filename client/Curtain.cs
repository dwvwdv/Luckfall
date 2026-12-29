using Godot;

namespace Luckfall.Client;

/// <summary>換畫面時的墨幕：新畫面已經在底下，墨從左往右刷開。只是蓋在上面，不延後任何流程或輸入。</summary>
public partial class Curtain : CanvasLayer
{
    private const float Duration = .45f;
    private const int Band = 8, Pixel = 4, Knots = 8;
    private readonly Control _ink = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly float[] _lag = new float[512];
    private float _age = Duration;

    /// <summary>還在掃。這時別做會卡住畫面的事，免得停在半途。</summary>
    public static bool Sweeping { get; private set; }

    public override void _Ready()
    {
        Layer = 100;
        _ink.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _ink.Draw += DrawInk;
        AddChild(_ink);
        SetProcess(false);
        _ink.Visible = false;
    }

    public void Sweep()
    {
        Sweeping = true;
        _age = 0;
        // 大起伏決定筆鋒走向，小抖動做出乾筆毛邊
        float from = GD.Randf(), to = GD.Randf();
        for (int i = 0; i < _lag.Length; i++)
        {
            if (i % Knots == 0) (from, to) = (to, GD.Randf());
            _lag[i] = Mathf.SmoothStep(from, to, i % Knots / (float)Knots) * .75f + GD.Randf() * .25f;
        }
        _ink.Visible = true;
        SetProcess(true);
    }

    public override void _Process(double delta)
    {
        // 換畫面那一幀常因載入而特別長，限制步長才看得到動畫
        _age += Mathf.Min((float)delta, .05f);
        // 最後一筆拿掉的那一幀畫出來之後才算掃完
        if (!_ink.Visible) { Sweeping = false; SetProcess(false); }
        else if (_age >= Duration) _ink.Visible = false;
        else _ink.QueueRedraw();
    }

    private void DrawInk()
    {
        Vector2 size = _ink.Size;
        float t = _age / Duration, reach = size.X * .3f;
        for (int i = 0; i * Band < size.Y; i++)
        {
            // 每一橫條快慢不同，邊緣像乾筆刷痕
            float edge = t * (size.X + reach) - _lag[i % _lag.Length] * reach;
            edge = Mathf.Max(0, Mathf.Floor(edge / Pixel) * Pixel);
            if (edge < size.X) _ink.DrawRect(new Rect2(edge, i * Band, size.X - edge, Band), Palette.Ink);
            // 刷過之後殘留的幾絲墨
            float streak = edge - (3 + i * 7 % 11) * 3 * Pixel;
            if (i % 3 == 0 && streak > 0) _ink.DrawRect(new Rect2(streak, i * Band, (2 + i % 5) * 2 * Pixel, Pixel), Palette.Ink);
        }
    }
}
