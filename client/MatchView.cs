using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>把相鄰兩份快照內插成畫面。只負責畫，不含任何規則。</summary>
public partial class MatchView : Node2D
{
    /// <summary>重播時拉近，看得清楚是誰炸到誰。</summary>
    private float CloseUp => Fixed?.Zoom ?? (Watch == null ? 2 : Closest);
    /// <summary>重播時一個像素放大幾倍。</summary>
    public int Closest { private get; init; } = 3;
    /// <summary>現在的倍率；開局先縮小看全場，再拉近自己。</summary>
    private float Zoom { get; set; }
    // 右側多留一段，走到場地右緣時才不會被排行榜蓋住
    private const int BoardMargin = 125;
    /// <summary>滿 8 人時氣運榜在世界座標占的高度，含指標半徑。</summary>
    private const int BoardHeight = 190;
    /// <summary>玩家開著畫面震動；對局、重播與主頁展示共用。</summary>
    public static bool ShakeOn { get; set; } = true;
    private readonly Effects _fx = new();
    private readonly ShoutBubbles _bubbles = new();
    private readonly PalView _pals = new();
    private readonly Dictionary<int, Vector2> _bombPrev = [], _orbPrev = [], _bagPrev = [];
    private readonly Dictionary<int, DecoyView> _decoyPrev = [];
    private readonly List<Vector2> _splashes = [];
    private Ripples _ripples = null!;
    private readonly Dictionary<int, float> _gusted = [];
    /// <summary>每人最近一次出手的動作與開始時間。</summary>
    private readonly Dictionary<int, (Art.Pose Pose, float Since)> _poses = [];
    /// <summary>每個人上次被炸到的時間。</summary>
    private readonly Dictionary<int, float> _struck = [];
    private readonly Dictionary<int, (float At, float Amount)> _squash = [];
    /// <summary>每個人（鍵同 <see cref="KeyOf"/>）站在哪裡、從什麼時候開始沒動。</summary>
    private readonly Dictionary<int, (Vector2 Feet, float Since)> _still = [];
    /// <summary>這一格要標「!」的爆竹。</summary>
    private readonly List<(Vector2 At, bool Shifted)> _alerts = [];
    /// <summary>自己跑多遠踏一步（像素）。</summary>
    private const float StepLength = 34;
    private float _stride;
    private bool _leftFoot;
    private const float SquashSeconds = .22f;
    private const int NameSize = 12;
    /// <summary>兩個名字重疊不多時，最多往旁邊挪這麼遠（世界像素）。</summary>
    private const float NameNudge = 14;
    /// <summary>倍率比這個小，頭上的名字就要放大才讀得到。</summary>
    private const float Afar = 1.9f;
    private readonly List<Rect2> _names = [];
    private ArenaMap _map = null!;
    private MatchSnapshot _prev = null!, _now = null!;
    private int _localId;
    private float _alpha, _time, _hurt;
    /// <summary>各本地玩家技能最近一次冷卻完成的時間。</summary>
    private readonly float[] _ready = [.. Enumerable.Repeat(float.NegativeInfinity, MatchSim.MaxPlayers)];
    /// <summary>技能剛好、還沒響過那一聲的人。一幀可能推進好幾格，比時間會響好幾次。</summary>
    private readonly HashSet<int> _ring = [];
    private readonly int[] _prevCooldown = new int[MatchSim.MaxPlayers];
    /// <summary>自己上次走過密道的時刻。</summary>
    private float _slipped = float.NegativeInfinity;
    /// <summary>皇冠飛到新榜首頭上要花的秒數。</summary>
    private const float CrownFlight = .5f;
    /// <summary>自己奪下榜首時，氣運有這麼多、而且離上次夠久才喝采。</summary>
    private const int LeadWorthCheering = 130;
    private const float CheerEvery = 10;
    /// <summary>背景偏暗或偏藍，朱砂色的爆炸範圍看不清楚。</summary>
    private bool _murky;
    /// <summary>目前的榜首與上一位榜首，沒有則為 -1。並列時前者是 -1，後者不變。</summary>
    private int _leader = -1, _lastLeader = -1;
    private Vector2 _crownFrom;
    private float _crowned = float.NegativeInfinity, _cheerAfter = CheerEvery;
    /// <summary>領先的是自己這隊（1）還是對方（-1）；還沒分出來時為 0。</summary>
    private int _side;
    private float _overtakeAfter = CheerEvery;
    private string? _overtake;
    /// <summary>戴著皇冠這麼久才被搶走，才值得說一聲；剛搶到就換人的混戰不說。</summary>
    private const float ReignWorthMissing = 6;
    /// <summary>這一格自己抱起聚寶盆。</summary>
    private bool _seized;
    private bool _landed = true, _tookLead, _lostLead;
    /// <summary>最近炸到自己的人會在名字旁邊蓋個「仇」字，這幾秒內炸回去就算報仇。</summary>
    private const float GrudgeSeconds = 10;
    private int _grudge = -1;
    private float _grudgeUntil;
    private bool _avenged;
    private DodgeWatch _dodges = null!;
    /// <summary>2P 起每個人的。</summary>
    private DodgeWatch[] _guestDodges = [];
    private bool _dodged;
    private Camera2D _camera = null!;
    private Backdrop _backdrop = null!;
    private GimmickHint _hint = null!;
    private ScreenView _screens = null!;
    private Font _font = null!;
    private Audio? _audio;

    /// <summary>主頁上給人看的對局：沒有介面要讓位，也不提示玩法。要在 <see cref="Setup"/> 之前設定。</summary>
    public bool Showcase { get; init; }
    /// <summary>真的有人在操作，不是自動示範或觀戰。</summary>
    public bool Playing { private get; init; }
    /// <summary>跟著 <c>localId</c> 這個人看，看的人自己沒有下場；大字要寫出在說誰，手把也不震。</summary>
    public bool Watching { private get; init; }
    /// <summary>看著這個畫面的人，依 1P、2P 的順序；只有一個人時可以不給。不只一個時一直看全場，大字也寫出在說誰。</summary>
    public int[] Us { private get; init; } = [];
    private int Crew => Math.Max(1, Us.Length);
    /// <summary>2P 起每個人的技能還要幾個 tick。</summary>
    public Func<int, int> Cooldown { private get; init; } = _ => 0;
    private bool Couch => Crew > 1;
    /// <summary>坐在一起的人分在兩隊。「友」是誰的朋友說不清楚，改寫紅藍，爆竹也不畫淡。</summary>
    private bool Split => Couch && _now.Teamed && Us.Any(id => _now.Players[id].Team != _now.Players[Us[0]].Team);
    /// <summary>「夜黑風高」時看得見多遠的人，0 是沒有限制。要在 <see cref="Setup"/> 之前設定。</summary>
    public float Sight { private get; init; }
    private NightView? _night;
    /// <summary>多人同機時，畫面上方的狀態牌與底下那行說明各占多高（畫面像素）。</summary>
    private const int CouchTop = 104, CouchBottom = 30;
    /// <summary>坐在這台電腦前的人。</summary>
    /// <summary>
    /// 看得到的事件。做這件事的人此刻藏在夜裡、又和自己無關的就不畫也不出聲：撿到的氣運直接不見，不會飛向看不見的人。
    /// 爆炸本身照常，爆竹點著時本來就看得到。
    /// </summary>
    private IReadOnlyList<GameEvent> Shown(IReadOnlyList<GameEvent> events)
    {
        if (!events.Any(Hidden)) return events;
        return [.. events.Where(e => !Hidden(e))];

        bool Hidden(GameEvent e) => e.PlayerId >= 0 && e.PlayerId < _now.Players.Length && !Mine(e.PlayerId) && !Mine(e.OtherId) && e.Kind switch
        {
            EventKind.SkillUsed or EventKind.Warded or EventKind.TrapSprung or EventKind.LuckPicked or EventKind.BagPicked or EventKind.PlayerHit => Night.Hides(_now.Players[e.PlayerId].Pos),
            // 分身消失前看得到才畫；藏在夜裡的分身位置是空的
            EventKind.DecoyGone => Sight > 0 && !_prev.Decoys.Any(d => d.OwnerId == e.PlayerId && !Night.Hides(d.Pos) && d.Pos.DistanceTo(e.Pos) < 40),
            _ => false,
        };
    }

    private bool Mine(int id) => id == _localId || Couch && Us.Contains(id);
    /// <summary>耳朵在哪裡；多人同機時在大家中間。</summary>
    private Vector2 Ear => Couch ? Us.Aggregate(Vector2.Zero, (sum, id) => sum + V(_now.Players[id].Pos)) / Crew : V(_now.Players[_localId].Pos);

    /// <summary>單機時自己叫「你」；做給別人看的動圖要換成名字。</summary>
    public (int Id, string Name)? Signed { private get; init; }

    public void Setup(ArenaMap map, MatchSnapshot first, int localId, Audio? audio)
    {
        _audio = audio;
        _map = map;
        _prev = _now = first;
        _localId = localId;
        // 重播精彩片段或中途接上時，第一格可能已經有木匠的牆
        _ground = first.Ground(map);
        _dodges = new(Rules);
        _guestDodges = [.. Enumerable.Range(1, Crew - 1).Select(_ => new DodgeWatch(Rules))];
        (_fx.NameCulprit, _fx.Wet, _fx.TitleOf) = (!Staged, InWater, TitleOf);
        _font = ThemeDB.GetProjectTheme()?.DefaultFont ?? ThemeDB.FallbackFont;
        _backdrop = new(map) { ZIndex = -20 };
        AddChild(_backdrop);
        AddChild(new AirView(map) { ZIndex = -15 });
        Weather weather = Skies.On(map);
        if (weather == Weather.Mist) AddChild(new MistView(map) { ZIndex = -14 });
        AddChild(_arena = new ArenaView(map) { ZIndex = -10 });
        if (CritterView.Lives(map)) AddChild(_critters = new(map) { ZIndex = -8 });
        AddChild(_cracks = new CrackView(map) { ZIndex = -9 });
        if (weather is Weather.Rain or Weather.Snow) AddChild(_settled = new SettleView(map, weather) { ZIndex = -9 });
        if (audio != null)
        {
            // 每次高低略有不同，像不同的鈴
            _arena.Rang += at =>
            {
                // 八個人跑來跑去時不要響個不停
                // 遠到聽不見的不算，免得佔掉身邊那一下
                if (_time < _chimeAfter || (at - Ear).Length() >= Audio.Range) return;
                _chimeAfter = _time + ChimeEvery;
                audio.Play(Audio.Sound.Chime, at - Ear, Chimes[GD.Randi() % Chimes.Length]);
            };
            // 終場接著重播精彩一擊時這一層只是藏起來，煙火還在放，聲音不能疊到重播上
            _backdrop.Boomed += () => { if (IsVisibleInTree()) audio.Play(Audio.Sound.Firework, FarAway, (float)GD.RandRange(.8, 1.15)); };
        }
        _murky = Skies.Dark(map) || map.Sunken;
        if (Skies.Dark(map)) AddChild(_glow = new GlowView(_arena.Decor) { ZIndex = -9 });
        if (MothView.Lives(map)) AddChild(_moths = new(GlowView.Lamps(_arena.Decor)) { ZIndex = -8 });
        AddChild(_scraps = new ScrapView(map) { ZIndex = -8 });
        AddChild(_screens = new ScreenView(map) { ZIndex = -7 });
        _screens.Begin(first.Fallen);
        AddChild(new WindView(map) { ZIndex = -9 });
        AddChild(new BeltView(map) { ZIndex = -9 });
        AddChild(new GustView(map) { ZIndex = -8 });
        AddChild(_geysers = new GeyserView(map) { ZIndex = -8 });
        AddChild(_clouds = new CloudView(map) { ZIndex = -9 });
        AddChild(_timber = new TimberView(map) { ZIndex = -7 });
        // 整張泡在水裡時，水色幾乎都放在人後面：總濃度不變，人物、名字與氣運才不會跟著發藍而認不出來
        // 平台與擺飾也在水色前面，站得上去的地方才一眼看得出來
        AddChild(new WaterView(map, map.Sunken ? .45f : .34f, _ripples = new(map)) { ZIndex = map.Sunken ? -11 : -8 });
        // 人的前面再蓋一層薄的，看起來才像泡在水裡
        AddChild(new WaterView(map, map.Sunken ? .05f : .2f, _ripples) { ZIndex = 1 });
        _ripples.Ground = _ground;
        if (Sight > 0) AddChild(_night = new(map, _arena.Decor, first.Phase == MatchPhase.Playing) { ZIndex = 1 });
        AddChild(_hint = new GimmickHint(map) { ZIndex = 2, Remember = Playing, NameOf = Couch ? new CouchPilot(0).NameOf : PlayerInput.NameOf });
        // 觀戰換人看時會重開畫面，維持原本的遠近，不要每次重新拉遠
        _away = Whole ? 1 : 0;
        Zoom = CloseUp;
        _camera = new Camera2D
        {
            Zoom = Vector2.One * Zoom, LimitLeft = 0, LimitTop = -(int)(TopBar / Zoom),
            LimitRight = (int)map.PixelWidth + (Staged ? 0 : BoardMargin), LimitBottom = (int)(map.PixelHeight + BottomBar / Zoom),
        };
        if (Fixed != null) (_camera.LimitTop, _camera.LimitBottom) = (0, (int)map.PixelHeight);
        AddChild(_camera);
        foreach (Pointer pointer in _pointers) AddChild(pointer);
        _camera.Position = Whole ? Crowd() : Aim(V(first.Players[localId].Pos));
        _camera.MakeCurrent();
    }

