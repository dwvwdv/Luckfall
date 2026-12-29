using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>同一張場地每局的天候。只換遠景的顏色、飄落的東西與環境聲，人物、平台與玩法都不變。</summary>
public static class Skies
{
    private static readonly string[] Names = ["平常", "細雨", "薄霧", "飄雪", "月夜", "流星", "鯨影"];

    /// <summary>這一局抽到的天候；重播與存成圖片時沿用同一個。</summary>
    public static Weather Today { get; set; }

    /// <summary>這張場地除了平常的樣子還會有什麼天候；室內與本來就下雪的沒有，水底只有鯨影。</summary>
    public static Weather[] Of(ArenaMap map)
    {
        if (map.Sunken) return [Weather.Whale];
        ArenaMap look = map.Look;
        if (look == Maps.Courtyard || look == Maps.Cliff || look == Maps.HotSpring) return [Weather.Rain, Weather.Mist, Weather.Snow, Weather.Night];
        if (look == Maps.Leitai || look == Maps.BambooGrove) return [Weather.Rain, Weather.Mist, Weather.Night];
        if (look == Maps.Market) return [Weather.Rain, Weather.Mist, Weather.Meteor];
        if (look == Maps.Lanterns) return [Weather.Mist, Weather.Snow, Weather.Meteor];
        if (look == Maps.Dyeworks) return [Weather.Rain, Weather.Night];
        if (look == Maps.Beacon) return [Weather.Snow, Weather.Night];
        if (look == Maps.FrozenRiver) return [Weather.Mist, Weather.Night];
        if (look == Maps.Ferry) return [Weather.Mist];
        if (look == Maps.CloudSea) return [Weather.Meteor];
        return [];
    }

    public static string NameOf(Weather w) => Names[(int)w];

    /// <summary>一半的時候是平常的樣子，其餘平分。</summary>
    public static Weather Pick(ArenaMap map, uint roll)
    {
        Weather[] others = Of(map);
        return others.Length == 0 || roll % 2 == 0 ? Weather.Usual : others[roll / 2 % others.Length];
    }

    /// <summary>
    /// 連線時大家要看到同樣的天候，所以由場地與這一局是哪十分鐘開始的算出來，不必多傳東西；中途加入的人也一樣。
    /// 各人的時鐘差很多時可能對不上，那只是畫面不同。
    /// </summary>
    public static uint Roll(ArenaMap map, int tick, DateTimeOffset now)
    {
        long began = now.ToUnixTimeSeconds() - tick / MatchConfig.TickRate;
        return Hash($"{map.Name}{began / 600}");
    }

    /// <summary>今日場地那天的天候，每個人都一樣；平常的樣子和其他天候機會相同。</summary>
    public static Weather Daily(ArenaMap map) =>
        Of(map) is var others && Hash(SoloRecords.Today) % (others.Length + 1) is > 0 and var pick ? others[pick - 1] : Weather.Usual;

    private static uint Hash(string text)
    {
        uint roll = 2166136261;
        foreach (char c in text) roll = (roll ^ c) * 16777619;
        return roll ^ roll >> 15;
    }

    /// <summary>抽到的天候不適合這張場地（例如主頁的示範對局）時，照平常的樣子。自己畫的場地指定了天候就用那個。</summary>
    public static Weather On(ArenaMap map) => (map.Sky ?? Today) is var w && Of(map).Contains(w) ? w : Weather.Usual;

    /// <summary>這一局的遠景是暗的：夜晚或室內的場地，或是白天的場地遇上月夜。</summary>
    public static bool Dark(ArenaMap map) => Art.ThemeOf(map).Dim || On(map) == Weather.Night;

    /// <summary>場地的名字，天候不同時一起寫出來。</summary>
    public static string Title(ArenaMap map) => On(map) is var w && w == Weather.Usual ? map.Name : $"{map.Name}・{NameOf(w)}";

    /// <summary>遠景乘上的顏色：雨雪天暗一點，飄落的東西才看得到。</summary>
    public static Color Tint(Weather w) => w switch
    {
        Weather.Rain => new(.84f, .9f, .96f),
        Weather.Snow => new(.84f, .89f, .97f),
        Weather.Night => new(.32f, .38f, .6f),
        _ => Colors.White,
    };

