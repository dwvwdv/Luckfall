using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>靠近地圖機關或福袋、拿到特殊爆竹時，在旁邊寫出用法；這一局用過一次就不再出現。單機與連線都有。</summary>
public partial class GimmickHint(ArenaMap map) : Node2D
{
    private const int S = ArenaMap.TileSize, Reach = 4, FontSize = 12;
    /// <summary>連續被氣流托住這麼多 tick 才算學會，路過跳一下不算。</summary>
    private const int LearnTicks = 8;
    /// <summary>離福袋多近才提示，像素。</summary>
    private const float BagReach = 90;
    /// <summary>在滾貨道、冰面、水裡或橫風中待滿這麼久就看得懂了，不必一直提醒。</summary>
    private const int BeltLearnTicks = 90;
    private bool _drumKnown, _windKnown, _beltKnown, _passageKnown, _iceKnown, _waterKnown, _gustKnown, _screenKnown;
    /// <summary>這一局用過的特殊爆竹；<see cref="Trick.None"/> 代表撿過福袋。</summary>
    private readonly HashSet<Trick> _tricksKnown = [];
    private Trick _held;
    private Vec2 _last;
    private int _riding, _rolling, _sliding, _wading, _blown, _covered;
    private Vector2 _at;
    private string _text = "";
    private bool _below;

    public GimmickHint() : this(Maps.Courtyard) { }

    /// <summary>每個 tick 以自己的角色呼叫一次。</summary>
    public void Advance(PlayerView me, IReadOnlyList<BagView> bags, byte fallen)
    {
        if (_held != Trick.None && me.Trick != _held) _tricksKnown.Add(_held);
        if (me.Trick != Trick.None) _tricksKnown.Add(Trick.None);
        _held = me.Trick;

        _drumKnown |= me.Vel.Y < -PlayerMotion.JumpSpeed - 30;
        _riding = Mathf.IsEqualApprox(me.Vel.Y, -PlayerMotion.WindSpeed) ? _riding + 1 : 0;
        _windKnown |= _riding >= LearnTicks;

        int belt = me.OnGround ? map.BeltAt(ArenaMap.ToTile(me.Pos.X), ArenaMap.ToTile(me.Pos.Y + 1)) : 0;
        if (belt != 0) _rolling++;
        _beltKnown |= _rolling >= BeltLearnTicks;

        if (me.OnGround && map.IceAt(ArenaMap.ToTile(me.Pos.X), ArenaMap.ToTile(me.Pos.Y + 1))) _sliding++;
        _iceKnown |= _sliding >= BeltLearnTicks;

        if (InWater(me.Pos)) _wading++;
        if (InGust(me.Pos)) _blown++;
        // 看過旁邊的倒下，或在旁邊待得夠久
        if (ScreenBeside(me.Pos) is >= 0 and var screen && (++_covered >= BeltLearnTicks || (fallen >> screen & 1) != 0)) _screenKnown = true;
        _gustKnown |= _blown >= BeltLearnTicks;
        _waterKnown |= _wading >= BeltLearnTicks;

        // 開局第一次呼叫時還沒有上一個位置
        _passageKnown |= _last.Length > 0 && _last.DistanceTo(me.Pos) > ArenaMap.Teleport;
        _last = me.Pos;

        string text = "";
        Vector2 at = _at;
        // 站著才找，跳躍途中不讓字跟著跳動
        if (!me.OnGround) text = _text;
        else if (Usage(me, bags) is { } usage)
            (text, at) = (usage, new(Mathf.Clamp(me.Pos.X, 110, map.PixelWidth - 110), me.Pos.Y - 60));
        else if (Nearest(me.Pos) is { } spot)
        {
            text = !_screenKnown && ScreenBeside(me.Pos) >= 0 ? "屏風擋得住爆炸，炸到會倒"
                : map.WindAt(spot.X, spot.Y) ? $"按住 {PlayerInput.NameOf(Buttons.Jump)} 乘風而上"
                : map.BeltAt(spot.X, spot.Y) != 0 ? "地面會滾，帶著人和爆竹走"
                : map.IceAt(spot.X, spot.Y) ? "冰上煞不住，爆竹也會滑走"
                : map.WaterAt(spot.X, spot.Y) ? "水裡走得慢，但跳得更高"
                : map.GustAt(spot.X, spot.Y) != 0 ? "風會推著人走，順風拋得更遠"
                : map.PassageAt(spot.X, spot.Y) ? "走進洞口，從對面出來" : map == Maps.Market ? "踩上布棚會彈起" : "踩上大鼓會彈起";
            // 洞口貼著場地邊緣，字往場內移才不會被切掉
            // 高度要讓過頭上的名字與箭頭
            at = new Vector2(Mathf.Clamp((spot.X + .5f) * S, 80, map.PixelWidth - 80), me.Pos.Y - 60);
        }
        // 在成排的機關上走動時，字留在原地，不要一格一格跟著跳
        if (text == _text && at.Y == _at.Y && Mathf.Abs(at.X - _at.X) < Reach * S) return;
        (_text, _at, _below) = (text, at, false);
        QueueRedraw();
    }