    /// <summary>新手教學還沒結束，一次只教一件事；或是在觀戰，按鍵的用途不同。這時不寫機關提示。</summary>
    /// <summary>這個人戴著的稱號；開場時寫在名字上面，也決定爆竹炸出的花樣。</summary>
    public Func<int, string> TitleOf { private get; init; } = _ => "";
    /// <summary>這個人帶著的跟班，沒帶是 0。</summary>
    public Func<int, int> PalOf { private get; init; } = _ => 0;
    /// <summary>稱號寫到什麼時候，之後收起來，混戰時才不擋畫面。</summary>
    private float _introduced = 4;
    public Func<bool> Teaching { private get; init; } = () => false;
    private GeyserView _geysers = null!;
    private CloudView _clouds = null!;
    private TimberView _timber = null!;
    /// <summary>這一刻的地形：原本的場地加上木匠的木作。</summary>
    private ArenaMap _ground = null!;
    /// <summary>自己的角色比快照早幾個 tick，見 <see cref="NetClient.Lead"/>。</summary>
    public Func<double> Lead { private get; init; } = () => 0;
    private double _lead;

    /// <summary>觀戰時把鏡頭拉遠到看得見全場。</summary>
    public bool Whole { get; set; }
    /// <summary>目前拉遠了多少，0–1。</summary>
    private float _away;

    /// <summary>重播時鏡頭要同時照顧到的地方。</summary>
    public Vector2? Watch { private get; init; }
    /// <summary>重播時上下黑邊的高度（畫面像素）。鏡頭多留這些空間，貼著場地邊緣的人才不會被遮住。</summary>
    public int TopBar { private get; init; }
    public int BottomBar { private get; init; }

    /// <summary>只是給人看的：主頁上的對局與賽後重播。</summary>
    /// <summary>看示範時鏡頭固定對準這一點與倍率，不跟著人。</summary>
    public (Vector2 Center, float Zoom)? Fixed { private get; init; }
    private bool Staged => Showcase || Watch != null;

    /// <summary>
    /// 配樂的緊張、入夜與水底悶聲跟著這一局走。看示範時「自己試試」只放音效：可能是對局中從暫停選單打開的，
    /// 不能和背後還在打的那一局搶配樂。
    /// </summary>
    private bool Moody => _audio != null && !Showcase;

    // 重播的主角當時可能在夜色裡，自己沒看到他
    private Vector2 Aim(Vector2 feet) => Watch is { } scene && Night.Hides(new(feet.X, feet.Y)) ? scene : Fixed?.Center ?? (Watch is { } spot ? (feet + new Vector2(0, -30)).Lerp(spot, .7f) : feet + new Vector2(0, -30));

    private ArenaView _arena = null!;
    private CritterView? _critters;
    private const float ChimeEvery = 1.5f;
    private float _chimeAfter;
    private static readonly float[] Chimes = [1, 1.125f, 1.25f, 1.5f];
    /// <summary>煙火在很遠的地方，聲音小。放在正上方，左右聲道一樣大，不會每一響都從右邊來。</summary>
    private static readonly Vector2 FarAway = new(0, -300);
    private ScrapView _scraps = null!;
    private MothView? _moths;
    private SettleView? _settled;
    private CrackView _cracks = null!;
    private GlowView? _glow;

    /// <summary>重播結束後把鏡頭拿回來。</summary>
    public void Focus() => _camera.MakeCurrent();

    /// <summary>快轉用：只記結算要說的次數，不演特效也不出聲。</summary>
    public void Skim(MatchSnapshot next, IReadOnlyList<GameEvent> events)
    {
        if (!next.Works.Select(w => w.Site).SequenceEqual(_now.Works.Select(w => w.Site))) _ripples.Ground = _ground = next.Ground(_map);
        _prev = _now = next;
        KeepGrudge(events);
        if (next.Phase == MatchPhase.Playing) _dodges.Advance(_ground, next, events, _localId);
    }

    public void Advance(MatchSnapshot next, IReadOnlyList<GameEvent> events)
    {
        _bombPrev.Clear();
        foreach (BombView b in _now.Bombs) _bombPrev[b.Id] = V(b.Pos);
        _orbPrev.Clear();
        foreach (OrbView o in _now.Orbs) _orbPrev[o.Id] = V(o.Pos);
        _bagPrev.Clear();
        foreach (BagView b in _now.Bags) _bagPrev[b.Id] = V(b.Pos);
        _decoyPrev.Clear();
        foreach (DecoyView d in _now.Decoys) _decoyPrev[d.Id] = d;
        _prev = _now;
        _now = next;
        // 夜裡看不見的人放技能、撿東西、被炸到，畫出特效或發出聲音就等於告訴大家他在哪
        IReadOnlyList<GameEvent> shown = Shown(events);
        if (next.Phase == MatchPhase.Playing && !Staged) _hint.Advance(next.Players[_localId], next.Bags, next.Fallen);
        _screens.Advance(next.Fallen, events, next.Tick);
        if (_timber.Advance(next.Works))
        {
            _arena.Gap(_timber.Open);
            _settled?.Gap(_timber.Open);
            _clouds.Gap(_timber.Open);
            _scraps.Gap(_timber.Open);
        }
        if (!next.Works.Select(w => w.Site).SequenceEqual(_prev.Works.Select(w => w.Site))) _ripples.Ground = _ground = next.Ground(_map);
        KeepTrails(events);
        _hint.Visible = !Teaching();
        _hint.Lift = _time < _introduced && TitleOf(_localId) != "" ? NameSize : 0;
        foreach (BombView b in next.Bombs)
            if (!_bombPrev.ContainsKey(b.Id)) _poses[b.OwnerId] = (Art.Pose.Throw, _time);
        foreach (GameEvent e in shown)
            if (e.Kind == EventKind.SkillUsed && (Profession)e.Amount != Profession.Commoner) _poses[e.PlayerId] = (Art.Pose.Cast, _time);
        // 倒數到二時互相作揖，請指教；倒數時還不能動，不會打斷誰
        if (next.Phase == MatchPhase.Countdown && Second(next.CountdownLeft) == 2 && Second(_prev.CountdownLeft) != 2 && next.Players.Length > 1 && !Staged)
            foreach (PlayerView p in next.Players) _poses[p.Id] = (Art.Pose.Salute, _time);
        if (next.Phase == MatchPhase.Finished && _prev.Phase != MatchPhase.Finished && next.Players.Length > 1 && !Staged)
            foreach (PlayerView p in next.Players) _poses[p.Id] = (Won(p) ? Art.Pose.Victory : Art.Pose.Salute, _time);
        foreach (GameEvent e in events)
        {
            if (e.Kind != EventKind.PlayerHit) continue;
            _struck[e.PlayerId] = _time;
            if (e.OtherId >= 0 && e.OtherId != e.PlayerId) _pals.Cheer(e.OtherId, _time);
        }
        foreach (GameEvent e in events)
        {
            if (e.Kind != EventKind.Exploded) continue;
            bool big = (Trick)e.Amount == Trick.Big;
            _arena.Shake(V(e.Pos), big ? 1.5f : 1);
            _critters?.Shake(V(e.Pos), big ? 1.5f : 1);
            _moths?.Shake(V(e.Pos), big ? 1.5f : 1);
            _scraps.Scatter(V(e.Pos), big);
            if (_settled?.Blow(_ground, V(e.Pos), big) is { Count: > 0 } snow) _fx.Kick(V(e.Pos), snow, true);
            if (_cracks.Burst(_ground, V(e.Pos), big) is { Count: > 0 } ice) _fx.Kick(V(e.Pos), ice, false);
            // 關掉畫面震動的人多半也不想看到閃光
            if (ShakeOn) _glow?.Burst(V(e.Pos), big ? 1.5f : 1);
            _night?.Burst(V(e.Pos));
            _pals.Startle(V(e.Pos), big ? 150 : 100, _time);
        }
        int keeper = next.Bowl?.HolderId ?? -1;
        _seized = keeper == _localId && _prev.Bowl?.HolderId != _localId;
        int before = _prev.Bowl?.HolderId ?? -1;
        if (keeper >= 0 && keeper != before) _audio?.Play(Audio.Sound.Bowl, V(next.Players[keeper].Pos) - Ear);
        // 被炸飛的聚寶盆先往上拋，往下掉到停住的那一刻才是落地的聲音
        if (keeper >= 0 || next.Bowl == null) _bowlFall = null;
        else if (before >= 0) _bowlFall = 0;
        else if (_bowlFall is { } falling && _prev.Bowl is { } was && next.Bowl is { } now)
        {
            float drop = now.Pos.Y - was.Pos.Y;
            if (falling > 0 && drop <= 0) { _audio?.Play(Audio.Sound.BowlDrop, V(now.Pos) - Ear); _bowlFall = null; }
            else _bowlFall = drop;
        }
        FindMoves();
        KeepPals();
        FindLeader();
        _overtake = Overtaken();
        if (!Staged) KeepGrudge(events);
        (_fx.Us, _fx.Everywhere) = (Us, Whole);
        _fx.Advance(_prev, next, shown, _localId);
        _dodged = !Staged && next.Phase == MatchPhase.Playing && _dodges.Advance(_ground, next, events, _localId);
        if (_dodged) _fx.Dodge(V(next.Players[_localId].Pos), V(next.Players[_localId].Vel));
        for (int seat = 1; seat < Crew && next.Phase == MatchPhase.Playing; seat++)
        {
            int id = Us[seat];
            if (!_guestDodges[seat - 1].Advance(_ground, next, events, id)) continue;
            _fx.Dodge(V(next.Players[id].Pos), V(next.Players[id].Vel));
            if (!_dodged) _audio?.Play(Audio.Sound.Whoosh, default, 1.6f);
        }
        foreach ((PlayerView was, PlayerView p) in Steps())
        {
            Vector2 feet = V(p.Pos);
            if (Bounced(was, p))
            {
                _fx.Drum(feet);
                _arena.Thump(V(was.Pos));
            }
            if (Riding(p)) _fx.Lift(feet);
            if (Launched(was, p)) _fx.Splash(feet, 16);
            if (Skids(was, p)) _fx.Skid(feet, p.Vel.X);
            if (_settled == null || !p.OnGround) continue;
            bool landed = !was.OnGround && was.Vel.Y >= 150;
            if ((landed || MathF.Abs(p.Vel.X) > 60) && _settled.Tread(feet)) _fx.Tread(feet, p.Vel.X, _settled.Snowy, landed);
        }
        for (int i = 0; i < next.Players.Length; i++)
        {
            if (!Slipped(i)) continue;
            _fx.Slip(V(_prev.Players[i].Pos), V(next.Players[i].Pos));
            if (i == _localId && !Staged && !Couch) _slipped = _time;
        }
        // 分身走密道也要有塵土，不然對手看得出真假
        foreach (DecoyView d in next.Decoys)
            if (Slipped(d)) _fx.Slip(V(_decoyPrev[d.Id].Pos), V(d.Pos));
        foreach (BombView b in next.Bombs)
        {
            if (b.Trick == Trick.None) continue;
            if (!_bombPrev.TryGetValue(b.Id, out Vector2 from)) _fx.Fling(V(b.Pos));
            else if (b.Trick == Trick.Rocket) _fx.Smoke(V(b.Pos), Heading(b));
            else if (b.Trick == Trick.Scatter && from.DistanceTo(V(b.Pos)) > 2) _fx.Trail(V(b.Pos));
        }
        FindSplashes();
        foreach (GameEvent e in events) if (e.Kind == EventKind.Exploded) Churn(e);
        foreach (Vector2 at in _screens.JustFell) _fx.Drum(at);
        if (!Staged && !Watching) Rumble(events);
        if (Couch)
        {
            foreach (int id in Us)
            {
                int cd = id == _localId ? next.SkillCooldown : Cooldown(id);
                int was = id == _localId ? _prev.SkillCooldown : _prevCooldown[id];
                if (Readied(was, cd, _prev.Players[id], next.Players[id])) MarkReady(id);
                _prevCooldown[id] = cd;
            }
        }
        else if (Readied(_prev.SkillCooldown, next.SkillCooldown, _prev.Players[_localId], next.Players[_localId])) MarkReady(_localId);
        if (events.Any(e => e.Kind == EventKind.PlayerHit && e.PlayerId == _localId) && !Whole) _hurt = 1;
        // 觀戰時誰登上榜首都會說，但只有自己看的那位登上才算他得分
        Scored = _tookLead && Mine(_leader) || events.Any(e => e.Kind == EventKind.PlayerHit && Mine(e.OtherId) && e.PlayerId != e.OtherId);
        if (_audio != null)
        {
            if (Moody)
            {
                _audio.Rush = next.Phase == MatchPhase.Playing && Second(next.TicksLeft) <= Hud.RushSeconds;
                _audio.Diving = !Couch && !_map.Sunken && InWater(Ear - new Vector2(0, PlayerMotion.Height / 2));
            }
            PlaySounds(shown, _audio);
            // 炸到越多人鼓聲越高
            if (_fx.ChainGrew > 0) _audio.Play(Audio.Sound.Drum, default, .9f + _fx.ChainGrew * .15f);
            // 觀戰時不站在哪一邊，別人反超或登上榜首用平平的鼓聲
            else if (_overtake != null) _audio.Play(Audio.Sound.Drum, default, Watching ? 1 : _side > 0 ? 1.4f : .7f);
            else if (_avenged && !Couch || _tookLead) _audio.Play(Audio.Sound.Drum, default, _tookLead && !Mine(_leader) ? 1 : 1.4f);
            else if (_lostLead && !Couch) _audio.Play(Audio.Sound.Drum, default, .7f);
            if (_dodged) _audio.Play(Audio.Sound.Whoosh, default, 1.6f);
        }
    }