    /// <summary>空氣中飄的東西。</summary>
    public static Air Air(ArenaMap map, Weather w)
    {
        Art.Theme theme = Art.ThemeOf(map);
        return w switch
        {
            Weather.Rain => new(theme.Dim ? [new("8fa6d0"), new("b4c4e4")] : [new("6a8894"), new("88a4aa")], new(-40, 330), new(1, 12), 0, Density: 3),
            Weather.Snow => new([new("ffffff"), new("dce8f4")], new(-12, 32), new(2, 2), 16, Density: 3),
            // 雪地與烽火台仍是雪花與火星，其他場地換成螢火蟲
            Weather.Night when map.Look != Maps.FrozenRiver && map.Look != Maps.Beacon => new([new("d8f080"), new("f4e890")], new(5, -4), new(2, 2), 14, Twinkle: true),
            _ => theme.Air,
        };
    }

    public static Tune Tune(Art.Theme theme, Weather w) => w == Weather.Night && !theme.Flowing && !theme.Festive ? Client.Tune.Night : theme.Tune;

    public static string Ambience(Art.Theme theme, Weather w) => w switch { Weather.Rain => "rain", Weather.Snow => "wind", Weather.Night when theme.Ambience == "birds" => "crickets", _ => theme.Ambience };
}

/// <summary>遠景前面緩緩飄過的薄霧，在平台與人物後面，所以平台反而更清楚。</summary>
public partial class MistView(ArenaMap map) : Node2D
{
    private const int Wide = 256, Tall = 64, Scaled = 2;
    private static Texture2D? _cloud;
    private readonly Color _tone = Art.ThemeOf(map).Dim ? Art.ThemeOf(map).Sky.Lightened(.35f) : Art.ThemeOf(map).Sky.Lightened(.75f);
    private float _time;

    public MistView() : this(Maps.Courtyard) { }

    /// <summary>左右接得起來的雲氣，濃淡只分五階，和像素畫搭得上。</summary>
    private static Texture2D Cloud()
    {
        if (_cloud != null) return _cloud;
        var noise = new FastNoiseLite { Seed = 5, Frequency = .02f, FractalOctaves = 3 };
        Image image = Image.CreateEmpty(Wide, Tall, false, Image.Format.Rgba8);
        for (int x = 0; x < Wide; x++)
            for (int y = 0; y < Tall; y++)
            {
                // 沿著圓柱取樣，左右兩端才相接；上下漸淡
                float angle = x * Mathf.Tau / Wide, round = Wide / Mathf.Tau * .6f;
                float thick = noise.GetNoise3D(Mathf.Cos(angle) * round, Mathf.Sin(angle) * round, y * 2.2f) + .35f;
                thick *= Mathf.Sin((y + .5f) * Mathf.Pi / Tall) * 1.5f;
                image.SetPixel(x, y, new Color(1, 1, 1, Mathf.Floor(Mathf.Clamp(thick, 0, 1) * 5) / 5));
            }
        return _cloud = ImageTexture.CreateFromImage(image);
    }

    public override void _Process(double delta)
    {
        _time += (float)delta;
        QueueRedraw();
    }

    public override void _Draw()
    {
        const float wide = Wide * Scaled, tall = Tall * Scaled;
        // 越低越濃
        int bands = Mathf.CeilToInt(map.PixelHeight / (tall * .6f));
        for (int band = 0; band < bands; band++)
        {
            float low = (band + 1f) / bands, y = Mathf.Round(map.PixelHeight - tall - (bands - 1 - band) * tall * .6f);
            float shift = Mathf.PosMod(band * 171 + _time * (band % 2 == 0 ? 9 : -6), wide);
            for (float x = Mathf.Round(shift - wide); x < map.PixelWidth; x += wide)
                DrawTextureRect(Cloud(), new Rect2(x, y, wide, tall), false, new Color(_tone, .4f + .45f * low));
        }
    }
}

/// <summary>雨點打在地面與平台上濺起的水花，或是積在上面的一層薄雪。</summary>
public partial class SettleView(ArenaMap map, Weather weather) : Node2D
{
    private const int S = ArenaMap.TileSize, TilesPerDrop = 7;
    /// <summary>雪被踩掉後幾秒又積起來。</summary>
    private const float Life = .22f, Refill = 5;
    private readonly List<Vector2I> _tops = [.. Tops(map)];
    private readonly HashSet<Vector2I> _covered = [.. Tops(map)];
    /// <summary>剛被踩過的雪，記著什麼時候積回來。</summary>
    private readonly Dictionary<Vector2I, float> _trodden = [];
    private float _time;

    public SettleView() : this(Maps.Courtyard, Weather.Usual) { }

    /// <summary>上面是空的地面；鼓、滾貨道、冰面、雲台與屏風底下不算，那些要一眼認得出來。</summary>
    private static IEnumerable<Vector2I> Tops(ArenaMap map)
    {
        for (int y = 1; y < map.Height; y++)
            for (int x = 1; x < map.Width - 1; x++)
                if (map.At(x, y) is Tile.Solid or Tile.OneWay && map.At(x, y - 1) == Tile.Empty && !map.WaterAt(x, y - 1) && !map.IceAt(x, y) && !map.CloudAt(x, y) && map.BeltAt(x, y) == 0) yield return new(x, y);
    }

