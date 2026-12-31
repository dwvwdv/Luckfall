using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>靠近地圖機關或福袋、拿到特殊爆竹時，在旁邊寫出用法；這一局用過一次就不再出現，兩局都用過以後就不再提。單機與連線都有。</summary>
public partial class GimmickHint(ArenaMap map) : Node2D
{
    private const int S = ArenaMap.TileSize, Reach = 4;
    /// <summary>連續被氣流托住這麼多 tick 才算學會，路過跳一下不算。</summary>
    private const int LearnTicks = 8;
    /// <summary>離福袋多近才提示，像素。</summary>
    private const float BagReach = 90;
    /// <summary>在滾貨道、冰面、水裡或橫風中待滿這麼久就看得懂了，不必一直提醒。</summary>
    private const int BeltLearnTicks = 90;
    private static readonly Color Edge = new("6b5a3c");
    /// <summary>同一種提示累計顯示這麼久，看也看完了。</summary>
    private const int ReadTicks = 6 * MatchConfig.TickRate;

    private enum Topic { Drum, Wind, Belt, Passage, Ice, Water, Gust, Screen, Geyser, Cloud, Bag, Big, Rocket, Scatter }

    /// <summary>這一局不用再提的事。</summary>
    private readonly HashSet<Topic> _known = [];
    private readonly Dictionary<Topic, int> _shown = [];
    private Topic _topic;

    /// <summary>把學會的事存在這台電腦，之後的對局就不再提；自動操作與觀戰時不存。</summary>
    public bool Remember { private get; init; }
    /// <summary>按鍵的名字；多人同機時 1P 的鍵和平常不同。</summary>
    public Func<Buttons, string> NameOf { private get; init; } = PlayerInput.NameOf;
    private Trick _held;
    private Vec2 _last;
    private int _riding, _rolling, _sliding, _wading, _blown, _covered;
    private Vector2 _at;
    private bool _large;
    /// <summary>鏡頭拉遠時字放大一倍，才看得清楚。</summary>
    public bool Large
    {
        get => _large;
        // 字還留著，位置跟著往上或往下讓開；清掉的話跳在半空中時要等落地才會再出來
        set
        {
            if (_large == value) return;
            int before = Above;
            _large = value;
            _at.Y += before - Above;
            QueueRedraw();
        }
    }
    private int FontSize => _large ? 24 : 12;
    /// <summary>離腳底多高，要讓過頭上的名字與箭頭。</summary>
    private int Above => _large ? 80 : 60;
    private int PadX => _large ? 14 : 7;
    /// <summary>頭上多寫了東西時，提示再往上讓。</summary>
    public float Lift { private get; set; }
    private string _text = "";
    private bool _below;

    public GimmickHint() : this(Maps.Courtyard) { }

    private const string Path = "user://hints.cfg", Section = "learned";
    /// <summary>在幾局裡學會過才算真的記住。</summary>
    private const int Enough = 2;

    public override void _Ready()
    {
        var file = new ConfigFile();
        if (!Remember || file.Load(Path) != Error.Ok) return;
        foreach (Topic t in Enum.GetValues<Topic>()) if (file.GetValue(Section, $"{t}", 0).AsInt32() >= Enough) _known.Add(t);
    }

    private void Learn(Topic topic)
    {
        if (!_known.Add(topic) || !Remember) return;
        var file = new ConfigFile();
        // 讀不到就當作第一次
        file.Load(Path);
        file.SetValue(Section, $"{topic}", file.GetValue(Section, $"{topic}", 0).AsInt32() + 1);
        file.Store(Path);
    }

    private void LearnIf(bool learned, Topic topic)
    {
        if (learned) Learn(topic);
    }

    private static Topic TopicOf(Trick trick) => trick switch { Trick.Big => Topic.Big, Trick.Rocket => Topic.Rocket, _ => Topic.Scatter };

