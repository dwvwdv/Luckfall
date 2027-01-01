using Godot;

namespace Luckfall.Client;

/// <summary>遠處夜空的煙火，畫在背景圖上、場地後面。平常偶爾一朵，最後十秒愈放愈密，時辰到了連放一陣子。</summary>
/// <param name="sky">背景圖上看得到天空的範圍，煙火只在這裡綻放。</param>
public sealed partial class FireworkView(Rect2 sky) : Node2D
{
    private const float Rise = .7f, Life = 1.7f, Hurry = 10, Finale = 7;
    private const int Rays = 26, Trail = 6;
    private static readonly Color[] Colors = [new("ffd36b"), new("ff6a4d"), new("8fe0c0"), new("ff9ec4"), new("b9c8ff")];

    /// <param name="Size">綻放的半徑。</param>
    private readonly record struct Shell(Vector2 At, float Size, Color Color, Color Core, float Turn, float Born);

    private readonly List<Shell> _shells = [];
    // 三份背景各自起頭，接縫兩邊才不會同時開第一朵
    private float _time, _next = 1 + GD.Randf() * 1.6f, _since;
    /// <summary>上一幀畫了東西，最後一朵消失時還要再清一次。</summary>
    private bool _drew;
    /// <summary>連放時每一朵綻開的那一刻。</summary>
    public event Action? Boomed;

    /// <summary>離時辰到還有幾秒。</summary>
    public float Left { private get; set; } = float.MaxValue;

    public FireworkView() : this(default) { }

    public override void _Process(double delta)
    {
        _time += (float)delta;
        _since = Left <= 0 ? _since + (float)delta : 0;
        if (_since is > 0 and < Finale + Rise && _shells.Any(s => _time - s.Born >= Rise && _time - s.Born - delta < Rise)) Boomed?.Invoke();
        _shells.RemoveAll(s => _time - s.Born > Rise + Life);
        if (_time >= _next)
        {
            float size = (float)GD.RandRange(24, 44);
            Color color = Colors[GD.Randi() % Colors.Length];
            var at = new Vector2(sky.Position.X + GD.Randf() * sky.Size.X, sky.Position.Y + GD.Randf() * sky.Size.Y);
            _shells.Add(new(at.Round(), size, color, Colors[GD.Randi() % Colors.Length], GD.Randf(), _time));
            _next = _time + (Left > Hurry || _since > Finale ? 2.6f : Mathf.Lerp(.3f, 1.2f, Mathf.Max(0, Left) / Hurry)) * (float)GD.RandRange(.7, 1.3);
        }
        // 天上沒有煙火時不用每幀重畫，手機上三份背景一直重畫很吃力
        if (_shells.Count > 0 || _drew) QueueRedraw();
        _drew = _shells.Count > 0;
    }

    public override void _Draw()
    {
        foreach (Shell s in _shells)
        {
            float age = _time - s.Born;
            if (age < Rise)
            {
                // 往上竄的火星，愈高愈慢
                for (int i = 0; i < Trail; i++)
                {
                    float up = Mathf.Max(0, age / Rise - i * .06f);
                    Dot(s.At + new Vector2(0, (1 - up) * (1 - up) * 70), s.Color, (.9f - i * .14f) * Mathf.Min(1, up * 4));
                }
                continue;
            }
            float t = (age - Rise) / Life;
            for (int ray = 0; ray < Rays; ray++)
            {
                // 三條裡有一條短的當花心
                bool core = ray % 3 == 0;
                Vector2 way = Vector2.Right.Rotated((ray + s.Turn) * Mathf.Tau / Rays) * s.Size * (core ? .5f : 1);
                for (int i = 0; i < Trail; i++)
                {
                    float then = t - i * .03f;
                    if (then < 0) break;
                    // 一下子張開，之後慢慢往下垂；快熄的時候閃爍
                    Vector2 at = s.At + way * (1 - Mathf.Exp(-5 * then)) + new Vector2(0, 14 * then * then);
                    float glow = (1 - t) * (1 - i * .15f) * (t > .55f && (ray + (int)(_time * 14)) % 2 == 0 ? .35f : 1);
                    Dot(at, core ? s.Core : s.Color, glow, i == 0 && t < .6f ? 2 : 1);
                }
            }
        }
    }

    private void Dot(Vector2 at, Color color, float alpha, int size = 1) => DrawRect(new Rect2(at.Round(), new Vector2(size, size)), new Color(color, alpha));
}