    /// <summary>找出剛起跳、落地或被炸的人，讓身體跟著拉長或壓扁。</summary>
    private void FindMoves()
    {
        for (int i = 0; i < _now.Players.Length; i++)
        {
            PlayerView was = _prev.Players[i], p = _now.Players[i];
            _arena.Brush(V(p.Pos) - new Vector2(0, PlayerMotion.Height / 2), V(p.Vel));
            _critters?.Brush(V(p.Pos));
            Bend(i, was.OnGround, was.Vel.Y, p.OnGround, p.Vel.Y);
        }
        foreach (DecoyView d in _now.Decoys)
        {
            _arena.Brush(V(d.Pos) - new Vector2(0, PlayerMotion.Height / 2), V(d.Vel));
            _critters?.Brush(V(d.Pos));
            if (_decoyPrev.TryGetValue(d.Id, out DecoyView was)) Bend(KeyOf(d), was.OnGround, was.Vel.Y, d.OnGround, d.Vel.Y);
        }

        void Bend(int key, bool grounded, float fall, bool grounds, float rise)
        {
            if (!grounded && grounds && fall >= 150) _squash[key] = (_time, Mathf.Min(fall / 1600, .28f));
            else if (grounded && !grounds && rise < -150) _squash[key] = (_time, -.2f);
        }
    }

    /// <summary>分身在 <see cref="_squash"/> 裡的鍵；玩家用 0 以上的編號，所以取負數。</summary>
    private static int KeyOf(DecoyView d) => -d.Id;

    /// <summary>這一格的移動比跑得還遠：他有分身在場，本尊和分身在快照裡換了位子；或他是更夫，剛用了倒更；或是剛走出、走進夜色。都不能從原處滑過去。</summary>
    private bool Swapped(int owner, Vec2 from, Vec2 to) =>
        Night.Hides(from) || Night.Hides(to) || from.DistanceTo(to) > NetClient.MaxStride * Math.Max(1, _now.Tick - _prev.Tick) && (_now.Players[owner].Profession == Profession.NightWatchman || _now.Decoys.Any(d => d.OwnerId == owner) || _prev.Decoys.Any(d => d.OwnerId == owner));

    /// <summary>更夫最近幾秒站過的地方，最舊的在前面。</summary>
    private readonly Dictionary<int, List<PlayerView>> _trails = [];

    /// <summary>記下更夫走過的路：自己看得到現在按下去會回到哪裡，用出來時大家看得到人沿著原路倒退回去。</summary>
    private void KeepTrails(IReadOnlyList<GameEvent> events)
    {
        foreach (PlayerView p in _now.Players)
        {
            if (p.Profession != Profession.NightWatchman) continue;
            if (!_trails.TryGetValue(p.Id, out List<PlayerView>? trail)) _trails[p.Id] = trail = [];
            if (Night.Hides(p.Pos))
            {
                trail.Clear();
                continue;
            }
            // 連線時事件和位置可能差幾格到，以位置真的跳開為準
            if (trail.Count > 0 && !Slipped(p.Id) && Swapped(p.Id, trail[^1].Pos, p.Pos))
            {
                if (_now.Phase == MatchPhase.Playing) _fx.Rewind(trail, p);
                trail.Clear();
            }
            for (int i = Math.Max(1, _now.Tick - _prev.Tick); i > 0; i--) trail.Add(p);
            if (trail.Count > Professions.RewindTicks + 1) trail.RemoveRange(0, trail.Count - Professions.RewindTicks - 1);
        }
    }

    /// <summary>本尊和分身換了位子，或分身散了，跟班要留在原本那個身體旁邊；照編號認人的話，兩隻會交叉飛過去。</summary>
    private void KeepPals()
    {
        for (int i = 0; i < _now.Players.Length; i++)
        {
            if (PalOf(i) == 0) continue;
            int owner = i;
            // 兩個分身在場時散掉一個，換位子的可能是另一個分身，本尊那格沒動
            bool moved = Swapped(i, _prev.Players[i].Pos, _now.Players[i].Pos)
                || _now.Decoys.Any(d => d.OwnerId == owner && _decoyPrev.TryGetValue(d.Id, out DecoyView old) && Swapped(owner, old.Pos, d.Pos));
            if (!moved) continue;
            List<(int Key, Vec2 Pos)> was = [(i, _prev.Players[i].Pos), .. _decoyPrev.Values.Where(d => d.OwnerId == owner).Select(d => (KeyOf(d), d.Pos))];
            List<(int Key, Vec2 Pos)> now = [(i, _now.Players[i].Pos), .. _now.Decoys.Where(d => d.OwnerId == owner).Select(d => (KeyOf(d), d.Pos))];
            // 由近到遠一對一配，兩個身體不會搶同一隻跟班；配不到的照自己的編號
            var mapping = new List<(int From, int To)>();
            HashSet<int> usedFrom = [], usedTo = [];
            foreach (var (w, b) in was.SelectMany(w => now.Select(b => (w, b))).OrderBy(p => p.w.Pos.DistanceTo(p.b.Pos)))
                if (!usedFrom.Contains(w.Key) && !usedTo.Contains(b.Key)) { usedFrom.Add(w.Key); usedTo.Add(b.Key); mapping.Add((w.Key, b.Key)); }
            _pals.Rename([.. mapping]);
        }
    }

    /// <summary>起跳拉長、落地壓扁，體積不變，很快彈回原狀。</summary>
    private Vector2 Stretch(int id)
    {
        if (!_squash.TryGetValue(id, out var s) || _time - s.At > SquashSeconds) return Vector2.One;
        float left = 1 - (_time - s.At) / SquashSeconds, amount = s.Amount * left * Mathf.Cos((1 - left) * Mathf.Pi * 1.5f);
        return new(1 + amount, 1 - amount);
    }

    /// <summary>自己遇到事時震動手把或手機。同一刻有好幾件時只震最要緊的那一件。</summary>
    private void Rumble(IReadOnlyList<GameEvent> events)
    {
        if (Couch)
        {
            // 各震各的手把
            for (int seat = 0; seat < Crew; seat++)
                if (Felt(Us[seat], events) is { } each) PlayerInput.Rumble(CouchPilot.PadOf(seat), each.Strength, each.Seconds);
            return;
        }
        if (Felt(_localId, events) is { } felt) PlayerInput.Rumble(felt.Strength, felt.Seconds);
        else if (Launched(_localId) || _dodged) PlayerInput.Rumble(.4f, .12f);
        else if (events.Any(e => e.Kind == EventKind.Exploded && V(e.Pos).DistanceTo(V(_now.Players[_localId].Pos)) < 120)) PlayerInput.Rumble(.3f, .1f);
    }

    private (float Strength, float Seconds)? Felt(int id, IReadOnlyList<GameEvent> events)
    {
        bool Got(EventKind kind) => events.Any(e => e.Kind == kind && e.PlayerId == id);
        bool Did(EventKind kind) => events.Any(e => e.Kind == kind && e.OtherId == id);
        // 分身用的是本尊的編號，分身踩到的蠱罐離本尊很遠，本尊沒有被拖慢
        bool Stepped() => events.Any(e => e.Kind == EventKind.TrapSprung && e.PlayerId == id && V(e.Pos).DistanceTo(V(_now.Players[id].Pos)) < 3 * ArenaMap.TileSize);
        return Got(EventKind.PlayerHit) ? (.9f, .3f)
            // 中蠱時不一定正看著自己的腳下
            : Stepped() ? (.6f, .25f)
            : Got(EventKind.Warded) || Did(EventKind.PlayerHit) ? (.5f, .15f)
            : Did(EventKind.TrapSprung) || Bounced(id) ? (.4f, .12f)
            : null;
    }

    /// <summary>中途離開對局時，戰鼓不能跟回主選單。</summary>
    public override void _ExitTree()
    {
        if (Moody) _audio!.Rush = _audio.Diving = false;
    }

    /// <summary>分隊時比較兩隊總和，超過對方的那一刻喊出來。勢均力敵時會來回換，隔一段時間才喊下一次。</summary>
    private string? Overtaken()
    {
        if (!_now.Teamed || _now.Phase != MatchPhase.Playing) return null;
        int mine = _now.Players[_localId].Team, lead = Math.Sign(_now.TeamLuck(mine) - _now.TeamLuck(Teams.Other(mine)));
        if (lead == 0 || lead == _side) return null;
        bool turned = _side != 0 && _time > _overtakeAfter;
        _side = lead;
        if (!turned) return null;
        _overtakeAfter = _time + CheerEvery;
        return Watching ? $"{Teams.Names[lead > 0 ? mine : Teams.Other(mine)]}反超！" : lead > 0 ? "我隊反超！" : "被反超了！";
    }

    /// <summary>這一格自己炸到人或登上榜首。</summary>
    public bool Scored { get; private set; }

    /// <summary>兩隊剛換人領先、自己剛炸到好幾個人、剛奪下或丟掉榜首時的大字，沒有就是 null。</summary>
    public string? Praise =>
        _overtake != null ? _overtake
        : _fx.ChainGrew > 0 ? Whose(_fx.ChainOwner) + Effects.Praise(_fx.ChainGrew)
        : _avenged && !Couch ? Whose(_localId) + "報仇！"
        : _seized && !Couch ? Whose(_localId) + "搶到聚寶盆！"
        : _tookLead ? Whose(_leader) + "登上榜首！"
        : _lostLead && !Couch ? "榜首被搶走了！"
        : null;

    /// <summary>觀戰時說哪隊反超，就用那一隊的顏色；其他照平常。</summary>
    public Color? PraiseColor => Watching && _overtake != null ? Palette.Team(_now.TeamLuck(Teams.Blue) > _now.TeamLuck(Teams.Red) ? Teams.Blue : Teams.Red) : null;

    /// <summary>自己下場時不必寫名字；觀戰時沒寫會以為在說自己。</summary>
    private string Whose(int id) => Watching || Couch ? $"{_now.Players[id].Name} " : "";

    private readonly int[] _hitBy = new int[MatchSim.MaxPlayers], _hitOn = new int[MatchSim.MaxPlayers];

    /// <summary>這局最常炸自己的人，與自己最常炸的人；只炸過一次不算，沒有則為 null。</summary>
    public ((int Id, int Times)? By, (int Id, int Times)? On) Rivals => (Most(_hitBy), Most(_hitOn));

    private readonly int[,] _blows = new int[MatchSim.MaxPlayers, MatchSim.MaxPlayers];

    /// <summary>多人同機時誰炸到誰幾次，次數多的在前；沒炸到的不列。</summary>
    public IEnumerable<(int From, int To, int Times)> Exchange =>
        from a in Us from b in Us where _blows[a, b] > 0 orderby _blows[a, b] descending select (a, b, _blows[a, b]);

    /// <summary>這局驚險閃過幾次。</summary>
    public int Dodges => _dodges.Count;