    /// <summary>每個 tick 以自己的角色呼叫一次。</summary>
    public void Advance(PlayerView me, IReadOnlyList<BagView> bags, byte fallen)
    {
        if (_held != Trick.None && me.Trick != _held) Learn(TopicOf(_held));
        if (me.Trick != Trick.None) Learn(Topic.Bag);
        _held = me.Trick;

        LearnIf(me.Vel.Y < -PlayerMotion.JumpSpeed - 30, Topic.Drum);
        _riding = Mathf.IsEqualApprox(me.Vel.Y, -PlayerMotion.WindSpeed) ? _riding + 1 : 0;
        LearnIf(_riding >= LearnTicks, Topic.Wind);

        int belt = me.OnGround ? map.BeltAt(ArenaMap.ToTile(me.Pos.X), ArenaMap.ToTile(me.Pos.Y + 1)) : 0;
        if (belt != 0) _rolling++;
        LearnIf(_rolling >= BeltLearnTicks, Topic.Belt);

        if (me.OnGround && map.IceAt(ArenaMap.ToTile(me.Pos.X), ArenaMap.ToTile(me.Pos.Y + 1))) _sliding++;
        LearnIf(_sliding >= BeltLearnTicks, Topic.Ice);

        if (InWater(me.Pos)) _wading++;
        if (InGust(me.Pos)) _blown++;
        // 看過旁邊的倒下，或在旁邊待得夠久
        if (ScreenBeside(me.Pos) is >= 0 and var screen && (++_covered >= BeltLearnTicks || (fallen >> screen & 1) != 0)) Learn(Topic.Screen);
        LearnIf(_blown >= BeltLearnTicks, Topic.Gust);
        LearnIf(_wading >= BeltLearnTicks, Topic.Water);

        LearnIf(me.Vel.Y == -Geyser.Speed, Topic.Geyser);

        // 開局第一次呼叫時還沒有上一個位置
        LearnIf(_last.Length > 0 && map.Passed(_last, me.Pos), Topic.Passage);
        _last = me.Pos;

        string text = "";
        Vector2 at = _at;
        // 站著才找，跳躍途中不讓字跟著跳動
        if (!me.OnGround) text = _text;
        else if (Usage(me, bags) is { } usage)
            (_topic, text, at) = (usage.Topic, usage.Text, new(me.Pos.X, me.Pos.Y - Above - Lift));
        else if (Nearest(me.Pos) is { } spot)
        {
            (_topic, text) = !_known.Contains(Topic.Screen) && ScreenBeside(me.Pos) >= 0 ? (Topic.Screen, $"{(map.Look == Maps.Dyeworks ? "染布" : "屏風")}擋得住爆炸，炸到會倒")
                : map.WindAt(spot.X, spot.Y) ? (Topic.Wind, $"按住 {Key(Buttons.Jump)} {(map.Sunken ? "順著氣泡往上" : "乘風而上")}")
                : map.GeyserAt(spot.X, spot.Y) ? (Topic.Geyser, "泉水冒泡就快噴了，站上去會被沖上樓")
                : map.CloudAt(spot.X, spot.Y) ? (Topic.Cloud, "雲台發抖就快散了，別在上面站太久")
                : map.BeltAt(spot.X, spot.Y) != 0 ? (Topic.Belt, "地面會滾，帶著人和爆竹走")
                : map.IceAt(spot.X, spot.Y) ? (Topic.Ice, "冰上煞不住，爆竹也會滑走")
                : map.WaterAt(spot.X, spot.Y) ? (Topic.Water, "水裡走得慢，但跳得更高")
                : map.GustAt(spot.X, spot.Y) != 0 ? (Topic.Gust, "風會推著人走，順風拋得更遠")
                : map.PassageAt(spot.X, spot.Y) ? (Topic.Passage, "走進洞口，從對面出來")
                : (Topic.Drum, map.Look == Maps.Market ? "踩上布棚會彈起" : map.Look == Maps.Dyeworks ? "踩上染缸會彈起" : map.Look == Maps.BambooGrove ? "踩上竹床會彈起" : "踩上大鼓會彈起");
            // 高度要讓過頭上的名字與箭頭
            at = new Vector2((spot.X + .5f) * S, me.Pos.Y - Above - Lift);
        }
        // 特殊爆竹拿在手上時要一直看得到怎麼用，其他的看夠久就收起來
        if (text != "" && Visible && _topic < Topic.Big)
        {
            _shown[_topic] = _shown.GetValueOrDefault(_topic) + 1;
            LearnIf(_shown[_topic] >= ReadTicks, _topic);
        }
        // 機關或人貼著場地邊緣時，整塊底牌往場內移才不會被切掉
        float half = Width(text) / 2 + PadX + 4;
        at.X = Mathf.Clamp(at.X, half, map.PixelWidth - half);
        // 在成排的機關上走動時，字留在原地，不要一格一格跟著跳
        if (text == _text && at.Y == _at.Y && Mathf.Abs(at.X - _at.X) < Reach * S) return;
        (_text, _at, _below) = (text, at, false);
        QueueRedraw();
    }

