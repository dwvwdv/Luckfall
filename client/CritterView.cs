using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>
/// 場地上的小動物：平台上的麻雀、雲海的仙鶴、石窟頂倒掛的蝙蝠、水底的魚群。有人靠近或附近爆炸就整群散開，安靜一陣子再換個地方回來。
/// 純裝飾，各人看到的不必一樣。
/// </summary>
public partial class CritterView(ArenaMap map) : Node2D
{
    private const int S = ArenaMap.TileSize, Flocks = 4;
    private const float BodyReach = 60, BlastReach = 190, Away = 2.2f, Landing = 1.1f, Calm = 130;

    // 每個字一個像素：k 描邊、b 背、w 肚、o 嘴、e 眼睛；頭朝右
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
    private static readonly string[] BatAsleep =
    [
        "..n.n..",
        "..npn..",
        ".npppn.",
        ".npppn.",
        ".nnpnn.",
        ".npppn.",
        "..npn..",
        "..n.n..",
    ];
    private static readonly string[] BatAwake =
    [
        "..n.n..",
        "..npn..",
        ".npppn.",
        ".npppn.",
        ".nnpnn.",
        ".nepen.",
        "..npn..",
        "..n.n..",
    ];
    private static readonly string[] BatUp =
    [
        "nn.........nn",
        "npnn.n.n.nnpn",
        ".nppnpppnppn.",
        "..nppepeppn..",
        "...nnpppnn...",
        ".....npn.....",
        "......n......",
    ];
    private static readonly string[] BatDown =
    [
        ".....n.n.....",
        "...nnpppnn...",
        "..nppepeppn..",
        ".nppnpppnppn.",
        "npn..npn..npn",
        "nn....n....nn",
        ".............",
    ];
    private static readonly string[] FishLeft =
    [
        "....ddd...",
        "d..dccccd.",
        "cddcsssskd",
        "ccsssssssd",
        "cddssssdd.",
        "d..dddd...",
    ];
    private static readonly string[] FishRight =
    [
        "....ddd...",
        "...dccccd.",
        ".ddcsssskd",
        ".csssssssd",
        ".ddssssdd.",
        "...dddd...",
    ];
    private static readonly string[] CraneStanding =
    [
        "..........rr....",
        ".........awwa...",
        ".........awmyyy.",
        "..........mma...",
        "..........mm....",
        ".........mm.....",
        "...aaaaawwa.....",
        "..awwwwwwwwa....",
        ".mwwwwwwwwwa....",
        "mmmgwwwwwwa.....",
        "mmmmggwwwa......",
        "..m..aaaa.......",
        "......m.m.......",
        "......m.m.......",
        "......m.m.......",
        "......m.m.......",
        "......mmmm......",
    ];
    private static readonly string[] CranePreening =
    [
        "................",
        "................",
        "................",
        "................",
        ".........mm.....",
        "........mmmm....",
        "...aaaaawwamm...",
        "..awwwwwwwwamm..",
        ".mwwwwwwwwwa.m..",
        "mmmgwwwwwwa.mm..",
        "mmmmggwwwa.awmr.",
        "..m..aaaa..awwr.",
        "......m.m...yy..",
        "......m.m...y...",
        "......m.m.......",
        "......m.m.......",
        "......mmmm......",
    ];
    private static readonly string[] CraneUp =
    [
        "......mm...............",
        "......mwmm.............",
        ".......mwwm............",
        ".......mwwwm...........",
        "........awwwa..........",
        "........awwwwa.....rr..",
        ".....aaaawwwwwaammmwmyy",
        "mmmmmgwwwwwwwwwmmm..a..",
        "....mmaaawwwwaa........",
        ".......................",
        ".......................",
        ".......................",
    ];
    private static readonly string[] CraneDown =
    [
        ".......................",
        ".......................",
        ".......................",
        ".......................",
        ".......................",
        "...................rr..",
        ".....aaaaaaaaaaammmwmyy",
        "mmmmmgwwwwwwwwwmmm..a..",
        "....mmaawwwwwaa........",
        "........gwwwwa.........",
        ".......mwwwa...........",
        "......mmmm.............",
    ];
    private static readonly Dictionary<char, Color> Ink = new() { ['a'] = new("a9aed0"), ['m'] = new("7276a6"), ['g'] = new("c3c8de"), ['r'] = new("d8443c"), ['y'] = new("c9b06a"), ['k'] = new("3a302c"), ['b'] = new("8a6448"), ['w'] = new("e4d6bc"), ['o'] = new("c08a3c"), ['n'] = new("17121c"), ['p'] = new("6b5478"), ['e'] = new("f0c060"), ['d'] = new("2f6a78"), ['s'] = new("bfe4e0"), ['c'] = new("e88a70") };

    private static readonly Dictionary<string[], Texture2D> Pictures = [];

    private sealed class Critter
    {
        /// <summary>停的地方、飛走的方向，以及動作錯開的時間。</summary>
        public Vector2 Foot, Flee;
        public float Delay, Phase;
        public bool Left;
    }

