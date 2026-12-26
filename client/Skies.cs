using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

public enum Weather : byte { Usual, Rain, Mist, Snow }

/// <summary>同一張場地每局的天候。只換遠景的顏色、飄落的東西與環境聲，人物、平台與玩法都不變。</summary>
public static class Skies
{
    private static readonly string[] Names = ["", "細雨", "薄霧", "飄雪"];

    /// <summary>這一局抽到的天候；重播與存成圖片時沿用同一個。</summary>
    public static Weather Today { get; set; }

    /// <summary>這張場地除了平常的樣子還會有什麼天候；室內、水底與本來就下雪的沒有。</summary>
    public static Weather[] Of(ArenaMap map)
    {
        if (map.Sunken) return [];
        ArenaMap look = map.Look;
        if (look == Maps.Courtyard || look == Maps.Cliff || look == Maps.HotSpring) return [Weather.Rain, Weather.Mist, Weather.Snow];
        if (look == Maps.Market || look == Maps.Leitai || look == Maps.BambooGrove) return [Weather.Rain, Weather.Mist];
        if (look == Maps.Lanterns) return [Weather.Mist, Weather.Snow];
        if (look == Maps.Dyeworks) return [Weather.Rain];
        if (look == Maps.Beacon) return [Weather.Snow];
        if (look == Maps.Ferry || look == Maps.FrozenRiver) return [Weather.Mist];
        return [];
    }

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
        uint roll = 2166136261;
        foreach (char c in $"{map.Name}{began / 600}") roll = (roll ^ c) * 16777619;
        return roll ^ roll >> 15;
    }

    /// <summary>抽到的天候不適合這張場地（例如主頁的示範對局）時，照平常的樣子。</summary>
    public static Weather On(ArenaMap map) => Of(map).Contains(Today) ? Today : Weather.Usual;

    /// <summary>場地的名字，天候不同時一起寫出來。</summary>
    public static string Title(ArenaMap map) => On(map) is var w && w == Weather.Usual ? map.Name : $"{map.Name}・{Names[(int)w]}";

    /// <summary>遠景乘上的顏色：雨雪天暗一點，飄落的東西才看得到。</summary>
    public static Color Tint(Weather w) => w switch
    {
        Weather.Rain => new(.84f, .9f, .96f),
        Weather.Snow => new(.84f, .89f, .97f),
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
            _ => theme.Air,
        };
    }

    public static string Ambience(Art.Theme theme, Weather w) => w switch { Weather.Rain => "rain", Weather.Snow => "wind", _ => theme.Ambience };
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
    private const float Life = .22f;
    private readonly List<Vector2I> _tops = [.. Tops(map)];
    private float _time;

    public SettleView() : this(Maps.Courtyard, Weather.Usual) { }

    /// <summary>上面是空的地面；鼓、滾貨道、冰面、雲台與屏風底下不算，那些要一眼認得出來。</summary>
    private static IEnumerable<Vector2I> Tops(ArenaMap map)
    {
        for (int y = 1; y < map.Height; y++)
            for (int x = 1; x < map.Width - 1; x++)
                if (map.At(x, y) is Tile.Solid or Tile.OneWay && map.At(x, y - 1) == Tile.Empty && !map.WaterAt(x, y - 1) && !map.IceAt(x, y) && !map.CloudAt(x, y) && map.BeltAt(x, y) == 0) yield return new(x, y);
    }

    public override void _Ready() => SetProcess(weather == Weather.Rain);

    public override void _Process(double delta)
    {
        _time += (float)delta;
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
                if (pick == 0) continue;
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
            float age = clock - turn;
            Vector2 at = new(t.X * S + (roll >> 8) % S, t.Y * S);
            int spread = 1 + (int)(age * 3), rise = age < .5f ? 2 : 1;
            var drop = new Color(1, 1, 1, .7f * (1 - age));
            DrawRect(new Rect2(at + new Vector2(-spread, -rise), new(1, 1)), drop);
            DrawRect(new Rect2(at + new Vector2(spread, -rise), new(1, 1)), drop);
        }
    }
}