    /// <summary>按鍵名稱用 ` 包起來，畫的時候換成金色。</summary>
    private string Key(Buttons button) => $"`{NameOf(button)}`";

    private float Width(string text) => TextFont.GetStringSize(text.Replace("`", ""), HorizontalAlignment.Left, -1, FontSize).X;

    /// <summary>底牌的範圍。</summary>
    private Rect2 Plate() => new(Baseline() - new Vector2(PadX, FontSize + 2), new(Width(_text) + PadX * 2, FontSize + 9));

    private (Topic Topic, string Text)? Usage(PlayerView me, IReadOnlyList<BagView> bags)
    {
        string put = Key(Buttons.Bomb), toss = Key(PlayerInput.Throw);
        if (me.Trick != Trick.None) return _known.Contains(TopicOf(me.Trick)) ? null : (TopicOf(me.Trick), me.Trick switch
        {
            Trick.Big => $"大爆竹：按 {put} 放下，炸得特別遠",
            Trick.Rocket => $"沖天炮：按 {put} 往前射，按 {toss} 往上射",
            _ => $"連珠炮：按 {put} 一次撒出三顆",
        });
        return !_known.Contains(Topic.Bag) && bags.Any(b => b.Pos.DistanceTo(me.Pos) < BagReach) ? (Topic.Bag, "撿起福袋，下一顆爆竹會不一樣") : null;
    }

    /// <summary>每一幀呼叫。字會被介面牌子蓋住時改寫在腳下，直到換位置為止，免得鏡頭移動時上下跳。</summary>
    public void Avoid(IEnumerable<Rect2> plates)
    {
        if (_text == "" || _below) return;
        Rect2 box = Plate();
        if (!plates.Any(p => p.Intersects(box))) return;
        _below = true;
        QueueRedraw();
    }

    /// <summary>底牌後面有別人時淡到這個程度，人和字都還看得出來。</summary>
    private const float Sheer = .4f;

    /// <summary>每一幀呼叫。字在空中留在原地，乘風或被沖上去的人會從後面穿過，這時讓字淡掉，不能擋住自己；別人（連同頭上的名字）在後面時淡一半，才看得到有人過來。</summary>
    public void Clear(IEnumerable<Vector2> feet, IEnumerable<Vector2> others, float delta)
    {
        if (_text == "") return;
        Rect2 plate = Plate().Grow(4);
        bool Over(Vector2 f, int tall) => plate.Intersects(new(f - new Vector2(PlayerMotion.HalfWidth, tall), PlayerMotion.HalfWidth * 2, tall));
        float target = feet.Any(f => Over(f, (int)PlayerMotion.Height)) ? 0 : others.Any(f => Over(f, 46)) ? Sheer : 1;
        Modulate = new Color(1, 1, 1, Mathf.MoveToward(Modulate.A, target, delta * (target < Modulate.A ? 12 : 4)));
    }

    private static Font TextFont => ThemeDB.GetProjectTheme()?.DefaultFont ?? ThemeDB.FallbackFont;

