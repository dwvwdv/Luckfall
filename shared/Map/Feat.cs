namespace Luckfall.Shared;

/// <summary>每張場地一招絕活：用那張場地的特色炸到對手。只看快照與事件，不影響規則。</summary>
public sealed class Feat
{
    /// <summary>走過密道之後這麼多 tick 內都算剛出來。</summary>
    private const int FreshTicks = 3 * MatchConfig.TickRate;
    /// <summary>這麼多 tick 內接連炸到都算一口氣。</summary>
    private const int BurstTicks = 5 * MatchConfig.TickRate;
    /// <summary>居高臨下與隔空炸到要差這麼多格。</summary>
    private const int Drop = 8;
    private const int Far = 12;

    /// <summary>連線時爆炸的消息和爆竹、屏風的變化可能差一兩個 tick 才到，這麼近就算同時。</summary>
    private const int SameTicks = 4;

    /// <summary>一顆爆竹先後炸到幾個人，或連線時消息晚到，都還是同一次。</summary>
    private const int GapTicks = MatchConfig.TickRate / 2;
    /// <summary>這一局使出幾次了。</summary>
    public int Times { get; private set; }

    /// <param name="Tell">一局裡炸到對手時呼叫，回傳這樣算不算。</param>
    /// <param name="Along">還要和這件事同時發生。</param>
    /// <param name="Mastery">一局裡使出這麼多次算練熟。照電腦亂打碰到的機會訂，困難電腦打八人局多半在三成以下。</param>
    private readonly record struct Rule(ArenaMap Map, string How, Func<Feat, Hit, bool> Tell, Along Along = Along.Nothing, int Mastery = 3);
    private enum Along { Nothing, ScreenFell, SpecialGone }

    /// <param name="Me">炸到人的前一刻的自己。</param>
    /// <param name="Foe">同一刻的對手。</param>
    private readonly record struct Hit(PlayerView Me, PlayerView Foe);

    private static readonly Rule[] All =
    [
        new(Maps.Courtyard, "炸到正飄在香煙裡的對手", (f, h) => !h.Foe.OnGround && f.InWind(h.Foe.Pos)),
        new(Maps.Market, "踩布棚彈在空中時炸到對手", (f, _) => f._bouncing),
        new(Maps.Cliff, $"炸到比你低 {Drop} 格以上的對手", (_, h) => h.Foe.Pos.Y - h.Me.Pos.Y >= Drop * ArenaMap.TileSize),
        new(Maps.Grotto, "走過密道，三秒內炸到對手", (f, _) => f._emerged > 0),
        new(Maps.Ferry, "站在水裡，炸到也在水裡的對手", (f, h) => f.InWater(h.Me.Pos) && f.InWater(h.Foe.Pos)),
        new(Maps.Teahouse, "站在滾動的送菜道上，炸到也在上面的對手", (f, h) => f.OnBelt(h.Me) && f.OnBelt(h.Foe)),
        new(Maps.Stage, "踩大鼓彈在空中時炸到對手", (f, _) => f._bouncing, Mastery: 2),
        new(Maps.Lanterns, "飄在熱氣裡時炸到對手", (f, h) => !h.Me.OnGround && f.InWind(h.Me.Pos), Mastery: 2),
        new(Maps.FrozenRiver, "站在冰上，炸到也在冰上的對手", (f, h) => f.OnIce(h.Me) && f.OnIce(h.Foe), Mastery: 4),
        new(Maps.Beacon, $"跳在橫風裡，炸到 {Far} 格外的對手", (f, h) => !h.Me.OnGround && f.InGust(h.Me.Pos) && MathF.Abs(h.Foe.Pos.X - h.Me.Pos.X) >= Far * ArenaMap.TileSize),
        new(Maps.Leitai, "五秒內接連炸到三次", (f, _) => f._recent.Count >= 3, Mastery: 4),
        new(Maps.Dyeworks, "炸倒染布，同時炸到對手", (_, _) => true, Along.ScreenFell, Mastery: 5),
        new(Maps.BambooGrove, "人在半空，炸到頭頂上的對手", (_, h) => !h.Me.OnGround && h.Me.Pos.Y - h.Foe.Pos.Y >= 3 * ArenaMap.TileSize),
        new(Maps.NewYearEve, "用福袋裡的特殊爆竹炸到對手", (_, _) => true, Along.SpecialGone),
        new(Maps.DragonPalace, "炸到正順著氣泡往上的對手", (f, h) => Rising(h.Foe) && f.InWind(h.Foe.Pos), Mastery: 2),
        new(Maps.HotSpring, "被泉水沖上去時炸到對手", (f, h) => h.Me.Vel.Y == -Geyser.Speed, Mastery: 2),
        new(Maps.CloudSea, "站在雲上，炸到也在雲上的對手", (f, h) => f.OnCloud(h.Me) && f.OnCloud(h.Foe), Mastery: 2),
    ];