    private string? Usage(PlayerView me, IReadOnlyList<BagView> bags)
    {
        string put = PlayerInput.NameOf(Buttons.Bomb), toss = PlayerInput.NameOf(PlayerInput.Throw);
        if (me.Trick != Trick.None) return _tricksKnown.Contains(me.Trick) ? null : me.Trick switch
        {
            Trick.Big => $"大爆竹：按 {put} 放下，炸得特別遠",
            Trick.Rocket => $"沖天炮：按 {put} 往前射，按 {toss} 往上射",
            _ => $"連珠炮：按 {put} 一次撒出三顆",
        };
        return !_tricksKnown.Contains(Trick.None) && bags.Any(b => b.Pos.DistanceTo(me.Pos) < BagReach) ? "撿起福袋，下一顆爆竹會不一樣" : null;
    }

    /// <summary>每一幀呼叫。字會被介面牌子蓋住時改寫在腳下，直到換位置為止，免得鏡頭移動時上下跳。</summary>
    public void Avoid(IEnumerable<Rect2> plates)
    {
        if (_text == "" || _below) return;
        var box = new Rect2(Baseline() - new Vector2(0, FontSize), TextFont.GetStringSize(_text, HorizontalAlignment.Left, -1, FontSize));
        if (!plates.Any(p => p.Intersects(box))) return;
        _below = true;
        QueueRedraw();
    }

    private static Font TextFont => ThemeDB.GetProjectTheme()?.DefaultFont ?? ThemeDB.FallbackFont;

    /// <summary>字原本在腳上方 60，改到腳下時要讓過平台與底下的吊飾。</summary>
    private Vector2 Baseline() =>
        (_at + new Vector2(-TextFont.GetStringSize(_text, HorizontalAlignment.Left, -1, FontSize).X / 2, _below ? 60 + 24 : 0)).Round();

    /// <summary>同一層上最近、而且還沒學會的機關。</summary>
    private Vector2I? Nearest(Vec2 feet)
    {
        int cx = ArenaMap.ToTile(feet.X), floor = ArenaMap.ToTile(feet.Y + 1);
        if (!_screenKnown && ScreenBeside(feet) is >= 0 and var screen) return new(ArenaMap.ToTile(map.Screens[screen].X), floor - 1);
        for (int d = 0; d <= Reach; d++)
            foreach (int x in (int[])[cx - d, cx + d])
            {
                if (!_windKnown && map.WindAt(x, floor - 1)) return new(x, floor - 1);
                if (!_drumKnown && map.At(x, floor) == Tile.Drum) return new(x, floor);
                if (!_passageKnown && map.PassageAt(x, floor - 1)) return new(x, floor - 1);
                if (!_beltKnown && map.BeltAt(x, floor) != 0) return new(x, floor);
                if (!_iceKnown && map.IceAt(x, floor)) return new(x, floor);
            }
        // 水和橫風都是一整片，排在最後才不會蓋過同一層的其他機關
        return !_waterKnown && InWater(feet) || !_gustKnown && InGust(feet) ? new(cx, floor - 1) : null;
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
        Font font = TextFont;
        Vector2 at = Baseline();
        // 畫在角色前面並墊一層底，別人站在後面時字也讀得到
        float width = font.GetStringSize(_text, HorizontalAlignment.Left, -1, FontSize).X;
        DrawRect(new(at + new Vector2(-5, -FontSize), width + 10, FontSize + 5), new(Palette.Ink, .72f));
        DrawStringOutline(font, at, _text, HorizontalAlignment.Left, -1, FontSize, 4, Palette.Ink);
        DrawString(font, at, _text, HorizontalAlignment.Left, -1, FontSize, Palette.Paper);
    }
}