    /// <summary>字原本在腳上方，改到腳下時要讓過平台與底下的吊飾。</summary>
    private Vector2 Baseline() =>
        (_at + new Vector2(-Width(_text) / 2, _below ? Above + FontSize * 2 : 0)).Round();

    /// <summary>同一層上最近、而且還沒學會的機關。</summary>
    private Vector2I? Nearest(Vec2 feet)
    {
        int cx = ArenaMap.ToTile(feet.X), floor = ArenaMap.ToTile(feet.Y + 1);
        if (!_known.Contains(Topic.Screen) && ScreenBeside(feet) is >= 0 and var screen) return new(ArenaMap.ToTile(map.Screens[screen].X), floor - 1);
        for (int d = 0; d <= Reach; d++)
            foreach (int x in (int[])[cx - d, cx + d])
            {
                if (!_known.Contains(Topic.Wind) && map.WindAt(x, floor - 1)) return new(x, floor - 1);
                if (!_known.Contains(Topic.Geyser) && SpringBelow(x, floor - 1)) return new(x, floor - 1);
                if (!_known.Contains(Topic.Drum) && map.At(x, floor) == Tile.Drum) return new(x, floor);
                if (!_known.Contains(Topic.Passage) && map.PassageAt(x, floor - 1)) return new(x, floor - 1);
                if (!_known.Contains(Topic.Cloud) && map.CloudAt(x, floor)) return new(x, floor);
                if (!_known.Contains(Topic.Belt) && map.BeltAt(x, floor) != 0) return new(x, floor);
                if (!_known.Contains(Topic.Ice) && map.IceAt(x, floor)) return new(x, floor);
            }
        // 水和橫風都是一整片，排在最後才不會蓋過同一層的其他機關
        return !_known.Contains(Topic.Water) && InWater(feet) || !_known.Contains(Topic.Gust) && InGust(feet) ? new(cx, floor - 1) : null;
    }

    /// <summary>站在水柱會經過的地方，而且泉口就在下面不遠、畫面上看得到。</summary>
    private bool SpringBelow(int x, int y)
    {
        const int Sight = 8;
        if (!map.GeyserAt(x, y)) return false;
        int bottom = y;
        // 水柱穿得過平台
        while (map.GeyserAt(x, bottom + 1) || map.GeyserAt(x, bottom + 2)) bottom++;
        return bottom - y <= Sight;
    }

    /// <summary>同一層上最近的屏風；太遠為 -1。</summary>
    private int ScreenBeside(Vec2 feet)
    {
        for (int i = 0; i < map.Screens.Count; i++)
            if (MathF.Abs(map.Screens[i].X - feet.X) <= 3 * S && MathF.Abs(map.Screens[i].Y - feet.Y) < 2 * S) return i;
        return -1;
    }

    private bool InWater(Vec2 feet) => map.WaterAt(ArenaMap.ToTile(feet.X), ArenaMap.ToTile(feet.Y - PlayerMotion.Height / 2));

    private bool InGust(Vec2 feet) => map.GustAt(ArenaMap.ToTile(feet.X), ArenaMap.ToTile(feet.Y - PlayerMotion.Height / 2)) != 0;

    public override void _Draw()
    {
        if (_text == "") return;
        Rect2 box = Plate();
        // 缺角的深色底牌，和開局的場地介紹同一種
        DrawRect(box.GrowIndividual(-1, 0, -1, 0), Edge);
        DrawRect(box.GrowIndividual(0, -1, 0, -1), Edge);
        DrawRect(box.Grow(-1), Palette.Ink);
        Vector2 at = Baseline();
        string[] parts = _text.Split('`');
        for (int i = 0; i < parts.Length; i++)
        {
            DrawString(TextFont, at, parts[i], HorizontalAlignment.Left, -1, FontSize, i % 2 == 1 ? Palette.Gold : Palette.Paper);
            at.X += Width(parts[i]);
        }
    }
}
