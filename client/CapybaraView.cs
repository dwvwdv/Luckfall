using Godot;

namespace Luckfall.Client;

/// <summary>溫泉的水豚：平常動也不動，附近爆炸或有人從身邊衝過去時睜開眼，頭上的橘子跳起來再落回原位。</summary>
public partial class CapybaraView : Node2D
{
    /// <summary>橘子在圖裡的範圍。</summary>
    private static readonly Rect2 Orange = new(10, 4, 7, 6);
    private const float Gravity = 420, BlastReach = 150, BodyReach = 26;
    private static readonly Color Faded = new(1, 1, 1, .5f);

    private sealed class Animal(Vector2 foot)
    {
        public readonly Vector2 Foot = foot;
        /// <summary>橘子離頭頂多高、跳起時的速度，以及這一跳已經多久、總共多久。</summary>
        public float Height, Rise, Air, Flight;
        /// <summary>還會睜著眼多久。</summary>
        public float Awake;
    }

    private readonly List<Animal> _animals = [];

    public void Add(Vector2 foot) => _animals.Add(new(foot));

    public void Shake(Vector2 at, float force)
    {
        foreach (Animal a in _animals)
            if (a.Foot.DistanceTo(at) is var far && far < BlastReach * force) Hop(a, Mathf.Lerp(150, 80, far / (BlastReach * force)));
    }

    public void Brush(Vector2 body, Vector2 velocity)
    {
        if (velocity.LengthSquared() < 3600) return;
        foreach (Animal a in _animals) if (a.Awake <= 0 && (a.Foot - new Vector2(0, 14)).DistanceTo(body) < BodyReach) Hop(a, 60);
    }

    private static void Hop(Animal a, float speed)
    {
        a.Awake = 1.2f;
        // 還在半空就等它落下，連續爆炸才不會越頂越高
        if (a.Height > 0) return;
        (a.Rise, a.Air, a.Flight) = (speed, 0, speed * 2 / Gravity);
    }

    public override void _Process(double delta)
    {
        bool moving = false;
        foreach (Animal a in _animals)
        {
            if (a.Awake <= 0) continue;
            moving = true;
            a.Awake -= (float)delta;
            a.Air += (float)delta;
            a.Height = a.Air < a.Flight ? a.Rise * a.Air - Gravity / 2 * a.Air * a.Air : 0;
        }
        if (moving) QueueRedraw();
    }

    public override void _Draw() { long t0 = System.Diagnostics.Stopwatch.GetTimestamp(); Draw0(); Perf.Drawn(GetType().Name, t0); }
    private void Draw0()
    {
        Rect2 cell = Art.CellOf(Art.Prop.Capybara);
        foreach (Animal a in _animals)
        {
            Vector2 at = a.Foot - new Vector2(16, 32);
            void Part(Rect2 part) => DrawTextureRectRegion(Art.Scenery, new Rect2(at + part.Position, part.Size), new Rect2(cell.Position + part.Position, part.Size), Faded);
            // 橘子以外的部分
            Part(new(0, Orange.Position.Y, Orange.Position.X, Orange.Size.Y));
            Part(new(Orange.End.X, Orange.Position.Y, 32 - Orange.End.X, Orange.Size.Y));
            Part(new(0, Orange.End.Y, 32, 32 - Orange.End.Y));
            if (a.Awake > 0)
            {
                DrawRect(new(at + new Vector2(12, 12), new(3, 3)), new Color(Palette.Paper, .8f));
                DrawRect(new(at + new Vector2(12, 12), new(2, 2)), new Color(Palette.Ink, .9f));
            }
            // 高高跳起時在空中轉一圈，每次轉四分之一圈才不會糊掉
            int turn = a.Height > 0 && a.Rise > 110 ? (int)(a.Air / a.Flight * 4) : 0;
            Vector2 middle = Orange.GetCenter();
            DrawSetTransform(at + middle - new Vector2(0, Mathf.Round(a.Height)), turn * Mathf.Pi / 2);
            DrawTextureRectRegion(Art.Scenery, new Rect2(-Orange.Size / 2, Orange.Size), new Rect2(cell.Position + Orange.Position, Orange.Size), Faded);
            DrawSetTransform(Vector2.Zero);
        }
    }
}
