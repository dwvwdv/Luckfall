using System.Runtime.InteropServices;
using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>「夜黑風高」的夜色：整張場地蓋上一層暗色，自己與隊友身邊、火光、皇冠與寶物四周留出亮處。誰看得到誰由 <see cref="Night"/> 決定，這裡只管畫。</summary>
/// <param name="decor">場地的擺飾，燈籠與火盆在暗處還是亮的。</param>
public sealed partial class NightView(ArenaMap map, IEnumerable<(Art.Prop Prop, Vector2 Center)> decor, bool already) : Node2D
{
    /// <summary>一格暗色有幾個像素寬。</summary>
    private const int Cell = 2;
    private const float Depth = .8f, FallSeconds = .5f, FlashSeconds = .7f;
    private static readonly Color Ink = new("0b1020");
    private static readonly Dictionary<int, byte[]> Masks = [];

    private readonly int _wide = ((int)map.PixelWidth + Cell - 1) / Cell, _tall = ((int)map.PixelHeight + Cell - 1) / Cell;
    private byte[] _dark = [];
    private Image _image = null!;
    private ImageTexture _texture = null!;
    private readonly List<(Vector2 At, float Left)> _flashes = [];
    /// <summary>天黑了多少。中途加入與重播一開始就是黑的，不必再看一次天黑。</summary>
    private float _fallen = already ? 1 : 0;

    /// <summary>暗色上面的一圈圈微光，只是看得出燈在哪裡；沒有照亮四周，免得以為燈下看得到人。</summary>
    private readonly GlowView _lamps = new(decor);

    public NightView() : this(Maps.Courtyard, [], false) { }

    public override void _Ready()
    {
        _dark = new byte[_wide * _tall * 2];
        _image = Image.CreateFromData(_wide, _tall, false, Image.Format.La8, _dark);
        _texture = ImageTexture.CreateFromImage(_image);
        AddChild(_lamps);
    }

    /// <summary>爆炸的火光，很快暗下去。</summary>
    public void Burst(Vector2 at) => _flashes.Add((at, 1));

    /// <summary>天黑或天亮，再把所有的光重新照一次。</summary>
    /// <param name="fall">現在該不該是黑的：倒數時先看清楚場地，時辰到就天亮。</param>
    public void Shine(bool fall, IEnumerable<(Vector2 At, float Radius)> lights, float delta)
    {
        _fallen = Mathf.MoveToward(_fallen, fall ? 1 : 0, delta / FallSeconds);
        Visible = _fallen > 0;
        _lamps.Modulate = new(1, 1, 1, _fallen);
        for (int i = _flashes.Count - 1; i >= 0; i--)
        {
            _flashes[i] = (_flashes[i].At, _flashes[i].Left - delta / FlashSeconds);
            if (_flashes[i].Left <= 0) _flashes.RemoveAt(i);
        }
        if (!Visible) return;
        MemoryMarshal.Cast<byte, ushort>(_dark.AsSpan()).Fill(ushort.MaxValue);
        foreach ((Vector2 at, float radius) in lights) Light(at, radius, 1);
        foreach ((Vector2 at, float left) in _flashes) Light(at, 80, Math.Min(1, left * 2));
        _image.SetData(_wide, _tall, false, Image.Format.La8, _dark);
        _texture.Update(_image);
        QueueRedraw();
    }

    private void Light(Vector2 at, float radius, float strength)
    {
        int r = Mathf.CeilToInt(radius / Cell), side = r * 2, left = Mathf.RoundToInt(at.X / Cell) - r, top = Mathf.RoundToInt(at.Y / Cell) - r;
        if (!Masks.TryGetValue(r, out byte[]? mask)) Masks[r] = mask = Mask(r);
        int force = (int)(strength * 256);
        for (int y = Math.Max(0, -top); y < side && top + y < _tall; y++)
            for (int x = Math.Max(0, -left); x < side && left + x < _wide; x++)
            {
                byte shade = (byte)(255 - ((255 - mask[y * side + x]) * force >> 8));
                ref byte dark = ref _dark[((top + y) * _wide + left + x) * 2 + 1];
                if (shade < dark) dark = shade;
            }
    }

    /// <summary>中間全亮，靠近邊緣才分幾階用網點暗下去；最外圈剛好是全暗。</summary>
    private static byte[] Mask(int r)
    {
        const int Steps = 5;
        const float Clear = .72f;
        ReadOnlySpan<int> bayer = [0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5];
        var mask = new byte[r * 2 * r * 2];
        for (int y = 0; y < r * 2; y++)
            for (int x = 0; x < r * 2; x++)
            {
                float far = new Vector2(x + .5f - r, y + .5f - r).Length() / r, level = Mathf.Clamp((far - Clear) / (1 - Clear), 0, 1) * Steps;
                mask[y * r * 2 + x] = (byte)(255 * Math.Min(Steps, (int)(level + (bayer[y % 4 * 4 + x % 4] + .5f) / 16)) / Steps);
            }
        return mask;
    }

    public override void _Draw()
    {
        const float Beyond = 2000;
        var shade = new Color(Ink, Depth * _fallen);
        float w = _wide * Cell, h = _tall * Cell;
        DrawTextureRect(_texture, new(0, 0, w, h), false, shade);
        // 場地外面也要暗
        DrawRect(new(-Beyond, -Beyond, w + Beyond * 2, Beyond), shade);
        DrawRect(new(-Beyond, h, w + Beyond * 2, Beyond), shade);
        DrawRect(new(-Beyond, 0, Beyond, h), shade);
        DrawRect(new(w, 0, Beyond, h), shade);
    }
}