    /// <summary>這局對手的爆竹炸到自己的分身幾次。</summary>
    public int Fooled { get; private set; }

    private static (int, int)? Most(int[] hits) => hits.Max() is var top and > 1 ? (Array.IndexOf(hits, top), top) : null;

    private readonly List<(Vec2 Pos, int By, int On)> _spots = [];
    /// <summary>這一局每次命中的位置，結算的「炸點」用。</summary>
    public IReadOnlyList<(Vec2 Pos, int By, int On)> Spots => _spots;

    private void KeepGrudge(IReadOnlyList<GameEvent> events)
    {
        _avenged = false;
        if (_time > _grudgeUntil) _grudge = -1;
        foreach (GameEvent e in events)
        {
            if (e.Kind == EventKind.DecoyGone && e.PlayerId == _localId && e.OtherId >= 0 && e.OtherId != _localId
                && (!_now.Teamed || _now.Players[_localId].Team != _now.Players[e.OtherId].Team)) Fooled++;
            if (e.Kind == EventKind.PlayerHit) _spots.Add((e.Pos, e.OtherId, e.PlayerId));
            if (e.Kind != EventKind.PlayerHit || e.OtherId < 0 || e.OtherId == e.PlayerId) continue;
            _blows[e.OtherId, e.PlayerId]++;
            if (e.PlayerId == _localId) _hitBy[e.OtherId]++;
            if (e.OtherId == _localId) _hitOn[e.PlayerId]++;
            if (e.OtherId == _localId && e.PlayerId == _grudge) (_avenged, _grudge) = (true, -1);
            else if (e.PlayerId == _localId && !Couch) (_grudge, _grudgeUntil) = (e.OtherId, _time + GrudgeSeconds);
        }
    }

    public void Say(IReadOnlyList<Shout> shouts)
    {
        _bubbles.Say(shouts, _time);
        foreach (Shout s in shouts)
        {
            Art.Pose pose = Art.Feeling(s.Line);
            // 主人高興，跟班跟著翻一圈
            if (pose is Art.Pose.Laugh or Art.Pose.Cheer) _pals.Cheer(s.PlayerId, _time);
            if (pose != Art.Pose.Auto && _time - _poses.GetValueOrDefault(s.PlayerId, (Art.Pose.Auto, -1)).Since > .6f) _poses[s.PlayerId] = (pose, _time);
        }
        foreach (Shout s in shouts) _audio?.Shout(s.Line, V(_now.Players[s.PlayerId].Pos) - Ear);
    }

    public void Say(ChatLine line)
    {
        if (line.Seat < _now.Players.Length && _now.Players[line.Seat].Name == line.Name) _bubbles.Say(line.Seat, line.Text, _time);
    }

    private void PlaySounds(IReadOnlyList<GameEvent> events, Audio audio)
    {
        Vector2 ear = Ear;
        int scored = 0;
        foreach (GameEvent e in events)
        {
            Vector2 at = V(e.Pos) - ear;
            switch (e.Kind)
            {
                case EventKind.MatchStarted: audio.Play(Audio.Sound.Start); break;
                case EventKind.MatchEnded: audio.Play(Audio.Sound.Finish); break;
                case EventKind.Exploded:
                    bool big = (Trick)e.Amount == Trick.Big;
                    audio.Explode(at, big, !_map.Sunken && InWater(V(e.Pos)), _map.Sunken);
                    // 大爆竹多一聲低沉的鼓，隔著半個畫面也聽得出來
                    if (big) audio.Play(Audio.Sound.Drum, at, .6f);
                    break;
                // 自己挨炸的聲音低一些
                case EventKind.PlayerHit when Mine(e.PlayerId): audio.Play(Audio.Sound.Hit, at, .8f); break;
                // 炸到人不管多遠都聽得到，同時炸到幾個就一聲比一聲高
                case EventKind.PlayerHit when Mine(e.OtherId):
                    audio.Play(Audio.Sound.Hit, at);
                    audio.Play(Audio.Sound.Score, default, 1 + scored++ * .12f);
                    break;
                case EventKind.LuckPicked when Mine(e.PlayerId): audio.PlayCoin(_time); break;
                case EventKind.NaturalSpawned: audio.Play(Audio.Sound.Natural); break;
                case EventKind.BagPicked: audio.Play(Audio.Sound.Bag, at); break;
                case EventKind.Warded: audio.Play(Audio.Sound.Ward, at); break;
                case EventKind.TrapSprung: audio.Play(Audio.Sound.Gu, at); break;
                case EventKind.WorkBroken: audio.Play(Audio.Sound.Splinter, at); break;
                case EventKind.DecoyGone: audio.Play(Audio.Sound.Whoosh, at, 1.3f); break;
                case EventKind.SkillUsed: audio.Play(Audio.Sound.SkillTalisman + e.Amount, at); break;
            }
        }
        // 沒有對應事件的動作，從前後兩份快照的差異判斷
        foreach (BombView b in _now.Bombs)
            if (!_bombPrev.ContainsKey(b.Id)) audio.Play(b.Trick == Trick.Rocket ? Audio.Sound.Rocket : Audio.Sound.Place, V(b.Pos) - ear);
        foreach ((PlayerView before, PlayerView p) in Steps())
            if (Bounced(before, p)) audio.Play(Audio.Sound.Drum, V(p.Pos) - ear);
        if (!Staged) Warn(audio);
        foreach (Vector2 at in _screens.JustFell) audio.Play(Audio.Sound.Topple, at - ear);
        foreach (Vector2 at in _splashes) audio.Play(Audio.Sound.Splash, at - ear);
        // 三口一起噴，只從最近的那口出聲
        if (_now.Phase == MatchPhase.Playing && _geysers.Nearest(ear) is { } vent)
        {
            // 和畫出來的水柱用同一個時間，連線時才不會水柱先噴、聲音後到；看跨過沒有，快照跳格或停住時才不會漏掉或播兩次
            int lead = (int)Math.Round(_lead), then = _prev.Tick + lead, at = _now.Tick + lead;
            if (at > then && Geyser.Until(then) > Geyser.WarnTicks && Geyser.Until(at) is > 0 and <= Geyser.WarnTicks) audio.Play(Audio.Sound.Simmer, vent - ear);
            if (Geyser.Erupting(at) && !Geyser.Erupting(then)) audio.Play(Audio.Sound.Geyser, vent - ear);
        }
        for (int i = 0; i < _now.Players.Length; i++)
        {
            PlayerView from = _prev.Players[i], to = _now.Players[i];
            if (Slipped(i)) audio.Play(Audio.Sound.Passage, V(to.Pos) - ear);
            else if (Riding(to) && !Riding(from)) Gust(i, V(to.Pos) - ear, 1);
            // 橫風大家都在裡面走來走去，只有自己走進去才出聲，音高低一些
            else if (i == _localId && Windy(to) && !Windy(from)) Gust(i, default, .7f);
        }
        // 聽得出沒有聲音的是分身就白藏了
        foreach (DecoyView d in _now.Decoys)
            if (Slipped(d)) audio.Play(Audio.Sound.Passage, V(d.Pos) - ear);
            else if (_decoyPrev.TryGetValue(d.Id, out DecoyView old) && Riding(Mimic(d)) && !Riding(Mimic(old))) Gust(d.OwnerId, V(d.Pos) - ear, 1);
        PlayerView was = _prev.Players[_localId], me = _now.Players[_localId];
        if (was.OnGround && !me.OnGround && me.Vel.Y < -150 && !me.Stunned && !Bounced(_localId)) audio.Play(Audio.Sound.Jump);
        if (!was.OnGround && me.OnGround && was.Vel.Y >= 150) audio.Play(OnBoards(me) ? Audio.Sound.LandWood : Audio.Sound.Land, default, 1.25f - Mathf.Min(was.Vel.Y / 1600, .4f));
        // 每跑一步的距離響一次；離地就從頭算，落地聲之後才不會馬上又一步
        _stride = me.OnGround && !me.Stunned && Mathf.Abs(me.Vel.X) > 20 ? _stride + Mathf.Abs(me.Vel.X) / MatchConfig.TickRate : 0;
        if (_stride >= StepLength)
        {
            _stride -= StepLength;
            _leftFoot = !_leftFoot;
            audio.Play(Footing(me), default, _leftFoot ? 1 : 1.12f);
        }
        if (_now.Phase == MatchPhase.Countdown ? Second(_now.CountdownLeft) != Second(_prev.CountdownLeft)
            : _now.Phase == MatchPhase.Playing && Second(_now.TicksLeft) <= 10 && Second(_now.TicksLeft) != Second(_prev.TicksLeft))
            audio.Play(Audio.Sound.Tick);
    }

    /// <summary>踩在什麼上面，腳步聲就不同：雨天的濕地、雪天與寒江的雪地、木板平台，其他都是一般的。</summary>
    private Audio.Sound Footing(PlayerView p)
    {
        if (_map.Look == Maps.FrozenRiver) return _map.IceAt(ArenaMap.ToTile(p.Pos.X), ArenaMap.ToTile(p.Pos.Y + 1)) ? Audio.Sound.Step : Audio.Sound.StepSnow;
        return _settled?.Covers(V(p.Pos)) != true ? OnBoards(p) ? Audio.Sound.StepWood : Audio.Sound.Step : _settled.Snowy ? Audio.Sound.StepSnow : Audio.Sound.StepWet;
    }

    /// <summary>平台不是木板也不是竹排的場地：岩石、珊瑚與雲。</summary>
    private static readonly ArenaMap[] Boardless = [Maps.Cliff, Maps.Grotto, Maps.FrozenRiver, Maps.DragonPalace, Maps.CloudSea];

    /// <summary>
    /// 踩在可以從底下跳上去的平台上，腳步聲是空心的；身體寬，站在平台邊緣也算。
    /// 雲台不是木頭；木匠搭的台子在哪張場地都是木頭，原本就有的平台才看場地的外觀。
    /// </summary>
    private bool OnBoards(PlayerView p)
    {
        int y = ArenaMap.ToTile(p.Pos.Y + 1);
        foreach (float dx in (float[])[0, -PlayerMotion.HalfWidth + 1, PlayerMotion.HalfWidth - 1])
        {
            int x = ArenaMap.ToTile(p.Pos.X + dx);
            Tile under = _ground.At(x, y);
            if (under == Tile.Empty) continue;
            if (under != Tile.OneWay || _map.CloudAt(x, y)) return false;
            return _map.At(x, y) != Tile.OneWay || !Boardless.Contains(_map.Look);
        }
        return false;
    }

    private static readonly MatchConfig Rules = new();
    /// <summary>引信剩這麼多時還站在炸得到的地方，就聽得到嘶嘶聲。</summary>
    private const int WarnTicks = 24;
    private readonly HashSet<int> _warned = [];

    /// <summary>技能好了響一聲；腳邊有快爆的爆竹時響引信聲，每顆只響一次。</summary>
    private void Warn(Audio audio)
    {
        if (_now.Phase != MatchPhase.Playing) return;
        if (Couch)
        {
            foreach (int id in Us)
                if (_ring.Remove(id)) audio.Play(Audio.Sound.Ready, V(_now.Players[id].Pos) - Ear);
        }
        else if (_ring.Remove(_localId))
        {
            audio.Play(Audio.Sound.Ready);
        }
        _warned.RemoveWhere(id => _now.Bombs.All(b => b.Id != id));
        PlayerView me = _now.Players[_localId];
        // 自己踩著的雲開始發抖；別朵雲用看的就好，不然每四秒響一次
        int row = ArenaMap.ToTile(me.Pos.Y + 1);
        // 雲畫在領先的時間上，自己也是預測的位置，聲音要對上那朵雲在抖的時候
        int lead = (int)Math.Round(_lead);
        if (me.OnGround && _map.CloudAt(ArenaMap.ToTile(me.Pos.X), row) && Cloud.Fraying(_now.Tick + lead, row) && !Cloud.Fraying(_prev.Tick + lead, row))
            audio.Play(Audio.Sound.Fray);
        foreach (BombView b in _now.Bombs)
        {
            if (_warned.Contains(b.Id) || !Dangerous(b, _localId)) continue;
            _warned.Add(b.Id);
            audio.Play(Audio.Sound.Fuse, V(b.Pos) - V(me.Pos));
        }
    }

    /// <summary>這顆爆竹快爆了、不是沖天炮與隊友爆竹，而且沒被牆或立著的屏風擋住，確實炸得到目標。</summary>
    private bool Dangerous(BombView b, int targetId) =>
        b.Fuse <= WarnTicks && b.Trick != Trick.Rocket && !Friendly(b, targetId)
        && MatchSim.BlastReaches(_ground, b.Pos, _now.Players[targetId].Pos, Rules.Blast(b.Trick), _now.Fallen);