    public bool Snowy => weather == Weather.Snow;

    /// <summary>腳下這一格會濕或會積雪；剛被踩掉的也算。</summary>
    public bool Covers(Vector2 feet) => _covered.Contains(Under(feet));

    private static Vector2I Under(Vector2 feet) => new(ArenaMap.ToTile(feet.X), ArenaMap.ToTile(feet.Y + 1));

    /// <summary>腳下這一格濕著或積著雪；是雪就踩掉。</summary>
    public bool Tread(Vector2 feet)
    {
        Vector2I at = Under(feet);
        if (!_covered.Contains(at)) return false;
        if (Snowy && _trodden.TryAdd(at, _time + Refill)) QueueRedraw();
        else if (Snowy) _trodden[at] = _time + Refill;
        return true;
    }

    /// <summary>爆炸把附近的積雪吹開，回傳雪被吹走的地方。</summary>
    /// <param name="ground">加上木作的地形，木牆擋得住，拆開的平台沒有雪。</param>
    public List<Vector2> Blow(ArenaMap ground, Vector2 at, bool big)
    {
        List<Vector2> blown = [];
        if (!Snowy) return blown;
        foreach ((Vector2I tile, _) in CrackView.Blown(ground, at, big, (x, y) => _covered.Contains(new(x, y)) && !_open.Contains((x, y))))
        {
            // 本來就踩掉的沒有雪可以揚起來
            if (!_trodden.ContainsKey(tile)) blown.Add(new((tile.X + .5f) * S, tile.Y * S));
            _trodden[tile] = _time + Refill;
        }
        if (blown.Count > 0) QueueRedraw();
        return blown;
    }

    /// <summary>木匠拆開的平台上沒有雪，也不會濺水。</summary>
    public void Gap(IReadOnlySet<(int X, int Y)> open)
    {
        _open = open;
        QueueRedraw();
    }

    private IReadOnlySet<(int X, int Y)> _open = new HashSet<(int, int)>();

    public override void _Process(double delta)
    {
        _time += (float)delta;
        if (Snowy)
        {
            // 雪只在有哪一格積回來時才重畫
            Vector2I[] back = [.. _trodden.Where(t => t.Value <= _time).Select(t => t.Key)];
            foreach (Vector2I at in back) _trodden.Remove(at);
            if (back.Length == 0) return;
        }
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (weather == Weather.Snow)
        {
            var snow = new Color("f4f8fc");
            foreach (Vector2I t in _tops)
            {
                // 每格厚薄不同，偶爾露出底下
                int pick = Mathf.PosMod(t.X * 7 + t.Y * 13, 5);
                if (pick == 0 || _trodden.ContainsKey(t) || _open.Contains((t.X, t.Y))) continue;
                DrawRect(new Rect2(t.X * S + pick % 3, t.Y * S - 1, S - pick % 3 * 2, 2), snow);
                if (pick > 2) DrawRect(new Rect2(t.X * S + 4, t.Y * S - 2, 7, 1), snow);
            }
            return;
        }
        for (int i = 0; i < _tops.Count / TilesPerDrop; i++)
        {
            // 每一滴落完就換地方，位置由第幾滴算出來
            float clock = _time / Life + i * .618f;
            int turn = (int)clock;
            uint roll = GD.Hash(new Vector2I(i, turn)) is var h ? (uint)h : 0;
            Vector2I t = _tops[(int)(roll % (uint)_tops.Count)];
            if (_open.Contains((t.X, t.Y))) continue;
            float age = clock - turn;
            Vector2 at = new(t.X * S + (roll >> 8) % S, t.Y * S);
            int spread = 1 + (int)(age * 3), rise = age < .5f ? 2 : 1;
            var drop = new Color(1, 1, 1, .7f * (1 - age));
            DrawRect(new Rect2(at + new Vector2(-spread, -rise), new(1, 1)), drop);
            DrawRect(new Rect2(at + new Vector2(spread, -rise), new(1, 1)), drop);
        }
    }
}

