using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>停在平台上的麻雀：有人靠近或附近爆炸就整群飛走，安靜一陣子再換個地方飛回來。純裝飾，各人看到的不必一樣。</summary>
public partial class BirdView(ArenaMap map) : Node2D
{
    private const int S = ArenaMap.TileSize, Flocks = 4;
    private const float BodyReach = 60, BlastReach = 190, Away = 2.2f, Landing = 1.1f, Calm = 130;

    // 每個字一個像素：k 描邊、b 背、w 肚、o 嘴；頭朝右
    private static readonly string[] Sitting =
    [
        "......kkk..",
        ".....kbbbk.",
        ".....kbkwoo",
        "..kkkbbwwk.",
        "kkbbbbwwwk.",
        ".kkbbwwwk..",
        "...kkkkk...",
        "....k.k....",
    ];
    private static readonly string[] Pecking =
    [
        "...........",
        "kk.........",
        ".kbkkkk....",
        "..kbbbbkkk.",
        "..kbbbbbbbk",
        "...kwwwwkwk",
        "....kkkkwoo",
        "....k.k.kk.",
    ];
    private static readonly string[] WingsUp =
    [
        "..kk.......",
        "..kbkk.kkk.",
        "...kbbkbbbk",
        "k..kbbbbkwo",
        "kkkbbbbwwk.",
        ".kkbbwwwk..",
        "...kkkkk...",
        "...........",
    ];
    private static readonly string[] WingsDown =
    [
        "...........",
        ".......kkk.",
        "......kbbbk",
        "kkkkkkbbkwo",
        ".kbbbbbbwk.",
        "..kkbbbkk..",
        "..kbbbk....",
        "..kkkk.....",
    ];
    private static readonly Dictionary<char, Color> Ink = new() { ['k'] = new("3a302c"), ['b'] = new("8a6448"), ['w'] = new("e4d6bc"), ['o'] = new("c08a3c") };

    private static readonly Dictionary<string[], Texture2D> Pictures = [];

    private sealed class Bird
    {
        /// <summary>停的地方、飛走的方向，以及動作錯開的時間。</summary>
        public Vector2 Foot, Flee;
        public float Delay, Phase;
        public bool Left;
    }

    private sealed class Flock
    {
        public Bird[] Birds = [];
        public Vector2 Middle;
        /// <summary>這個狀態過了多久；Home 是停著，否則是飛走中或不在場。</summary>
        public float Time, Absent;
        public State Now;
    }

    private enum State : byte { Home, Fleeing, Gone, Coming }

    private readonly List<Vector2> _perches = [.. Perches(map)];
    private readonly List<Flock> _flocks = [];
    private readonly Vector2[] _bodies = new Vector2[8];
    private readonly RandomNumberGenerator _dice = new();
    private int _body, _frame;
    private float _time;

    public BirdView() : this(Maps.Courtyard) { }

    /// <summary>有沒有麻雀：白天、戶外、沒有雨雪的場地。</summary>
    public static bool Lives(ArenaMap map) =>
        (Art.ThemeOf(map).Ambience == "birds" || map.Look == Maps.Cliff || map.Look == Maps.Dyeworks) && Skies.On(map) is (Weather.Usual or Weather.Mist);

    /// <summary>左右都還有兩格地面、上面沒東西的地方。</summary>
    private static IEnumerable<Vector2> Perches(ArenaMap map)
    {
        bool Top(int x, int y) => map.At(x, y) is Tile.Solid or Tile.OneWay && map.At(x, y - 1) == Tile.Empty && !map.WaterAt(x, y - 1) && map.BeltAt(x, y) == 0;
        for (int y = 3; y < map.Height; y++)
            for (int x = 3; x < map.Width - 3; x++)
                if (Top(x - 1, y) && Top(x, y) && Top(x + 1, y)) yield return new((x + .5f) * S, y * S);
    }

    public override void _Ready()
    {
        if (_perches.Count == 0) return;
        for (int i = 0; i < Flocks; i++)
        {
            var flock = new Flock { Now = State.Gone, Absent = 0 };
            _flocks.Add(flock);
            // 開場就停著，不必從外面飛進來
            Settle(flock);
            (flock.Now, flock.Time) = (State.Home, 0);
        }
    }

    /// <summary>換一個附近沒有人、也沒有別群的地方；找不到就等一下再試。</summary>
    private bool Settle(Flock flock)
    {
        for (int tries = 0; tries < 12; tries++)
        {
            Vector2 spot = _perches[_dice.RandiRange(0, _perches.Count - 1)];
            if (_bodies.Any(b => b.DistanceTo(spot) < Calm) || _flocks.Any(f => f != flock && f.Now != State.Gone && f.Middle.DistanceTo(spot) < Calm)) continue;
            flock.Middle = spot;
            flock.Birds = [.. Enumerable.Range(0, _dice.RandiRange(2, 4)).Select(i => new Bird
            {
                Foot = spot + new Vector2(i * 13 - 18 + _dice.RandiRange(-2, 2), 0),
                Delay = _dice.RandfRange(0, .18f),
                Phase = _dice.RandfRange(0, 10),
                Left = _dice.Randf() < .5f,
            })];
            return true;
        }
        return false;
    }

