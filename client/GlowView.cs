using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>昏暗場地的光：燈籠四周一圈微光，爆炸瞬間照亮附近。用加亮的方式疊上去，只在 <see cref="Skies.Dark"/> 的場地放。</summary>
public sealed partial class GlowView : Node2D
{
    private const float FlashSeconds = .4f;
    private static readonly Color Lamp = new(1, .62f, .28f, .2f), Fire = new(1, .55f, .2f);
    private static readonly HashSet<Art.Prop> Lit =
    [
        Art.Prop.Lantern, Art.Prop.RedLanterns, Art.Prop.PaperLantern, Art.Prop.LanternString, Art.Prop.IronLantern, Art.Prop.OilLamp, Art.Prop.SnowRedLantern, Art.Prop.NewYearLantern, Art.Prop.JellyfishLantern, Art.Prop.PearlClam, Art.Prop.CoralLantern,
        Art.Prop.RabbitLantern, Art.Prop.LotusLantern, Art.Prop.FishLantern, Art.Prop.LanternRack, Art.Prop.SkyLantern, Art.Prop.LotusLamp, Art.Prop.StoneLantern, Art.Prop.Brazier,
        Art.Prop.MoonLamp, Art.Prop.PillFurnace, Art.Prop.StarString,
    ];
    private static readonly Texture2D Small = Disc(36), Wide = Disc(120);

    private readonly record struct Flash(Vector2 At, float Force, float Born);

    private readonly Node2D _lamps = new();
    private readonly List<Flash> _flashes = [];
    private float _time;

    public GlowView() : this([]) { }

    public GlowView(IEnumerable<(Art.Prop Prop, Vector2 Center)> decor)
    {
        Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add };
        Vector2[] lit = Lamps(decor);
        // 燈不會動，自己一層只畫一次
        _lamps.UseParentMaterial = true;
        _lamps.Draw += () => { foreach (Vector2 at in lit) _lamps.DrawTexture(Small, (at - Small.GetSize() / 2).Round(), Lamp); };
        AddChild(_lamps);
    }

    /// <summary>會發光的擺飾各在哪裡。</summary>
    public static Vector2[] Lamps(IEnumerable<(Art.Prop Prop, Vector2 Center)> decor) => [.. decor.Where(d => Lit.Contains(d.Prop)).Select(d => d.Center)];

    public override void _Ready() => SetProcess(false);

    public void Burst(Vector2 at, float force)
    {
        _flashes.Add(new(at, force, _time));
        SetProcess(true);
    }

    public override void _Process(double delta)
    {
        _time += (float)delta;
        _flashes.RemoveAll(f => _time - f.Born >= FlashSeconds);
        QueueRedraw();
        if (_flashes.Count == 0) SetProcess(false);
    }

    public override void _Draw() { long t0 = System.Diagnostics.Stopwatch.GetTimestamp(); Draw0(); Perf.Drawn(GetType().Name, t0); }
    private void Draw0()
    {
        foreach (Flash f in _flashes)
        {
            float left = 1 - (_time - f.Born) / FlashSeconds;
            DrawTexture(Wide, (f.At - Wide.GetSize() / 2).Round(), new(Fire, Math.Min(.6f, .4f * f.Force) * left * left));
        }
    }

    /// <summary>由中心往外變淡的圓光，分成幾階再用網點過渡，和其他像素圖一致。</summary>
    private static ImageTexture Disc(int radius)
    {
        const int Steps = 6;
        ReadOnlySpan<int> bayer = [0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5];
        var pixels = new byte[radius * 2 * radius * 2 * 4];
        for (int y = 0; y < radius * 2; y++)
            for (int x = 0; x < radius * 2; x++)
            {
                float far = new Vector2(x + .5f - radius, y + .5f - radius).Length() / radius, level = Math.Max(0, 1 - far) * Steps;
                float stepped = Math.Min(Steps, MathF.Floor(level + (bayer[y % 4 * 4 + x % 4] + .5f) / 16)) / Steps;
                int i = (y * radius * 2 + x) * 4;
                pixels[i] = pixels[i + 1] = pixels[i + 2] = 255;
                pixels[i + 3] = (byte)(stepped * 255);
            }
        return ImageTexture.CreateFromImage(Image.CreateFromData(radius * 2, radius * 2, false, Image.Format.Rgba8, pixels));
    }
}
