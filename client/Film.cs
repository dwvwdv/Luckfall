using Godot;

namespace Luckfall.Client;

/// <summary>在背景重演最佳一炸，拍成動圖。自己有一個小畫面，不影響正在看的東西。</summary>
/// <param name="replay">要拍的重播；沒有聲音，由這裡決定何時走下一格。</param>
/// <param name="caption">寫在底下的字。</param>
/// <param name="done">拍完給動圖；拍到一半離開就不會叫到。</param>
public sealed partial class Film(Replay replay, Control caption, Action<Gif> done) : SubViewport
{
    public const int Bar = 44;
    private const int Wide = 800, High = 450;
    /// <summary>每格停留百分之幾秒。</summary>
    private const int Wait = 7;
    private readonly Gif _gif = new(Wide, High);
    private float _time;
    private bool _drawing;

    public Film() : this(new(), new(), _ => { }) { }

    public override void _Ready()
    {
        (Size, RenderTargetUpdateMode) = (new(Wide, High), UpdateMode.Disabled);
        CanvasItemDefaultTextureFilter = DefaultCanvasItemTextureFilter.Nearest;
        replay.SetProcess(false);
        AddChild(replay);
        replay.SetProcess(false);
        var layer = new CanvasLayer();
        AddChild(layer);
        var bar = new ColorRect { Color = Palette.Ink };
        bar.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide);
        bar.OffsetTop = -Bar;
        caption.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        bar.AddChild(caption);
        layer.AddChild(bar);
        Label mark = Ui.Text("奪運 Luckfall", 24, Palette.Paper, Palette.Ink);
        mark.Position = new(12, 8);
        layer.AddChild(mark);
        SetProcess(true);
    }

    /// <summary>照實際時間拍，水面、飛葉這些自己會動的東西才不會變快或變慢。</summary>
    public override void _Process(double delta)
    {
        _time += (float)delta;
        if (_drawing || _time < Wait / 100f) return;
        _time = Mathf.Min(_time - Wait / 100f, Wait / 100f);
        if (!replay.Over) replay.Step(Wait / 100f);
        if (replay.Over)
        {
            SetProcess(false);
            done(_gif);
            QueueFree();
            return;
        }
        Shoot();
    }

    private async void Shoot()
    {
        _drawing = true;
        RenderTargetUpdateMode = UpdateMode.Once;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        if (!IsInstanceValid(this) || !IsInsideTree()) return;
        Image shot = GetTexture().GetImage();
        shot.Convert(Image.Format.Rgb8);
        _gif.Add(shot.GetData(), Wait);
        _drawing = false;
    }
}