    /// <summary>皮影師氣運低於門檻時放不出分身。</summary>
    private static bool Broke(PlayerView p) => p.Profession == Profession.ShadowPuppeteer && p.Luck < Professions.DecoyCost;

    /// <summary>技能這一格才能用：冷卻剛好；或皮影師冷卻早就好了，氣運這一格才夠。</summary>
    private static bool Readied(int was, int cooldown, PlayerView before, PlayerView now) =>
        cooldown == 0 && !Broke(now) && (was > 0 || Broke(before));

    private void MarkReady(int id)
    {
        _ready[id] = _time;
        _ring.Add(id);
    }

    /// <summary>這名本地玩家的技能是否已冷卻完成且氣運足夠（1P 看快照，多人同機 2P 起看 LocalMatch.Cooldown）。</summary>
    private bool SkillReady(int id) => !Broke(_now.Players[id]) && (id == _localId ? _now.SkillCooldown == 0 : Couch && Us.Contains(id) && Cooldown(id) == 0);

    /// <summary>隊友的爆竹，炸不到自己；自己放的會。</summary>
    private bool Friendly(BombView b) => !Split && Friendly(b, _localId);

    private bool Friendly(BombView b, int targetId)
    {
        int mine = _now.Players[targetId].Team;
        return b.OwnerId != targetId && mine != Teams.None && _now.Players[b.OwnerId].Team == mine;
    }

    /// <summary>正被上升氣流托著。氣流的速度固定，一般跳躍不會剛好落在這個值。</summary>
    private bool Riding(PlayerView p) => MathF.Abs(p.Vel.Y + PlayerMotion.WindSpeed) < 2 && _map.WindAt(ArenaMap.ToTile(p.Pos.X), ArenaMap.ToTile(p.Pos.Y - PlayerMotion.Height / 2));

    private bool Windy(PlayerView p) => _map.GustAt(ArenaMap.ToTile(p.Pos.X), ArenaMap.ToTile(p.Pos.Y - PlayerMotion.Height / 2)) != 0;

    /// <summary>同一個人在風的邊緣進進出出時不重複出聲。</summary>
    private void Gust(int id, Vector2 offset, float pitch)
    {
        if (_time - _gusted.GetValueOrDefault(id, -10) < 1.2f) return;
        _gusted[id] = _time;
        _audio?.Play(Audio.Sound.Whoosh, offset, pitch);
    }

    /// <summary>剛被間歇泉沖起來。</summary>
    /// <summary>
    /// 剛被泉水沖起來。跳進噴發中的泉水時本來就比泉水快，慢下來剛好卡在泉水的速度，所以不能只看之前比較慢；
    /// 跳在半空中也可能剛好減速到同一個數，所以還要看人在不在噴發的泉水裡。
    /// </summary>
    private bool Launched(PlayerView was, PlayerView p) => p.Vel.Y == -Geyser.Speed && was.Vel.Y != -Geyser.Speed
        && Geyser.Erupting(_now.Tick) && _map.GeyserAt(ArenaMap.ToTile(p.Pos.X), ArenaMap.ToTile(p.Pos.Y - PlayerMotion.Height / 2));
    private bool Launched(int id) => Launched(_prev.Players[id], _now.Players[id]);

    /// <summary>場上每個身體這一步的前後，分身也算：分身踩了鼓、滑過冰卻沒有反應，對手就看得出是假的。</summary>
    private IEnumerable<(PlayerView Was, PlayerView Now)> Steps()
    {
        for (int i = 0; i < _now.Players.Length; i++)
            if (!Swapped(i, _prev.Players[i].Pos, _now.Players[i].Pos)) yield return (_prev.Players[i], _now.Players[i]);
        foreach (DecoyView d in _now.Decoys)
            if (_decoyPrev.TryGetValue(d.Id, out DecoyView old) && !Swapped(d.OwnerId, old.Pos, d.Pos)) yield return (Mimic(old), Mimic(d));
    }

    /// <summary>在冰上煞不住：還滑得很快，卻已經慢下來或想往回走。</summary>
    private bool Skids(PlayerView was, PlayerView p)
    {
        float speed = MathF.Abs(p.Vel.X);
        return was.OnGround && p.OnGround && speed > 30 && (speed < MathF.Abs(was.Vel.X) - .5f || p.Vel.X * p.Facing < 0)
            && _map.IceAt(ArenaMap.ToTile(p.Pos.X), ArenaMap.ToTile(p.Pos.Y + 1));
    }

    /// <summary>剛走過密道。進場與換局不會讓高度剛好不變，只有密道會。</summary>
    private bool Slipped(int id) => Slipped(id, _prev.Players[id].Pos, _now.Players[id].Pos);
    private bool Slipped(DecoyView d) => _decoyPrev.TryGetValue(d.Id, out DecoyView was) && Slipped(d.OwnerId, was.Pos, d.Pos);

    private bool Slipped(int owner, Vec2 from, Vec2 to)
    {
        if (!_map.Passed(from, to)) return false;
        // 本尊和分身在快照裡換位子時，上一格那裡就站著他的另一個身體
        float stride = NetClient.MaxStride * Math.Max(1, _now.Tick - _prev.Tick);
        return _prev.Players[owner].Pos.DistanceTo(to) > stride && !_prev.Decoys.Any(d => d.OwnerId == owner && d.Pos.DistanceTo(to) <= stride);
    }

    /// <summary>踩到大鼓的那一刻：只有鼓能讓上升速度遠超過跳躍。</summary>
    private static bool Bounced(PlayerView was, PlayerView p)
    {
        const float Fast = -(PlayerMotion.DrumSpeed + PlayerMotion.JumpSpeed) / 2;
        return p.Vel.Y < Fast && was.Vel.Y >= Fast;
    }
    private bool Bounced(int id) => Bounced(_prev.Players[id], _now.Players[id]);

    /// <summary>這個 tick 有人或爆竹穿過水面的地方。</summary>
    private void FindSplashes()
    {
        _splashes.Clear();
        // 整張在水裡就沒有水面可以穿過，進出氣泡柱不算
        if (_map.Sunken) return;
        var chest = new Vector2(0, -PlayerMotion.Height / 2);
        for (int i = 0; i < _now.Players.Length; i++)
            if (!Swapped(i, _prev.Players[i].Pos, _now.Players[i].Pos)) Check(V(_prev.Players[i].Pos) + chest, V(_now.Players[i].Pos) + chest, 12);
        foreach (DecoyView d in _now.Decoys)
            if (_decoyPrev.TryGetValue(d.Id, out DecoyView old) && !Swapped(d.OwnerId, old.Pos, d.Pos)) Check(V(old.Pos) + chest, V(d.Pos) + chest, 12);
        foreach (BombView b in _now.Bombs)
            if (_bombPrev.TryGetValue(b.Id, out Vector2 was)) Check(was, V(b.Pos), 5);

        void Check(Vector2 from, Vector2 to, int drops)
        {
            // 走密道時兩端可能一乾一濕，那不算穿過水面
            if (InWater(from) == InWater(to) || Mathf.Abs(to.X - from.X) > ArenaMap.Teleport) return;
            Vector2 wet = InWater(to) ? to : from;
            int row = ArenaMap.ToTile(wet.Y);
            while (_map.WaterAt(ArenaMap.ToTile(wet.X), row - 1)) row--;
            var surface = new Vector2(to.X, row * ArenaMap.TileSize + 2);
            _splashes.Add(surface);
            _fx.Splash(surface, drops);
            _ripples.Stir(new(surface.X, surface.Y), drops / 3f);
        }
    }

    /// <summary>在水裡或水邊炸開，水面噴起水柱，浪往兩邊傳。</summary>
    private void Churn(GameEvent blast)
    {
        if (_map.Sunken || _ripples.Blast(blast.Pos) is not { } hit) return;
        float force = hit.Force * ((Trick)blast.Amount == Trick.Big ? 1.4f : 1);
        _ripples.Stir(hit.Surface, 12 * force, force);
        if (Whole || V(blast.Pos).DistanceTo(_camera.Position) < 420) _fx.Spout(V(hit.Surface), force);
    }

    /// <summary>整張在水底時，氣泡柱裡也算。</summary>
    private bool InWater(Vector2 p) => _map.Sunken || _map.WaterAt(ArenaMap.ToTile(p.X), ArenaMap.ToTile(p.Y));

    private static int Second(int ticks) => (ticks + MatchConfig.TickRate - 1) / MatchConfig.TickRate;

    public void Render(float alpha, float delta)
    {
        _alpha = Mathf.Min(alpha, 1); // 截圖停格時會積欠好幾個 tick，不可外插
        _time += delta;
        _hurt = Mathf.Max(0, _hurt - delta * 2.2f);
        _fx.Update(delta);
        _ripples.Update(delta);
        // 估計值會隨線路抖動，慢慢跟上，水柱才不會忽前忽後
        _lead = Mathf.Lerp(_lead, Lead(), Math.Min(1, delta * 2));
        _clouds.Tick = _geysers.Tick = _prev.Tick + (_now.Tick - _prev.Tick) * _alpha + _lead;
        Vector2 target = Couch ? Between() : Whole ? Crowd() : Aim(PlayerPos(_localId));
        // 穿過密道時鏡頭直接切過去，不要橫掃整張圖；多人同機時分身一散，範圍也會突然變，要慢慢移
        _camera.Position = !Couch && _camera.Position.DistanceTo(target) > ArenaMap.Teleport ? target : _camera.Position.Lerp(target, 1 - Mathf.Exp(-9 * delta));
        _away = ShakeOn ? Mathf.MoveToward(_away, Whole ? 1 : 0, delta * 3) : Whole ? 1 : 0;
        Survey(target);
        ClearThumbs(delta);
        if (Couch) Embrace(delta);
        // 鏡頭的新位置要到這一格結束才生效；先更新，背景才不會用上一格的位置去鋪，在場地邊緣露出黑邊
        _camera.ForceUpdateScroll();
        _camera.Offset = new Vector2(GD.Randf() - .5f, GD.Randf() - .5f) * (ShakeOn ? _fx.Shake : 0);
        _backdrop.Follow(_camera.GetScreenCenterPosition(), GetViewportRect().Size / Zoom, Zoom != CloseUp);
        float dusk = _backdrop.Fade(_now.TicksLeft);
        if (Moody) _audio!.Dusk = dusk;
        Vector2 view = GetViewportRect().Size / Zoom, corner = _camera.GetScreenCenterPosition() - view / 2;
        // 左上的狀態、中間的時鐘、右上的氣運榜，尺寸與 Hud 相同
        // 字比名字長，拉得更遠才放大，免得一塊大牌子擋住場面
        // 鏡頭在門檻附近來回時不要一直換大小
        _hint.Large = Couch && Zoom < (_hint.Large ? 1.55f : 1.45f);
        _hint.Clear(Couch ? Us.SelectMany(Bodies) : [PlayerPos(_localId)],
            // 夜裡看不見的人不算，否則字一淡就知道有人躲著
            _now.Players.Where(p => !Mine(p.Id) && !Night.Hides(p.Pos)).Select(p => PlayerPos(p.Id)).Concat(_now.Decoys.Where(d => !d.Known && !Night.Hides(d.Pos)).Select(DecoyPos)), delta);
        _hint.Avoid([new(corner, 180, 70), new(corner + new Vector2(view.X / 2 - 30, 0), 60, 52),
            new(corner + new Vector2(view.X - BoardMargin, 0), BoardMargin, BoardHeight)]);
        _night?.Shine(_now.Phase == MatchPhase.Playing, Lights(), delta);
        QueueRedraw();
    }

    /// <summary>夜裡哪些地方是亮的。看得到人的地方才照這麼大，不然會以為那裡沒有人。</summary>
    private IEnumerable<(Vector2 At, float Radius)> Lights()
    {
        PlayerView me = _now.Players[_localId];
        foreach (PlayerView p in _now.Players)
        {
            if (Night.Hides(p.Pos)) continue;
            bool ours = Mine(p.Id) || me.Team != Teams.None && p.Team == me.Team;
            if (ours || p.Stunned || p.Id == _leader) yield return (PlayerPos(p.Id) - new Vector2(0, 12), ours ? Sight : 40);
        }
        foreach (DecoyView d in _now.Decoys) if (d.OwnerId == _leader && !d.Known && !Night.Hides(d.Pos)) yield return (DecoyPos(d) - new Vector2(0, 12), 40);
        foreach (BombView b in _now.Bombs) yield return (BombPos(b), Night.FuseLight);
        foreach (ZoneView z in _now.Zones) yield return (V(z.Pos), 48);
        foreach (OrbView o in _now.Orbs) yield return ((_orbPrev.TryGetValue(o.Id, out Vector2 was) ? Between(was, V(o.Pos)) : V(o.Pos)) - new Vector2(0, 4), o.Value >= 5 ? 20 : 14);
        foreach (BagView b in _now.Bags) yield return ((_bagPrev.TryGetValue(b.Id, out Vector2 was) ? Between(was, V(b.Pos)) : V(b.Pos)) - new Vector2(0, 4), 28);
        if (_now.PendingNatural is { } soon) yield return (V(soon), 28);
    }