    public void Shake(Vector2 at, float force)
    {
        foreach (Flock f in _flocks) if (f.Middle.DistanceTo(at) < BlastReach * force) Scare(f, at);
    }

    public void Brush(Vector2 body)
    {
        _bodies[_body++ % _bodies.Length] = body;
        foreach (Flock f in _flocks) if (f.Middle.DistanceTo(body) < BodyReach) Scare(f, body);
    }

    private void Scare(Flock flock, Vector2 from)
    {
        if (flock.Now != State.Home) return;
        (flock.Now, flock.Time) = (State.Fleeing, 0);
        foreach (Bird b in flock.Birds)
        {
            float side = b.Foot.X >= from.X ? 1 : -1;
            b.Left = side < 0;
            b.Flee = new(side * _dice.RandfRange(110, 190), _dice.RandfRange(-190, -130));
        }
    }

    public override void _Process(double delta)
    {
        float step = (float)delta;
        _time += step;
        bool flying = false;
        foreach (Flock f in _flocks)
        {
            f.Time += step;
            flying |= f.Now is State.Fleeing or State.Coming;
            if (f.Now == State.Fleeing && f.Time > Away + .2f) (f.Now, f.Time, f.Absent) = (State.Gone, 0, _dice.RandfRange(9, 18));
            else if (f.Now == State.Gone && f.Time > f.Absent)
            {
                if (Settle(f)) f.Now = State.Coming;
                (f.Time, f.Absent) = (0, 3);
            }
            else if (f.Now == State.Coming && f.Time > Landing + .2f) (f.Now, f.Time) = (State.Home, 0);
        }
        // 停著時一秒換幾次姿勢就夠，不必每格重畫
        int frame = (int)(_time * 5);
        if (!flying && frame == _frame) return;
        _frame = frame;
        QueueRedraw();
    }

    public override void _Draw()
    {
        foreach (Flock f in _flocks)
        {
            if (f.Now == State.Gone) continue;
            foreach (Bird b in f.Birds)
            {
                float t = f.Time - b.Delay;
                bool flap = (int)((_time + b.Phase) * 14) % 2 == 0;
                if (f.Now == State.Fleeing && t > 0)
                {
                    Vector2 at = b.Foot + b.Flee * t + new Vector2(0, -40 * t * t);
                    Stamp(flap ? WingsUp : WingsDown, at, b.Left, Mathf.Clamp((Away - t) * 2, 0, 1));
                }
                else if (f.Now == State.Coming && t < Landing)
                {
                    // 從斜上方滑下來，越近越慢
                    float left = 1 - Mathf.Max(0, t) / Landing;
                    Vector2 at = b.Foot + new Vector2(b.Left ? 120 : -120, -90) * left * left;
                    Stamp(flap ? WingsUp : WingsDown, at, b.Left, Mathf.Min(1, (1 - left) * 4));
                }
                else
                {
                    // 大多站著，偶爾低頭啄兩下，偶爾轉身
                    float beat = (_time + b.Phase) % 5;
                    bool peck = beat < 1 && (int)(beat * 5) % 2 == 0;
                    bool turned = (int)((_time + b.Phase) / 5) % 3 == 0;
                    Stamp(peck ? Pecking : Sitting, b.Foot, b.Left != turned, 1);
                }
            }
        }
    }

    /// <param name="foot">腳底中央。</param>
    private void Stamp(string[] rows, Vector2 foot, bool left, float alpha)
    {
        Texture2D bird = Drawn(rows);
        Vector2 size = bird.GetSize();
        // 寬度給負的就是左右翻面
        DrawTextureRect(bird, new Rect2((foot - new Vector2(5, size.Y)).Round(), new(left ? -size.X : size.X, size.Y)), false, new Color(1, 1, 1, alpha));
    }

    private static Texture2D Drawn(string[] rows)
    {
        if (Pictures.TryGetValue(rows, out Texture2D? done)) return done;
        Image image = Image.CreateEmpty(rows[0].Length, rows.Length, false, Image.Format.Rgba8);
        for (int y = 0; y < rows.Length; y++)
            for (int x = 0; x < rows[y].Length; x++)
                if (Ink.TryGetValue(rows[y][x], out Color c)) image.SetPixel(x, y, c);
        return Pictures[rows] = ImageTexture.CreateFromImage(image);
    }
}