/// <summary>月夜的月亮與星星，和遠景一起移動。只畫在天空露出來的地方，不會跑到山或屋簷前面。</summary>
public sealed partial class MoonView : Node2D
{
    private const int Radius = 15, Stars = 70;
    private static readonly Color Light = new("f6efd4"), Mare = new("dfd6ba"), Halo = new(.75f, .82f, 1);
    /// <summary>各張遠景圖上放得下月亮的那塊天空，盡量避開上方的名牌與計時。</summary>
    private static readonly Dictionary<ArenaMap, Vector2> Places = new()
    {
        [Maps.Courtyard] = new(230, 62), [Maps.Cliff] = new(256, 28), [Maps.HotSpring] = new(255, 78), [Maps.Leitai] = new(300, 92),
        [Maps.BambooGrove] = new(318, 88), [Maps.Dyeworks] = new(402, 62), [Maps.Beacon] = new(430, 72), [Maps.FrozenRiver] = new(262, 62),
    };
    private readonly Vector2 _at;
    private readonly List<Vector2> _stars = [];

    public MoonView() : this(Maps.Courtyard) { }

    public MoonView(ArenaMap map)
    {
        _at = Places.GetValueOrDefault(map.Look, new(230, 62));
        Art.Theme theme = Art.ThemeOf(map);
        Image image = theme.Backdrop.GetImage();
        if (image.IsCompressed()) image.Decompress();
        (int wide, int tall) = (image.GetWidth(), image.GetHeight());
        for (uint i = 0; i < Stars; i++)
        {
            int x = (int)(i * .7549f % 1 * wide), y = (int)(i * .5698f % 1 * tall / 2);
            if (new Vector2(x, y).DistanceTo(_at) > Radius * 2 && Sky(x, y)) _stars.Add(new(x, y));
        }

        // 和底色差不多的地方就是天空
        bool Sky(int x, int y)
        {
            Color c = image.GetPixel(x, y), sky = theme.Sky;
            return Mathf.Abs(c.R - sky.R) + Mathf.Abs(c.G - sky.G) + Mathf.Abs(c.B - sky.B) < .16f;
        }
    }

    public override void _Draw()
    {
        float wide = Art.ThemeOf(Maps.Courtyard).Backdrop.GetSize().X;
        for (int copy = 0; copy < 3; copy++)
            foreach (Vector2 star in _stars)
                DrawRect(new Rect2(copy % 2 == 1 ? (copy + 1) * wide - star.X - 1 : copy * wide + star.X, star.Y, 1, 1), new Color(Light, .35f + star.X % 5 * .12f));
        // 遠景鏡射鋪了三張，月亮只有一個
        for (int i = 3; i > 0; i--) Disc(_at, Radius + i * 6, new Color(Halo, .07f));
        Disc(_at, Radius, Light);
        Disc(_at + new Vector2(-5, -3), 4, Mare);
        Disc(_at + new Vector2(5, 5), 3, Mare);
        Disc(_at + new Vector2(4, -7), 2, Mare);
    }

    /// <summary>一列一列畫，邊緣才是整格的像素。</summary>
    private void Disc(Vector2 center, int radius, Color color)
    {
        for (int y = -radius; y < radius; y++)
        {
            int half = (int)MathF.Round(MathF.Sqrt(radius * radius - (y + .5f) * (y + .5f)));
            DrawRect(new Rect2(center.X - half, center.Y + y, half * 2, 1), color);
        }
    }
}

/// <summary>流星：本來就是夜裡的場地，天上每隔一兩秒劃過一道。只畫在遠景的天空，不會跑到屋頂、天燈或月亮前面。</summary>
public sealed partial class MeteorView : Node2D
{
    /// <summary>同一片天空有幾路流星輪流劃過，各隔幾秒一道，一道亮幾秒。</summary>
    private const int Lanes = 4;
    private const float Every = 4.4f, Life = 1, Speed = 240;
    private static readonly Color Head = new("fffbe8"), Tail = new("a8c4f8");
    private static readonly Vector2 Way = new Vector2(-1, .5f).Normalized();
    /// <summary>各張遠景圖上空曠的那塊天空。</summary>
    private static readonly Dictionary<ArenaMap, Rect2[]> Skyline = new()
    {
        [Maps.Market] = [new(0, 0, 560, 54), new(285, 54, 200, 60), new(0, 54, 115, 70)],
        [Maps.Lanterns] = [new(0, 0, 400, 130), new(480, 0, 160, 130)],
        [Maps.CloudSea] = [new(0, 0, 640, 84), new(75, 84, 500, 36)],
    };
    private readonly bool[] _clear;
    private readonly int _wide, _tall;
    private float _time;

    public MeteorView() : this(Maps.CloudSea) { }