    /// <summary>
    /// 不是內建的場地依機關借一招，排前面的比較做得到，先借；機關換了名字的，說明也跟著換。
    /// 順序照 docs/02_maps.md 量過碰巧做到的機會：滾貨道、屏風、密道、水、冰面、雲台、橫風、氣流、間歇泉與大鼓。
    /// </summary>
    private static readonly (string Tiles, ArenaMap From, string? How)[] Loans =
    [
        ("><", Maps.Teahouse, "站在滾貨道上，炸到也在上面的對手"), ("|", Maps.Dyeworks, "炸倒屏風，同時炸到對手"), ("@", Maps.Grotto, null), ("w", Maps.Ferry, null),
        ("~", Maps.FrozenRiver, null), ("*", Maps.CloudSea, null), ("{}", Maps.Beacon, null), ("^", Maps.Lanterns, "飄在上升氣流裡時炸到對手"),
        ("!", Maps.HotSpring, null), ("O", Maps.Stage, null),
    ];

    private static Rule? Find(ArenaMap map)
    {
        foreach (Rule r in All) if (r.Map == map) return r;
        string tiles = string.Concat(map.Rows);
        // 整張在水底時一定都在水裡，不能拿來當絕活
        foreach ((string has, ArenaMap from, string? how) in Loans)
            if (tiles.AsSpan().ContainsAny(has) && !(has == "w" && map.Sunken))
            {
                // 水底的氣流是氣泡柱，借龍宮那一招，說的才是這張有的東西
                if (has == "^" && map.Sunken) return Find(Maps.DragonPalace);
                return Find(from) is { } lent ? lent with { How = how ?? lent.How } : null;
            }
        return Find(Maps.Leitai);
    }

    private readonly ArenaMap _map;
    private readonly int _me;
    private readonly Rule? _rule;
    private readonly Queue<int> _recent = [];
    private MatchSnapshot? _last;
    private bool _bouncing;
    private int _emerged, _hit, _along, _doneAt = int.MinValue / 2;

    public Feat(ArenaMap map, int me)
    {
        (_map, _me) = (map, me);
        _rule = Find(map);
    }

    /// <summary>這張場地的絕活怎麼做。內建場地各有一招，其他場地依機關借一招。</summary>
    public static string How(ArenaMap map) => Find(map)?.How ?? "";

    /// <summary>一局裡使出幾次算練熟。</summary>
    public static int Mastery(ArenaMap map) => Find(map)?.Mastery ?? 0;