    private sealed class Flock
    {
        public Critter[] Members = [];
        public Vector2 Middle;
        /// <summary>這個狀態過了多久；Home 是停著，否則是飛走中或不在場。</summary>
        public float Time, Absent;
        public State Now;
    }

    private enum State : byte { Home, Fleeing, Gone, Coming }

    private readonly Kind _kind = KindOf(map) ?? Kind.Sparrow;
    private readonly List<Vector2> _perches = [.. Perches(map, KindOf(map) ?? Kind.Sparrow)];
    private readonly List<Flock> _flocks = [];
    private readonly Vector2[] _bodies = new Vector2[8];
    private readonly RandomNumberGenerator _dice = new();
    private int _body, _frame;
    private float _time;

    public CritterView() : this(Maps.Courtyard) { }

    private enum Kind : byte { Sparrow, Bat, Fish, Crane }

    public static bool Lives(ArenaMap map) => KindOf(map) != null;

    /// <summary>麻雀在白天的戶外、沒有雨雪時才有。</summary>
    private static Kind? KindOf(ArenaMap map) =>
        map.Sunken ? Kind.Fish
        : map.Look == Maps.Grotto ? Kind.Bat
        : map.Look == Maps.CloudSea ? Kind.Crane
        : (Art.ThemeOf(map).Ambience == "birds" || map.Look == Maps.Cliff || map.Look == Maps.Dyeworks) && Skies.On(map) is (Weather.Usual or Weather.Mist) ? Kind.Sparrow
        : null;

    /// <summary>容得下一群的地方：麻雀要三格寬的地面，蝙蝠要三格寬的岩頂，魚要一片空著的水。</summary>
    private static IEnumerable<Vector2> Perches(ArenaMap map, Kind kind)
    {
        bool Open(int x, int y) => map.At(x, y) == Tile.Empty && !map.PassageAt(x, y);
        // 上方是上升氣流、橫風或泉水的不停：站在風裡不動、泉水噴了也不飛，看起來很怪
        bool Top(int x, int y) => map.At(x, y) is Tile.Solid or Tile.OneWay && !map.CloudAt(x, y) && Open(x, y - 1) && !map.WaterAt(x, y - 1) && map.BeltAt(x, y) == 0
            && !map.WindAt(x, y - 1) && map.GustAt(x, y - 1) == 0 && !map.GeyserAt(x, y - 1);
        bool Roof(int x, int y) => map.At(x, y) == Tile.Solid && Open(x, y + 1) && Open(x, y + 2) && !map.WaterAt(x, y + 1);
        // 魚游的地方不能是水泡或泉水，衝上來的人一直把牠們嚇走
        bool Clear(int x, int y) => Open(x, y - 1) && Open(x, y) && Open(x, y + 1) && !map.WindAt(x, y) && !map.GeyserAt(x, y);
        Func<int, int, bool> fits = kind switch { Kind.Bat => Roof, Kind.Fish => Clear, _ => Top };
        for (int y = kind is Kind.Sparrow or Kind.Crane ? 3 : 0; y < map.Height; y++)
            for (int x = 3; x < map.Width - 3; x++)
                // 一群魚散開又左右游，比三格寬，要留五格才不會游進牆裡
                if (fits(x - 1, y) && fits(x, y) && fits(x + 1, y) && (kind != Kind.Fish || fits(x - 2, y) && fits(x + 2, y))) yield return new((x + .5f) * S, (kind is Kind.Sparrow or Kind.Crane ? y : y + 1) * S);
    }