    /// <summary>用手指操作時，讓鏡頭能往兩邊牆外多移一點：人走到角落時，方向盤與按鈕才不會蓋住自己。</summary>
    private void ClearThumbs(float delta)
    {
        // 方向盤右緣與放爆竹鈕左緣離畫面邊緣的距離，換算成場地的像素，見 TouchPad
        const float Stick = 120, Pads = 165;
        _thumbs = Mathf.MoveToward(_thumbs, Playing && !Whole && PlayerInput.UsingTouch ? 1 : 0, delta * 2);
        if (Staged) return;
        var (left, right) = Handheld.SafeSides(GetViewport());
        // 玩家自己搬過操作鈕時，多讓或少讓一點
        var (stick, pads) = TouchPad.Reach;
        var grown = TouchPad.Grown;
        (stick, pads) = (Stick * grown.Stick + stick / CloseUp, Pads * grown.Pads + pads / CloseUp);
        var (west, east) = TouchPad.Lefty ? (pads, stick) : (stick, pads);
        _camera.LimitLeft = -(int)(_thumbs * (west + left / CloseUp));
        _camera.LimitRight = (int)(_map.PixelWidth + Mathf.Lerp(BoardMargin, Math.Max(BoardMargin, east + right / CloseUp), _thumbs));
    }

    private float _thumbs;

    /// <summary>裝不下整張場地時對準大家的中間，但正在看的人一定留在畫面裡。</summary>
    private Vector2 Crowd()
    {
        Vector2 me = Aim(PlayerPos(_localId));
        var all = new Rect2(me, default);
        foreach (PlayerView p in _now.Players) if (!Night.Hides(p.Pos)) all = all.Expand(Aim(PlayerPos(p.Id)));
        // 離畫面邊緣留一點距離，上下多讓開時鐘與底下那行字
        Vector2 room = (GetViewportRect().Size / Zoom / 2 - new Vector2(50, 80)).Max(Vector2.Zero);
        return all.GetCenter().Clamp(me - room, me + room);
    }

    /// <summary>倒數時先看全場長什麼樣、大家站在哪，再拉近到自己身上，開打前一刻就定位。怕暈而關掉畫面震動的人直接看自己。</summary>
    private void Survey(Vector2 target)
    {
        const int From = 2 * MatchConfig.TickRate, Until = MatchConfig.TickRate / 2;
        float near = 1;
        if (_now.Phase == MatchPhase.Countdown && !Staged && ShakeOn) near = Mathf.SmoothStep(0, 1, Mathf.Clamp((From - _now.CountdownLeft + _alpha) / (From - Until), 0, 1));
        // 全場裝不下時（很高的場地）鏡頭仍跟著人，所以拉遠時不動它的位置
        bool follow = _away > 0;
        if (follow) near = 1 - Mathf.SmoothStep(0, 1, _away);
        if (Couch && _away == 1 || near == 1 && Zoom == CloseUp) return;
        Vector2 screen = GetViewportRect().Size, whole = new(_map.PixelWidth + Board, _map.PixelHeight);
        float wide = screen.X / whole.X, tall = (screen.Y - (Couch ? CouchTop + CouchBottom : 0)) / whole.Y;
        // 多人同機時整張都要放得下，大家離再遠也都在畫面裡
        Zoom = near == 1 ? CloseUp : Mathf.Lerp(Mathf.Min(CloseUp, Couch ? Mathf.Min(wide, tall) : Mathf.Max(wide, tall)), CloseUp, near);
        _camera.Zoom = Vector2.One * Zoom;
        if (!follow) _camera.Position = (whole / 2).Lerp(target, near);
    }

    /// <summary>場上只有自己人時沒有氣運榜，不必替它留位置。</summary>
    private int Board => Couch && _now.Players.Length == Crew ? 0 : BoardMargin;

    /// <summary>多人同機時鏡頭要顧到的範圍。單挑時分身也算，只跟著本尊的話，看畫面往哪邊移就知道誰是真的。</summary>
    private Rect2 Together() => Us.SelectMany(Bodies).Aggregate(new Rect2(PlayerPos(_localId), default), (area, at) => area.Expand(at));

    /// <summary>多人同機時鏡頭對準大家中間，再讓開上方的牌子與底下的說明。</summary>
    private Vector2 Between() => Together().GetCenter() + new Vector2(0, -20 - (CouchTop - CouchBottom) / 2f / Zoom);

    /// <summary>多人同機時的倍率：靠在一起就拉近，離得再遠也都在畫面裡。怕暈而關掉畫面震動的人一直看全場。</summary>
    private void Embrace(float delta)
    {
        if (_away < 1) return;
        // 離每個人多遠的地方也要看得到，夠看見飛過來的爆竹
        const float Side = 130, Above = 80, Step = .25f;
        Vector2 screen = GetViewportRect().Size, room = screen - new Vector2(0, CouchTop + CouchBottom);
        var whole = new Vector2(_map.PixelWidth + Board, _map.PixelHeight);
        bool started = _now.Phase != MatchPhase.Countdown;
        float all = Mathf.Min(CloseUp, Mathf.Min(room.X / whole.X, room.Y / whole.Y)), fit = all;
        if (started && ShakeOn)
        {
            Vector2 apart = Together().Size + new Vector2(Side, Above) * 2;
            fit = Mathf.Clamp(Mathf.Min(room.X / apart.X, room.Y / apart.Y), all, CloseUp);
        }
        // 一段一段拉近，差得夠多才動，走兩步時畫面不會一直縮放
        if (fit < _embrace || !started) _embrace = fit;
        else if (fit >= _embrace + Step || fit == CloseUp) _embrace = fit;
        Zoom = Zoom < all || !ShakeOn ? all : Mathf.Lerp(Zoom, _embrace, 1 - Mathf.Exp(-(_embrace < Zoom ? 6 : 2) * delta));
        _camera.Zoom = Vector2.One * Zoom;
        // 最遠時整張場地放在上方牌子與底下說明之間，窄的場地左右置中；拉近時也不超出這個範圍
        Vector2 view = screen / all;
        float spare = view.Y - _map.PixelHeight - (CouchTop + CouchBottom) / all;
        _camera.LimitLeft = -(int)((view.X - whole.X) / 2);
        _camera.LimitTop = -(int)(CouchTop / all + spare / 2);
        (_camera.LimitRight, _camera.LimitBottom) = (_camera.LimitLeft + (int)Mathf.Ceil(view.X), _camera.LimitTop + (int)Mathf.Ceil(view.Y));
    }

    private float _embrace;

    /// <summary>自己（從頭上的名字到腳）在畫面上占的範圍，讓介面避開。</summary>
    public Rect2 LocalOnScreen => new(ToScreen(PlayerPos(_localId)) - new Vector2(40, 100), new(80, 110));

    /// <summary>場上的人、分身與爆竹在畫面上的範圍；介面蓋住他們時要變淡。漏掉分身的話，牌子沒變淡就看得出是假的。</summary>
    public IReadOnlyList<Rect2> OnScreen() =>
        [.. _now.Players.Select(p => PlayerPos(p.Id)).Concat(_now.Decoys.Select(DecoyPos)).Select(at => new Rect2(ToScreen(at) - new Vector2(16, 56), new(32, 56))),
            .. _now.Bombs.Select(b => new Rect2(ToScreen(BombPos(b)) - new Vector2(12, 12), new(24, 24)))];

    private Vector2 ToScreen(Vector2 at) => (at - _camera.GetScreenCenterPosition()) * Zoom + GetViewportRect().Size / 2;

    /// <summary>被炸飛、還沒落地的聚寶盆上一步往下掉了多少；沒在飛就是 null。</summary>
    private float? _bowlFall;

    private Vector2 PlayerPos(int id) => Swapped(id, _prev.Players[id].Pos, _now.Players[id].Pos) ? V(_now.Players[id].Pos) : Between(V(_prev.Players[id].Pos), V(_now.Players[id].Pos));

    /// <summary>看起來是這個人的所有身體。多人同機單挑時共用一個畫面，只在本尊身上畫東西會被對方看出真假。</summary>
    private IEnumerable<Vector2> Bodies(int id) => _now.Decoys.Where(d => d.OwnerId == id && !d.Known).Select(DecoyPos).Prepend(PlayerPos(id));

    /// <summary>掉在 <paramref name="at"/> 的東西被誰撿走：分身也會替本尊撿，看哪一個身體比較近。</summary>
    private Vector2 Taker(int owner, Vector2 at)
    {
        Vector2 best = PlayerPos(owner);
        foreach (DecoyView d in _now.Decoys)
            if (d.OwnerId == owner && !Night.Hides(d.Pos) && DecoyPos(d) is var pos && pos.DistanceTo(at) < best.DistanceTo(at)) best = pos;
        return best;
    }

    private Vector2 DecoyPos(DecoyView d) => _decoyPrev.TryGetValue(d.Id, out DecoyView was) && !Swapped(d.OwnerId, was.Pos, d.Pos) ? Between(V(was.Pos), V(d.Pos)) : V(d.Pos);

    /// <summary>分身照本尊的樣子畫，只有位置與動作是它自己的。</summary>
    /// <summary>本尊與對手分不出真假的分身，休息動作要一起算。</summary>
    private IEnumerable<int> Together(int owner) => _now.Decoys.Any(d => d.OwnerId == owner && !d.Known) ? [owner, .. _now.Decoys.Where(d => d.OwnerId == owner && !d.Known).Select(KeyOf)] : [];

    private PlayerView Mimic(DecoyView d) => _now.Players[d.OwnerId] with { Pos = d.Pos, Vel = d.Vel, Facing = d.Facing, OnGround = d.OnGround, Stunned = false, Slowed = d.Slowed };

    private Vector2 Between(Vector2 from, Vector2 to) => from.DistanceTo(to) > ArenaMap.Teleport ? to : from.Lerp(to, _alpha);

