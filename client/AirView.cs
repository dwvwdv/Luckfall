using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>一張地圖空氣中飄的東西：花瓣、火星、落葉、塵光或細雨。</summary>
/// <param name="Drift">每秒移動幾個像素。</param>
/// <param name="Sway">左右搖擺的幅度；0 代表筆直前進。</param>
/// <param name="Twinkle">忽明忽暗。</param>
/// <param name="Density">數量是一般的幾倍。</param>
public sealed record Air(Color[] Colors, Vector2 Drift, Vector2 Size, float Sway, bool Twinkle = false, int Density = 1);

/// <summary>場景的空氣感。畫在平台與角色後面，不會擋住爆竹。</summary>
public partial class AirView(ArenaMap map) : Node2D
{
    /// <summary>平均幾格放一片。</summary>
    private const int TilesPerMote = 12;
    private readonly Air _air = Skies.Air(map, Skies.On(map));
    private float _time;

    public AirView() : this(Maps.Courtyard) { }

    public override void _Process(double delta)
    {
        _time += (float)delta;
        QueueRedraw();
    }

    public override void _Draw() { long t0 = System.Diagnostics.Stopwatch.GetTimestamp(); Draw0(); Perf.Drawn(GetType().Name, t0); }
    private void Draw0()
    {
        int count = map.Width * map.Height / TilesPerMote * _air.Density;
        for (int i = 0; i < count; i++)
        {
            // 每片的起點與快慢固定，位置只由時間決定，飄出場地就從另一側回來
            float speed = .7f + i % 7 * .1f, phase = i * 2.4f;
            float x = Mathf.PosMod(i * .7549f % 1 * map.PixelWidth + _air.Drift.X * speed * _time, map.PixelWidth);
            float y = Mathf.PosMod(i * .5698f % 1 * map.PixelHeight + _air.Drift.Y * speed * _time, map.PixelHeight);
            x += Mathf.Sin(_time * 1.3f * speed + phase) * _air.Sway;
            float alpha = _air.Twinkle ? .5f + .4f * Mathf.Sin(_time * 2 * speed + phase) : .8f;
            // 花瓣與葉子翻面時變窄
            bool turned = _air.Sway > 0 && !_air.Twinkle && Mathf.Sin(_time * 3 * speed + phase) > .3f;
            DrawRect(new Rect2(new Vector2(x, y).Round(), turned ? new(_air.Size.Y, _air.Size.X) : _air.Size), new Color(_air.Colors[i % _air.Colors.Length], alpha));
        }
    }
}