    /// <summary>每個 tick 呼叫一次，回傳這一刻有沒有使出絕活。</summary>
    /// <param name="counts">這一刻是不是自己在打；掛機由電腦代打時照樣看著場上，但使出的不算。</param>
    public bool Step(MatchSnapshot now, IReadOnlyList<GameEvent> events, bool counts = true)
    {
        MatchSnapshot last = _last ?? now;
        _last = now;
        if (_rule is not { } rule) return false;
        PlayerView was = last.Players[_me], me = now.Players[_me];
        if (_emerged > 0) _emerged--;
        if (_map.Passed(was.Pos, me.Pos)) _emerged = FreshTicks;

        while (_recent.Count > 0 && now.Tick - _recent.Peek() > BurstTicks) _recent.Dequeue();
        GameEvent[] hits = [.. events.Where(e => e.Kind == EventKind.PlayerHit && e.OtherId == _me && e.PlayerId != _me && !(me.Team != Teams.None && me.Team == now.Players[e.PlayerId].Team)).DistinctBy(e => e.PlayerId)];
        // 「接連」炸到：同一刻一炸炸到好幾個人只算一次
        if (hits.Length > 0) _recent.Enqueue(now.Tick);
        bool done = hits.Any(e => rule.Tell(this, new(was, Victim(last, e))));
        if (rule.Along != Along.Nothing)
        {
            _hit = done ? SameTicks : _hit - 1;
            bool along = rule.Along == Along.ScreenFell ? (now.Fallen & ~last.Fallen) != 0
                // 連線時自己的爆竹先照預測畫，編號是負的；確認或被伺服器退回時預測的那顆會不見，不是炸掉了
                : last.Bombs.Any(b => b.OwnerId == _me && b.Trick != Trick.None && b.Id >= 0 && now.Bombs.All(n => n.Id != b.Id));
            _along = along ? SameTicks : _along - 1;
            done = _hit > 0 && _along > 0;
        }

        done &= counts && now.Tick - _doneAt >= GapTicks;
        // 太接近上一次而不算的，炸中的那一下留著，等隔夠久還能算
        if (done && rule.Along != Along.Nothing) _hit = 0;
        if (done)
        {
            (Times, _doneAt) = (Times + 1, now.Tick);
            // 接連炸到的那幾次用掉了，下一回要重新數
            _recent.Clear();
        }

        // 泉水也會把人往上沖，不算彈起
        if (me.OnGround || me.Stunned) _bouncing = false;
        else if (me.Vel.Y < -PlayerMotion.JumpSpeed - 30 && me.Vel.Y != -Geyser.Speed) _bouncing = true;
        // 電腦代打時做到一半的（連續炸到、走過密道、彈起），本人接手後不能接著算
        if (!counts)
        {
            _recent.Clear();
            (_emerged, _hit, _along, _bouncing) = (0, 0, 0, false);
        }
        return done;
    }

    /// <summary>被炸到的人。他有分身在場時，快照裡那一格畫的可能是分身；炸中的是本尊，位置照炸中的地方。</summary>
    private static PlayerView Victim(MatchSnapshot last, GameEvent hit)
    {
        PlayerView foe = last.Players[hit.PlayerId];
        return last.Decoys.Any(d => d.OwnerId == hit.PlayerId) ? foe with { Pos = hit.Pos + new Vec2(0, PlayerMotion.Height / 2) } : foe;
    }

    private static bool Rising(in PlayerView p) => !p.OnGround && p.Vel.Y < 0;
    private static (int X, int Y) Body(Vec2 feet) => (ArenaMap.ToTile(feet.X), ArenaMap.ToTile(feet.Y - PlayerMotion.Height / 2));
    private static (int X, int Y) Floor(Vec2 feet) => (ArenaMap.ToTile(feet.X), ArenaMap.ToTile(feet.Y + 1));

    private bool InWind(Vec2 feet) => Body(feet) is var (x, y) && _map.WindAt(x, y);
    private bool InWater(Vec2 feet) => Body(feet) is var (x, y) && _map.WaterAt(x, y);
    private bool InGust(Vec2 feet) => Body(feet) is var (x, y) && _map.GustAt(x, y) != 0;
    private bool OnBelt(in PlayerView p) => p.OnGround && Floor(p.Pos) is var (x, y) && _map.BeltAt(x, y) != 0;
    private bool OnIce(in PlayerView p) => p.OnGround && Floor(p.Pos) is var (x, y) && _map.IceAt(x, y);
    private bool OnCloud(in PlayerView p) => p.OnGround && Floor(p.Pos) is var (x, y) && _map.CloudAt(x, y);
}