    public override void _Draw()
    {
        foreach (ZoneView z in _now.Zones) Effects.DrawZone(this, z, _time, _murky);
        if (_now.PendingNatural is { } soon) Effects.DrawOmen(this, V(soon), _time);
        // 爆炸與碎屑畫在氣運、爆竹、角色底下，混戰時才看得到人
        _fx.DrawBelow(this);
        bool tactical = !Staged && !Watching;
        foreach (TrapView t in _now.Traps) Effects.DrawTrap(this, t, Palette.Players[t.OwnerId], _time);
        // 倒更會回到哪裡，只有自己需要知道；看示範的人也看得到
        foreach (var (id, trail) in _trails)
            if (trail.Count > 0 && Mine(id) && !Watching && Watch == null && trail[0].Pos.DistanceTo(_now.Players[id].Pos) >= Professions.RewindLeast)
                Effects.DrawEcho(this, trail[0], Palette.Players[id], SkillReady(id), _time);
        bool live = tactical && _now.Phase == MatchPhase.Playing;
        foreach (BombView b in _now.Bombs)
        {
            bool danger = live && (Couch ? Us.Any(id => Dangerous(b, id)) : Dangerous(b, _localId));
            Effects.DrawReach(this, BombPos(b), b, _time, _murky, Friendly(b), danger);
        }
        foreach (OrbView o in _now.Orbs)
        {
            if (o.Life < 90 && o.Life % 8 < 3) continue;
            Vector2 at = V(o.Pos);
            if (_orbPrev.TryGetValue(o.Id, out Vector2 p)) at = Between(p, at);
            Art.DrawItem(this, o.Value >= 5 ? Art.Item.Ingot : Art.Item.Coin, at + new Vector2(0, -4));
        }
        if (BowlAt() is { } bowl && _now.Bowl is { HolderId: < 0 })
        {
            Effects.DrawBeam(this, bowl, _time);
            Art.DrawBowl(this, bowl + new Vector2(0, BowlState.Radius));
        }
        foreach (BagView b in _now.Bags)
        {
            if (b.Life < 90 && b.Life % 8 < 3) continue;
            Vector2 at = _bagPrev.TryGetValue(b.Id, out Vector2 p) ? Between(p, V(b.Pos)) : V(b.Pos);
            Effects.DrawBeam(this, at, _time);
            // 輕輕上下浮動，和靜止的氣運分得開
            Art.DrawTrick(this, Trick.None, at + new Vector2(0, -3 + Mathf.Sin(_time * 5 + b.Id) * 1.5f), null, Palette.Paper);
        }
        _alerts.Clear();
        foreach (BombView b in _now.Bombs)
        {
            Vector2 pos = BombPos(b);
            bool mine = tactical && Mine(b.OwnerId);
            bool detonateReady = live && mine && _now.Players[b.OwnerId].Profession == Profession.TalismanAdept && SkillReady(b.OwnerId);
            bool danger = live && (Couch ? Us.Any(id => Dangerous(b, id)) : Dangerous(b, _localId));
            Effects.DrawBomb(this, pos, b, Heading(b), _time, mine, detonateReady, _murky);
            if (danger) _alerts.Add((pos, detonateReady));
        }
        if (_leader >= 0 && !Night.Hides(_now.Players[_leader].Pos)) Effects.DrawAura(this, PlayerPos(_leader), _time);
        // 畫在所有人後面，再擠也不會擋住角色；分身也有，才看不出真假
        foreach (PlayerView p in _now.Players) if (!Night.Hides(p.Pos) && PalOf(p.Id) is > 0 and var pal) _pals.Draw(this, p.Id, pal, p, PlayerPos(p.Id), _time, 1);
        foreach (DecoyView d in _now.Decoys) if (!Night.Hides(d.Pos) && PalOf(d.OwnerId) is > 0 and var pal) _pals.Draw(this, KeyOf(d), pal, Mimic(d), DecoyPos(d), _time, d.Known ? .5f : 1);
        // 消失的分身不必再記著站了多久
        foreach (int gone in _still.Keys.Where(k => k < 0 && !_now.Decoys.Any(d => KeyOf(d) == k)).ToArray()) _still.Remove(gone);
        foreach (DecoyView d in _now.Decoys)
        {
            if (Night.Hides(d.Pos)) continue;
            if (d.OwnerId == _leader && !d.Known) Effects.DrawAura(this, DecoyPos(d), _time);
            DrawBody(Mimic(d), DecoyPos(d), KeyOf(d), d.Known);
            if (d.Known && Mine(d.OwnerId)) Effects.DrawDecoyLife(this, DecoyPos(d), (float)d.TicksLeft / Professions.DecoyTicks);
        }
        foreach (PlayerView p in _now.Players) if (p.Id != _localId && !Night.Hides(p.Pos)) DrawPlayer(p);
        DrawPlayer(_now.Players[_localId]);
        // 捧在身前，和背在身後的特殊爆竹分得開
        if (_now.Bowl is { HolderId: >= 0 and var holder }) Art.DrawBowl(this, PlayerPos(holder) + new Vector2(_now.Players[holder].Facing * 9, -3));
        foreach (int id in Us.Skip(1))
            if (Cooldown(id) is > 0 and var wait) foreach (Vector2 at in Bodies(id)) Effects.DrawCooldown(this, at, 1 - (float)wait / _now.Players[id].Profession.Info().CooldownTicks);
        _fx.DrawGrabs(this, Taker);
        if (Couch)
        {
            foreach (int id in Us)
                if (!Broke(_now.Players[id]))
                    foreach (Vector2 at in Bodies(id)) Effects.DrawReady(this, at, _now.Players[id].Profession, _time - _ready[id]);
        }
        else if (!Broke(_now.Players[_localId]))
        {
            foreach (Vector2 at in Bodies(_localId)) Effects.DrawReady(this, at, _now.Players[_localId].Profession, _time - _ready[_localId]);
        }
        Effects.DrawFound(this, PlayerPos(_localId), _time - _slipped);
        DrawNames();
        // 爆竹多半就在自己腳邊，畫在人物與名字上面才看得到
        foreach ((Vector2 at, bool shifted) in _alerts) Effects.DrawDanger(this, at, _time, shifted);
        _fx.DrawAbove(this, _font);
        Vector2 view = GetViewportRect().Size / Zoom;
        var frame = new Rect2(_camera.GetScreenCenterPosition() - view / 2, view);
        _bubbles.Draw(this, _font, frame, _time);
        foreach (Pointer pointer in _pointers) pointer.Hide();
        if (Staged) return;
        DrawPointers();
        if (_hurt <= 0) return;
        // 自己被炸時畫面邊緣閃紅
        for (int i = 0; i < 6; i++) DrawRect(frame.Grow(-i * 4 - 2), new Color(Palette.Cinnabar, _hurt * (.5f - i * .08f)), false, 4);
    }

    /// <summary>聚寶盆在哪裡；抱著時跟著那個人走。</summary>
    private Vector2? BowlAt() => _now.Bowl is not { } bowl ? null
        : bowl.HolderId >= 0 ? PlayerPos(bowl.HolderId) - new Vector2(0, 12)
        : _prev.Bowl is { HolderId: < 0 } was ? Between(V(was.Pos), V(bowl.Pos)) : V(bowl.Pos);

    private Vector2 BombPos(BombView b) => _bombPrev.TryGetValue(b.Id, out Vector2 p) ? Between(p, V(b.Pos)) : V(b.Pos);

    /// <summary>飛行方向；剛出現那一格還沒有前一個位置，就用放的人面向的方向。</summary>
    private Vector2 Heading(BombView b)
    {
        Vector2 move = _bombPrev.TryGetValue(b.Id, out Vector2 p) ? V(b.Pos) - p : Vector2.Zero;
        if (move.Length() < 1) return new(_now.Players[b.OwnerId].Facing, 0);
        return Mathf.Abs(move.X) > Mathf.Abs(move.Y) ? new(Mathf.Sign(move.X), 0) : new(0, Mathf.Sign(move.Y));
    }

    /// <summary>時辰到時的贏家：第一名（含並列），分隊時是贏的那一隊。平手時兩隊都不算。</summary>
    private bool Won(PlayerView p) =>
        _now.Teamed ? _now.TeamLuck(p.Team) > _now.TeamLuck(Teams.Other(p.Team)) : p.Luck == _now.Players.Max(o => o.Luck);

    /// <summary>
    /// 時辰到時，沒贏的人轉向最近的贏家作揖。對局停在最後一格，正在跑、被炸暈或翻滾的人會一直停在那個樣子，
    /// 作揖與勝利動作都輪不到，所以先當作站定了。
    /// </summary>
    private PlayerView Bowing(PlayerView p)
    {
        if (_now.Phase != MatchPhase.Finished || Staged) return p;
        p = p with { Vel = default, Stunned = false, Rolling = false };
        if (Won(p)) return p;
        float[] winners = [.. _now.Players.Where(Won).Select(o => V(o.Pos).X - V(p.Pos).X).OrderBy(Mathf.Abs)];
        return winners.Length == 0 || winners[0] == 0 ? p : p with { Facing = (sbyte)Mathf.Sign(winners[0]) };
    }

    private void DrawPlayer(PlayerView p)
    {
        p = Bowing(p);
        Vector2 feet = PlayerPos(p.Id);
        DrawBody(p, feet, p.Id, false);
        if (p.Id == _localId && _now.SkillCooldown > 0) foreach (Vector2 at in Bodies(p.Id)) Effects.DrawCooldown(this, at, 1 - (float)_now.SkillCooldown / p.Profession.Info().CooldownTicks);
    }

    /// <param name="key">起跳落地的伸縮用哪一個編號，見 <see cref="KeyOf"/>；負的是分身。</param>
    /// <param name="faint">自己與隊友的分身畫淡一點，一眼看得出是假的。對手的不行，要和本尊一模一樣。</param>
    private void DrawBody(PlayerView p, Vector2 feet, int key, bool faint)
    {
        Color color = Palette.Players[p.Id];
        if (faint) color.A = .5f;
        // 剛被炸到時整個人閃白，混戰裡才看得出炸中了誰；之後才接無敵的閃爍
        bool struck = key >= 0 && _struck.TryGetValue(p.Id, out float hit) && _time - hit < .13f;
        // 閃亮而不是閃到透明，剛站起來的人才找得到自己；腳下的色圈一直都在
        // 一秒亮四次、只亮三成五：太快太亮對光敏感的人不好，也會看成又被炸中
        bool blink = !struck && p.Protected && (int)(_time * 8) % 2 == 0;
        // 腳下色圈對應氣運榜顏色，同造型的玩家也分得出來
        Effects.DrawFoot(this, feet, color);
        // 背在身後，看得出誰手上有特殊爆竹
        if (p.Trick != Trick.None) Art.DrawTrick(this, p.Trick, feet + new Vector2(-p.Facing * 11, -15), null, Palette.Paper);
        (Art.Pose pose, float since) = _poses.GetValueOrDefault(p.Id);
        // 出手的一定是本尊，那一刻誰都看得出來
        if (key < 0 && pose == Art.Pose.Throw) pose = Art.Pose.Auto;
        if (!_still.TryGetValue(key, out var stand) || stand.Feet != feet || p.Stunned || pose != Art.Pose.Auto && _time - since < .1f) _still[key] = stand = (feet, _time);
        // 對手看得到的分身和本尊一起開始休息，誰先伸懶腰就露餡了
        float rested = faint ? stand.Since : Together(p.Id).Aggregate(stand.Since, (late, k) => _still.TryGetValue(k, out var other) ? Mathf.Max(late, other.Since) : late);
        // 剛被炸到的那一下左右抖動
        Vector2 body = struck ? feet + new Vector2((int)(_time * 60) % 2 == 0 ? 2 : -2, 0) : feet;
        DrawSetTransform(body.Round(), 0, Stretch(key));
        Art.DrawPlayer(this, p, Vector2.Zero, _time, struck ? new Color(4, 4, 4) : blink ? new Color(1.35f, 1.35f, 1.35f) : faint ? new Color(.75f, .85f, 1.1f, .5f) : Colors.White, pose, p.Rolling ? _fx.RollTime(p.Id) : _time - since, color, feet.X, _time - rested, InWater(feet - new Vector2(0, PlayerMotion.Height / 2)));
        DrawSetTransform(Vector2.Zero);

        if (p.Slowed) Effects.DrawSlow(this, feet, _time);
        if (p.Warded) Effects.DrawWard(this, feet + new Vector2(0, -12), _time);

        // 僵直時頭上轉星星，讓人看得出現在炸不到也動不了
        if (p.Stunned) Effects.DrawStars(this, feet + new Vector2(0, -28), _time);
    }

    /// <summary>名字畫在所有角色之上。自己的先占位，擠在一起時其他人依高低往上疊，不互相蓋住。</summary>
    /// <summary>時鐘、狀態牌與氣運榜在畫面上的範圍。底牌變淡時，疊在後面的名字也要淡，兩邊的字才分得開。</summary>
    public IReadOnlyList<Rect2> Plates { private get; set; } = [];
    private const float BehindPlate = .25f;

    /// <summary>有一半以上在牌子後面。</summary>
    private bool Behind(Rect2 box)
    {
        var on = new Rect2(ToScreen(box.Position), ToScreen(box.End) - ToScreen(box.Position));
        return Plates.Any(p => p.Intersection(on).Area > on.Area / 2);
    }