    public override void _Ready()
    {
        if (_perches.Count == 0) return;
        // 還沒看到人時當作大家站在出生點，開場才不會停在誰腳邊、第一下就飛走；沒有出生點的格子放到場外，不要當成有人站在左上角
        IReadOnlyList<Vec2> spawns = map.PlayerSpawns;
        for (int i = 0; i < _bodies.Length; i++) _bodies[i] = spawns.Count > 0 ? new(spawns[i % spawns.Count].X, spawns[i % spawns.Count].Y) : new(-1e6f, -1e6f);
        for (int i = 0; i < Flocks; i++)
        {
            var flock = new Flock { Now = State.Gone, Absent = 0 };
            _flocks.Add(flock);
            // 開場就停著，不必從外面飛進來；找不到地方就晚點再飛來，不要留一群空的佔著左上角
            if (Settle(flock)) (flock.Now, flock.Time) = (State.Home, 0);
            else flock.Absent = 3;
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
            flock.Members = [.. Enumerable.Range(0, _kind switch { Kind.Fish => _dice.RandiRange(4, 6), Kind.Crane => _dice.RandiRange(1, 2), _ => _dice.RandiRange(2, 4) }).Select(i => new Critter
            {
                Foot = spot + (_kind == Kind.Fish ? new(i % 3 * 14 - 14 + _dice.RandiRange(-3, 3), i / 3 * 9 - 4 + _dice.RandiRange(-2, 2)) : _kind == Kind.Crane ? new(i * 22 - 10 + _dice.RandiRange(-2, 2), 0) : new(i * 13 - 18 + _dice.RandiRange(-2, 2), 0)),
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
        foreach (Critter b in flock.Members)
        {
            float side = b.Foot.X >= from.X ? 1 : -1;
            b.Left = side < 0;
            // 蝙蝠先往下掉再飛開，魚往旁邊竄
            b.Flee = _kind switch
            {
                Kind.Bat => new(side * _dice.RandfRange(120, 200), _dice.RandfRange(20, 70)),
                Kind.Fish => new(side * _dice.RandfRange(150, 230), _dice.RandfRange(-40, 40)),
                Kind.Crane => new(side * _dice.RandfRange(90, 130), _dice.RandfRange(-95, -70)),
                _ => new(side * _dice.RandfRange(110, 190), _dice.RandfRange(-190, -130)),
            };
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
            flying |= _kind == Kind.Fish || f.Now is State.Fleeing or State.Coming;
            if (f.Now == State.Fleeing && f.Time > Away + .2f) (f.Now, f.Time, f.Absent) = (State.Gone, 0, _dice.RandfRange(9, 18));
            else if (f.Now == State.Gone && f.Time > f.Absent)
            {
                if (Settle(f)) f.Now = State.Coming;
                (f.Time, f.Absent) = (0, 3);
            }
            else if (f.Now == State.Coming && f.Time > Landing + .2f) (f.Now, f.Time) = (State.Home, 0);
        }
        // 停著時一秒換幾次姿勢就夠，不必每格重畫；魚一直在游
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
            float swim = (_time + f.Middle.X) * .35f;
            foreach (Critter b in f.Members)
            {
                float t = f.Time - b.Delay;
                // 魚群慢慢來回游，每條再各自上下漂一點；竄開與游回來時也算進去才不會跳一下
                Vector2 foot = _kind == Kind.Fish ? b.Foot + new Vector2(Mathf.Sin(swim) * 14, Mathf.Sin(_time * 1.3f + b.Phase) * 2) : b.Foot;
                bool flap = (int)((_time + b.Phase) * (_kind switch { Kind.Fish => 9, Kind.Crane => 5, _ => 14 })) % 2 == 0;
                string[] moving = _kind switch { Kind.Bat => flap ? BatUp : BatDown, Kind.Fish => flap ? FishLeft : FishRight, Kind.Crane => flap ? CraneUp : CraneDown, _ => flap ? WingsUp : WingsDown };
                if (f.Now == State.Fleeing && t > 0)
                {
                    Vector2 at = foot + b.Flee * t + new Vector2(0, _kind == Kind.Fish ? 0 : _kind == Kind.Bat ? -90 * t * t : -40 * t * t);
                    // 蝙蝠飛得忽高忽低
                    if (_kind == Kind.Bat) at.Y += Mathf.Sin((t + b.Phase) * 11) * 6 * Mathf.Min(1, t * 3);
                    Stamp(moving, at, b.Left, Mathf.Clamp((Away - t) * 2, 0, 1));
                }
                else if (f.Now == State.Coming && t < Landing)
                {
                    // 麻雀從斜上方滑下來，蝙蝠從下方飛上去，魚從旁邊游來，越近越慢
                    float left = 1 - Mathf.Max(0, t) / Landing;
                    Vector2 at = foot + new Vector2(b.Left ? 120 : -120, _kind == Kind.Fish ? 0 : _kind == Kind.Bat ? 50 : -90) * left * left;
                    Stamp(moving, at, b.Left, Mathf.Min(1, (1 - left) * 4));
                }
                else if (_kind == Kind.Bat)
                {
                    // 收著翅膀倒掛，偶爾睜開眼睛
                    Stamp((_time + b.Phase) % 4 < .8f ? BatAwake : BatAsleep, foot, b.Left, 1);
                }
                else if (_kind == Kind.Fish)
                {
                    Stamp((int)((_time + b.Phase) * 3) % 2 == 0 ? FishLeft : FishRight, foot, Mathf.Cos(swim) < 0, 1);
                }
                else if (_kind == Kind.Crane)
                {
                    // 站得很久，偶爾彎下脖子理毛
                    Stamp((_time + b.Phase) % 9 < 2.4f ? CranePreening : CraneStanding, foot, b.Left, 1);
                }
                else
                {
                    // 大多站著，偶爾低頭啄兩下，偶爾轉身
                    float beat = (_time + b.Phase) % 5;
                    bool peck = beat < 1 && (int)(beat * 5) % 2 == 0;
                    bool turned = (int)((_time + b.Phase) / 5) % 3 == 0;
                    Stamp(peck ? Pecking : Sitting, foot, b.Left != turned, 1);
                }
            }
        }
    }

    /// <param name="foot">腳底中央；蝙蝠倒掛著，給的是上緣中央。</param>
    private void Stamp(string[] rows, Vector2 foot, bool left, float alpha)
    {
        Texture2D picture = Drawn(rows);
        Vector2 size = picture.GetSize();
        // 寬度給負的就是左右翻面
        DrawTextureRect(picture, new Rect2((foot - new Vector2((int)size.X / 2, _kind == Kind.Bat ? 0 : size.Y)).Round(), new(left ? -size.X : size.X, size.Y)), false, new Color(1, 1, 1, alpha));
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