    public MeteorView(ArenaMap map)
    {
        Rect2[] open = Skyline.GetValueOrDefault(map.Look, []);
        Art.Theme theme = Art.ThemeOf(map);
        Image image = theme.Backdrop.GetImage();
        if (image.IsCompressed()) image.Decompress();
        (_wide, _tall) = (image.GetWidth(), (int)open.Select(o => o.End.Y).DefaultIfEmpty(0).Max());
        _clear = new bool[_wide * _tall];
        // 天燈、月亮與雲都比天空亮，流星從它們後面過去
        for (int y = 0; y < _tall; y++)
            for (int x = 0; x < _wide; x++)
                _clear[y * _wide + x] = open.Any(o => o.HasPoint(new(x, y))) && image.GetPixel(x, y).Luminance < theme.Sky.Luminance + .07f;
    }

    public override void _Process(double delta)
    {
        _time += (float)delta;
        QueueRedraw();
    }

    public override void _Draw()
    {
        // 遠景左右鏡射鋪開，看得到的是前兩張，各劃各的
        for (int copy = 0; copy < 2; copy++)
            for (int lane = 0; lane < Lanes; lane++)
            {
                float clock = _time / Every + (float)lane / Lanes + copy * .17f;
                int turn = (int)clock;
                float age = (clock - turn) * Every / Life;
                if (age >= 1) continue;
                uint roll = (uint)(copy * 8 + lane + turn * 16 + 1) * 2654435769;
                roll = (roll ^ roll >> 15) * 2246822519;
                roll ^= roll >> 13;
                bool big = roll % 4 == 0;
                var from = new Vector2(_wide * (.15f + roll / 4 % 1000 / 1000f), _tall * .45f * ((roll >> 14) % 1000 / 1000f));
                Vector2 head = from + Way * Speed * Life * age;
                float glow = Mathf.Min(1, Mathf.Min(age * 6, (1 - age) * 2.5f));
                int length = big ? 60 : 34;
                for (int i = length; i >= 0; i--)
                {
                    float near = 1 - (float)i / length;
                    Dot(copy, head - Way * i, new(Tail.Lerp(Head, near), glow * near));
                }
                Dot(copy, head + new Vector2(0, 1), new(Head, glow));
                if (big) for (int i = 0; i < 14; i++) Dot(copy, head - Way * i + new Vector2(0, 1), new(Head, glow * (1 - i / 14f)));
            }
    }

    private void Dot(int copy, Vector2 at, Color color)
    {
        (int x, int y) = (Mathf.FloorToInt(at.X), Mathf.FloorToInt(at.Y));
        if (x < 0 || y < 0 || x >= _wide || y >= _tall || !_clear[y * _wide + x]) return;
        DrawRect(new Rect2(copy == 1 ? _wide * 2 - x - 1 : x, y, 1, 1), color);
    }
}

/// <summary>鯨影：水底的場地，遠處偶爾有一條大鯨魚慢慢游過，有時帶著一條小的。畫在平台與人物後面，顏色和水色相近，不會搶眼。</summary>
public sealed partial class WhaleView : Node2D
{
    /// <summary>每隔幾秒來一條，多半的時間都在游。</summary>
    private const float Every = 38, Speed = 27, Slice = 3;
    private float _time;

    public override void _Process(double delta)
    {
        _time += (float)delta;
        QueueRedraw();
    }

    public override void _Draw()
    {
        int turn = (int)(_time / Every);
        uint roll = (uint)(turn + 1) * 2654435769;
        roll ^= roll >> 15;
        bool left = roll % 2 == 0;
        float gone = (_time - turn * Every) * Speed, high = 26 + roll / 2 % 46;
        // 遠景鏡射鋪開，最多只看得到第一張再多一點
        const float Wide = 760;
        Swim(new(left ? Wide - gone : gone - Art.Whale.GetWidth(), high), 1, left);
        if (roll / 128 % 2 == 0) Swim(new(left ? Wide - gone + 150 : gone - Art.Whale.GetWidth() - 60, high + 34), .5f, left);
    }

    /// <summary>一條一條往下切開，越靠尾巴上下擺得越大，看起來就在游。</summary>
    private void Swim(Vector2 at, float size, bool left)
    {
        float wide = Art.Whale.GetWidth(), tall = Art.Whale.GetHeight();
        for (float x = 0; x < wide; x += Slice)
        {
            float tail = 1 - x / wide, sway = MathF.Sin(_time * 1.7f / size + x * .035f) * (1 + tail * tail * 8) * size;
            float w = Math.Min(Slice, wide - x), along = left ? wide - x - w : x;
            DrawTextureRectRegion(Art.Whale, new Rect2(at.X + along * size, MathF.Round(at.Y + sway), (left ? -w : w) * size, tall * size), new Rect2(x, 0, w, tall), new Color(1, 1, 1, .62f));
        }
    }
}