    private void DrawNames()
    {
        if (_now.Phase == MatchPhase.Countdown) _introduced = _time + 4;
        _names.Clear();
        // 對手的分身也有名字；自己與隊友的已經畫淡，不寫才不會擠
        IEnumerable<(PlayerView P, Vector2 Feet, bool Decoy)> all = _now.Players.Select(p => (p, PlayerPos(p.Id), false))
            .Concat(_now.Decoys.Where(d => !d.Known).Select(d => (Mimic(d), DecoyPos(d), true)));
        foreach (PlayerView p in _now.Players) if (Night.Hides(p.Pos)) _bubbles.Forget(p.Id);
        foreach (var (p, feet, decoy) in all.Where(b => !Night.Hides(b.P.Pos)).OrderByDescending(b => Mine(b.P.Id)).ThenByDescending(b => b.P.Pos.Y).ThenBy(b => b.P.Id))
        {
            string name = Signed is { } own && own.Id == p.Id ? own.Name : p.Away ? $"{p.Name}・離線" : p.Name;
            Color ink = p.Away ? Palette.InkSoft : Palette.Players[p.Id].Darkened(.3f);
            // 多人同機的鏡頭常常拉得很遠，自己是哪一個要一眼看到
            int font = Couch && Zoom < Afar && Mine(p.Id) ? NameSize * 2 : NameSize;
            Vector2 size = _font.GetStringSize(name, HorizontalAlignment.Left, -1, font);
            string title = _time < _introduced && !Staged ? TitleOf(p.Id) : "";
            float wide = _font.GetStringSize(title, HorizontalAlignment.Left, -1, font).X, above = title == "" ? 0 : font;
            // 榜首連同皇冠、自己連同箭頭一起占位
            float crown = (p.Id == _leader ? 16 : Mine(p.Id) ? 9 : 0) + above;
            size.X = Mathf.Max(size.X, wide);
            float inset = Mathf.Round((size.X - _font.GetStringSize(name, HorizontalAlignment.Left, -1, font).X) / 2);
            // 鏡頭到不了場地左緣以外，貼著左牆的人名字往內移才不會被切掉
            bool foe = p.Id == _grudge && (_grudgeUntil - _time > 2 || _time % .3f < .2f);
            // 隊友炸不到自己，混戰時要一眼分得出來；觀戰的人沒有自己的隊
            bool mate = !foe && !Watching && !Staged && !Mine(p.Id) && p.Team != Teams.None && (Split || p.Team == _now.Players[_localId].Team);
            // 「仇」「友」字印排在名字左邊，一起占位
            int stamp = foe || mate ? 16 : 0;
            // 戴著的稱號整局掛在名字前面；分身也要掛，否則看得出是假的
            int? badge = Staged ? null : Flourish.Of(TitleOf(p.Id));
            int pin = badge == null ? 0 : Flourish.Size + 2;
            var box = new Rect2(Mathf.Max(2, Mathf.Round(feet.X - (size.X + pin) / 2) - stamp), Mathf.Round(feet.Y - 33) - font - crown, size.X + stamp + pin, font + crown);
            float home = box.Position.X;
            bool nudged = false;
            for (int i = 0; i < _names.Count; i++)
            {
                if (!box.Intersects(_names[i])) continue;
                // 只差一點就往旁邊挪，名字才留在本人頭上；挪了還碰到別人就回原位往上疊
                float right = _names[i].End.X + 3 - home, left = _names[i].Position.X - 3 - box.Size.X - home;
                float nudge = right < -left ? right : left;
                bool aside = !nudged && Mathf.Abs(nudge) <= NameNudge && home + nudge >= 2;
                nudged = true;
                box.Position = aside ? new(home + nudge, box.Position.Y) : new(home, _names[i].Position.Y - box.Size.Y - 1);
                i = -1; // 移動後可能碰到別人，重新比對
            }
            _names.Add(box);
            if (!decoy) _bubbles.Avoid(p.Id, box);
            Vector2 at = new(box.Position.X + stamp + pin + inset, box.End.Y - 1);
            float seen = Behind(box) ? BehindPlate : 1;
            Color Ghost(Color c) => new(c, c.A * seen);
            if (title != "")
            {
                Vector2 over = new(box.Position.X + stamp + Mathf.Round((size.X + pin - wide) / 2), at.Y - above);
                DrawStringOutline(_font, over, title, HorizontalAlignment.Left, -1, font, 4, Ghost(Palette.Ink));
                DrawString(_font, over, title, HorizontalAlignment.Left, -1, font, Ghost(Palette.Gold));
            }
            DrawStringOutline(_font, at, name, HorizontalAlignment.Left, -1, font, 4, Ghost(Palette.Paper));
            DrawString(_font, at, name, HorizontalAlignment.Left, -1, font, Ghost(ink));
            if (badge is { } frame) Flourish.Draw(this, frame, new(at.X - 1 - pin / 2f, at.Y - 4), seen);
            if (stamp > 0)
            {
                at.X -= pin;
                DrawRect(new Rect2(at.X - 16, at.Y - 11, 14, 14), Ghost(Palette.Ink));
                DrawRect(new Rect2(at.X - 15, at.Y - 10, 12, 12), Ghost(foe ? Palette.Cinnabar : Split ? Palette.Team(p.Team) : Palette.Gold));
                DrawString(_font, new(at.X - 15, at.Y), foe ? "仇" : Split ? Teams.Names[p.Team][..1] : "友", HorizontalAlignment.Left, -1, font, Ghost(foe || Split ? Palette.Paper : Palette.Ink));
            }
            // 名字往旁邊挪了，箭頭與皇冠也跟著挪，才不會落在別人的名字上
            float mark = feet.X + box.Position.X - home;
            // 名字用氣運榜的顏色；自己另有箭頭，當上榜首時換成皇冠
            if (Mine(p.Id) && p.Id != _leader && !Showcase) Effects.DrawMarker(this, new(mark, at.Y - font - 1 - above), Palette.Players[p.Id]);
            // 榜首標記：告訴所有人現在炸誰最值得
            if (p.Id == _leader && decoy) Effects.DrawCrown(this, new Vector2(mark, at.Y - font - 6 - above + Mathf.Sin(_time * 4) * 2).Round());
            else if (p.Id == _leader) DrawCrown(new(mark, at.Y - font - 6 - above + Mathf.Sin(_time * 4) * 2));
        }
    }

    /// <summary>換人當榜首時，皇冠從原本那人頭上劃一道弧飛過來。</summary>
    private void DrawCrown(Vector2 at)
    {
        // 同一台電腦多人玩時快照裡是本尊的位置，皇冠飛過去等於指出誰是真的；有分身時兩個都直接戴上
        bool still = Couch && Bodies(_leader).Count() > 1;
        float t = (_time - _crowned) / CrownFlight;
        if (t < 1 && !still)
        {
            // 原本那人可能在很遠的地方，太遠就從半路出現
            Vector2 from = at + (_crownFrom - at).LimitLength(260);
            Vector2 Along(float k) => from.Lerp(at, k * k * (3 - 2 * k)) + new Vector2(0, -36 * Mathf.Sin(k * Mathf.Pi));
            for (int i = 4; i > 0; i--)
                if (t - i * .05f is > 0 and var k) DrawRect(new((Along(k) - Vector2.One).Round(), new(3, 3)), new Color(Palette.Gold, 1 - i * .2f));
            at = Along(t);
        }
        else
        {
            if (!_landed && !still) _fx.Crowned(at);
            (_landed, _crownFrom) = (true, at);
        }
        Effects.DrawCrown(this, at.Round());
    }

    /// <summary>並列第一時沒有榜首。</summary>
    private void FindLeader()
    {
        List<RankEntry> ranking = _now.Ranking();
        // 並列不算，只有自己一個人（看示範）也不算
        int leader = ranking.Count == 1 || ranking[1].Rank == 1 ? -1 : ranking[0].PlayerId;
        _tookLead = _lostLead = false;
        if (leader == _leader) return;
        if (leader >= 0 && leader != _lastLeader)
        {
            // 前一位榜首還有看不穿的分身時，皇冠從本尊身上飛走就看得出哪個是真的；改成像第一次那樣從上面落下
            bool hidden = _lastLeader >= 0 && (_now.Decoys.Any(d => d.OwnerId == _lastLeader && !d.Known) || _prev.Decoys.Any(d => d.OwnerId == _lastLeader && !d.Known));
            if (_lastLeader < 0 || hidden) _crownFrom = V(_now.Players[leader].Pos) + new Vector2(0, -120);
            bool friend = _now.Teamed && _now.Players[leader].Team == _now.Players[_localId].Team;
            _lostLead = !Watching && !Staged && _lastLeader == _localId && !friend && _now.Phase == MatchPhase.Playing && _time - _crowned > ReignWorthMissing;
            (_crowned, _landed) = (_time, false);
            // 開局大家差不多時換得很快，不必每次都喊
            // 觀戰的人沒有自己，誰登上榜首都值得說
            if ((Watching || Mine(leader)) && _now.Phase == MatchPhase.Playing && _time > _cheerAfter && _now.Players[leader].Luck >= LeadWorthCheering)
                (_tookLead, _cheerAfter) = (true, _time + CheerEvery);
            _lastLeader = leader;
        }
        _leader = leader;
    }

    /// <summary>畫面外的榜首、對手、自然氣運與福袋，在畫面邊緣指出方向。只用快照裡本來就有的資訊。</summary>
    private void DrawPointers()
    {
        _badges.Clear();
        if (_now.Phase != MatchPhase.Playing) return;
        Vector2 size = GetViewportRect().Size / Zoom;
        var view = new Rect2(_camera.GetScreenCenterPosition() - size / 2, size);
        if (_leader >= 0 && _leader != _localId && !Night.Hides(_now.Players[_leader].Pos)) Point(view, PlayerPos(_leader) + new Vector2(0, -12), 0, (c, at) => Effects.DrawCrown(c, at));
        Vector2 me = PlayerPos(_localId);
        if (BowlAt() is { } bowl && _now.Bowl?.HolderId != _localId) Point(view, bowl, 4, (c, at) => Art.DrawBowl(c, at + new Vector2(0, 10)));
        // 人少時對手常常全在畫面外，指出最近的一個；榜首已經有皇冠指著
        PlayerView self = _now.Players[_localId];
        PlayerView[] foes = [.. _now.Players.Where(p => !Night.Hides(p.Pos) && p.Id != _localId && (self.Team == Teams.None || p.Team != self.Team))];
        if (foes.Length > 0 && !foes.Any(p => view.HasPoint(PlayerPos(p.Id))))
        {
            PlayerView foe = foes.MinBy(p => PlayerPos(p.Id).DistanceSquaredTo(me));
            if (foe.Id != _leader) Point(view, PlayerPos(foe.Id) + new Vector2(0, -12), 1, (c, at) => Art.DrawHead(c, foe.Profession, foe.Id, at));
        }
        Vector2[] natural = _now.PendingNatural is { } soon ? [V(soon)] : [.. _now.Orbs.Where(o => o.Natural).Select(o => V(o.Pos))];
        if (natural.Length > 0 && !natural.Any(view.HasPoint))
            Point(view, natural.MinBy(at => at.DistanceSquaredTo(me)), 2, (c, at) => Art.DrawItem(c, Art.Item.Ingot, at));
        // 手上已經有一個就不能再撿，不必指
        if (_now.Bags.Length > 0 && _now.Players[_localId].Trick == Trick.None && !_now.Bags.Any(b => view.HasPoint(V(b.Pos))))
            Point(view, _now.Bags.Select(b => V(b.Pos)).MinBy(at => at.DistanceSquaredTo(me)), 3, (c, at) => Art.DrawTrick(c, Trick.None, at));
    }

    /// <summary>這一格已經畫了哪些指標，兩個之間至少隔多遠。</summary>
    private readonly List<Vector2> _badges = [];
    private const float BadgeRoom = 36;

    private void Point(Rect2 view, Vector2 target, int which, Action<CanvasItem, Vector2> icon)
    {
        if (view.HasPoint(target)) return;
        // 讓開上方的時鐘、右側的氣運榜與下方的操作說明
        float y = Mathf.Clamp(target.Y, view.Position.Y + 96, view.End.Y - 40);
        float right = y < view.Position.Y + BoardHeight ? Board + 26 : 26;
        Vector2 at = new Vector2(Mathf.Clamp(target.X, view.Position.X + 26, view.End.X - right), y).Round();
        // 同一個方向有好幾個時沿著畫面邊緣排開，不疊在一起；往畫面中間讓才不會排出去
        bool side = target.X < view.Position.X || target.X > view.End.X;
        Vector2 step = side ? new(0, at.Y < view.GetCenter().Y ? 1 : -1) : new(at.X < view.GetCenter().X ? 1 : -1, 0);
        while (_badges.Any(b => b.DistanceTo(at) < BadgeRoom)) at += step;
        _badges.Add(at);
        Vector2 dir = (target - at).Normalized();
        // 底下有人、分身或爆竹時變淡，才看得到
        var area = new Rect2(at - new Vector2(18, 18), new(36, 36));
        bool covers = _now.Players.Select(p => PlayerPos(p.Id)).Concat(_now.Decoys.Select(DecoyPos)).Any(feet => area.Intersects(new(feet - new Vector2(8, 28), new(16, 28))))
            || _now.Bombs.Any(b => area.HasPoint(BombPos(b)));
        _pointers[which].Show(at, dir, icon, covers);
    }

    private readonly Pointer[] _pointers = [new(), new(), new(), new(), new()];

    /// <summary>畫面邊緣的一個指標。各自一個節點，才能整個變淡。</summary>
    private sealed partial class Pointer : Node2D
    {
        private const float SeeThrough = .4f, FadePerSecond = 5;
        private Vector2 _dir;
        private Action<CanvasItem, Vector2>? _icon;

        public Pointer() => (ZIndex, Visible) = (2, false);

        public void Show(Vector2 at, Vector2 dir, Action<CanvasItem, Vector2> icon, bool covers)
        {
            (Position, _dir, _icon, Visible) = (at, dir, icon, true);
            Modulate = new(Colors.White, Mathf.MoveToward(Modulate.A, covers ? SeeThrough : 1, FadePerSecond * (float)GetProcessDeltaTime()));
            QueueRedraw();
        }

        public override void _Draw()
        {
            if (_icon is null) return;
            Effects.DrawBadge(this, Vector2.Zero);
            Effects.DrawArrow(this, _dir * 15, _dir);
            _icon(this, Vector2.Zero);
        }
    }

    private static Vector2 V(Vec2 v) => new(v.X, v.Y);
}

