using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>
/// 觸控時疊在對局上的操作鈕：左下圓盤走動，右下跳、放、拋、技（慣用左手時對調），上方是選單、喊話與聊天。
/// 按下時觸發的是和鍵盤同一組動作，其他地方不必知道玩家用什麼操作。
/// </summary>
/// <param name="watching">觀戰時只有換人看與遠近。</param>
/// <param name="online">連線才能聊天。</param>
/// <param name="bare">練習示範用：只留左右操作鈕，不畫上方的選單、喊話與聊天鈕。</param>
/// <param name="walkOnly">大廳的等待室：右下只有跳，不能放爆竹也不能用技能。</param>
public partial class TouchPad(Profession profession, bool watching, bool online, bool bare = false, bool walkOnly = false) : Control
{
    /// <summary>玩家選的大小：圓鈕多大，以及離角落多遠。大的那組剛好不碰到氣運榜。</summary>
    private static readonly (string Name, float Size, float Spread)[] Sizes = [("小", .85f, .9f), ("中", 1, 1), ("大", 1.2f, 1.12f)];
    public const int DefaultSize = 1;
    private static int _size = DefaultSize;
    public static int SizeIndex { get => _size; set => _size = Math.Clamp(value, 0, Sizes.Length - 1); }
    public static string SizeName => Sizes[_size].Name;
    /// <summary>圓鈕是原本的幾倍大。</summary>
    public static float Scaled => Sizes[_size].Size;
    private static float Spread => Sizes[_size].Spread;
    /// <summary>慣用左手：圓盤換到右下，跳與放爆竹等換到左下。</summary>
    public static bool Lefty { get; set; }
    /// <summary>玩家把圓盤與四顆鈕各拖離原位多遠，依 <see cref="Movable"/> 的順序；記的是慣用右手的樣子。</summary>
    public static Vector2[] Moves { get; private set; } = new Vector2[5];
    public const string Stick = "stick", Jump = "lf_jump", Bomb = "lf_bomb", Throw = "lf_throw", Skill = "lf_skill";
    private static readonly string[] Movable = [Stick, Jump, Bomb, Throw, Skill];
    /// <summary>這個操作要按哪一顆；走動與往下都是圓盤。</summary>
    public static string PadOf(Buttons what) => what switch { Buttons.Jump => Jump, Buttons.Bomb => Bomb, Buttons.Skill => Skill, PlayerInput.Throw => Throw, _ => Stick };
    /// <summary>設定檔可能被改壞，數目或數字不對就當作沒搬過。</summary>
    public static void Place(Vector2[] moves) => Moves = moves.Length == Movable.Length && moves.All(m => m.IsFinite()) ? moves : new Vector2[Movable.Length];
    private static Vector2 Moved(string what) => Moves[Array.IndexOf(Movable, what)];
    /// <summary>圓盤與圓鈕比原位多往畫面中間伸多少，鏡頭要跟著多讓；拖得再裡面也只讓到這麼多，免得場外露出一大片。</summary>
    public static (float Stick, float Pads) Reach
    {
        get
        {
            return (Mathf.Clamp(Moved(Stick).X, -120, 120), Mathf.Clamp(Inner(true) - Inner(false), -120, 120));
        }
    }
    private static float Inner(bool moved) => Thumbs.Max(p => Wide(p) - p.Offset.X * Spread - (moved ? Moved(p.Action).X : 0));

    /// <summary>圓盤右緣與圓鈕左緣離畫面邊緣多遠，是「中」的幾倍。位置與大小各自縮放，兩個要一起算。</summary>
    public static (float Stick, float Pads) Grown => ((172 * Spread + 92 * Scaled) / (172 + 92), Inner(false) / Thumbs.Max(p => p.Radius - p.Offset.X));
    public static void NextSize() => _size = (_size + 1) % Sizes.Length;

    /// <summary>圓盤與推桿的半徑，以及推超過多少才算數。</summary>
    private static float Disc => 92 * Scaled;
    private static float Knob => 42 * Scaled;
    private const float Dead = 16;
    /// <summary>往下推多深才算往下，跟著圓盤大小，各種大小推到一樣的比例。</summary>
    private static float DropDead => 40 * Scaled;
    /// <summary>手指常按偏，圓鈕外圍這個倍數內也算。</summary>
    private const float Slack = 1.35f;
    /// <summary>左半邊這個高度以下，手指放哪裡圓盤就出現在哪裡；慣用左手時是右半邊。</summary>
    private const float StickTop = 340, StickSide = .45f;
    private const float PopTop = 108, PopWide = 150, PopTall = 56, PopGap = 10;
    private const string Left = "lf_left", Right = "lf_right", Down = "lf_down";

    private enum Mark { None, Menu, Shout, Chat, Prev, Next, Whole }

    /// <param name="Corner">0 是左邊、.5 是中間、1 是右邊；<paramref name="Offset"/> 從那裡算起，y 為負時從底邊算起。</param>
    private sealed record Pad(string Action, string Label, float Corner, Vector2 Offset, float Radius, Mark Mark = Mark.None);

    private static Pad[] Thumbs =>
    [
        new(Jump, PlayerInput.TouchName(Buttons.Jump), 1, new(-112, -112), 76),
        new(Bomb, PlayerInput.TouchName(Buttons.Bomb), 1, new(-282, -88), 64),
        new(Throw, PlayerInput.TouchName(PlayerInput.Throw), 1, new(-262, -238), 54),
        new(Skill, PlayerInput.TouchName(Buttons.Skill), 1, new(-98, -282), 58),
    ];

    private readonly Pad[] _pads =
    [
        .. watching
            ? (Pad[])[new(Left, "", 0, new(110, -110), 62, Mark.Prev), new(Right, "", 0, new(260, -110), 62, Mark.Next), new(Jump, "", 1, new(-110, -110), 62, Mark.Whole)]
            : walkOnly ? [.. Thumbs.Where(p => p.Action == Jump)] : Thumbs,
        .. bare ? (Pad[])[] :
        [
            new("", "", .5f, new(120, 46), 32, Mark.Menu),
            .. watching ? (Pad[])[] : [new("", "", .5f, new(194, 46), 32, Mark.Shout)],
            .. online ? (Pad[])[new("", "", .5f, new(watching ? 194 : 268, 46), 32, Mark.Chat)] : [],
        ],
    ];

    /// <summary>正按著鈕的手指。</summary>
    private readonly Dictionary<int, Pad?> _fingers = [];
    private readonly HashSet<string> _held = [];
    private int? _stick;
    private Vector2 _disc, _knob;
    private bool _shouting, _typing;
    private Trick _trick;
    private float _cooling;
    private bool _standing = true;
    /// <summary>圓盤那邊與圓鈕那邊各自的濃淡。</summary>
    private readonly float[] _fade = [1, 1];
    /// <summary>上次畫的時候的樣子。</summary>
    private (float, float, int, bool, Vector2, Vector2, bool, Trick, int, Vector2, int, bool, string, string?) _look;
    /// <summary>冷卻那一圈分成幾段。</summary>
    private const int RingParts = 40;
    private Rect2 _me;
    private IReadOnlyList<Rect2> _others = [];
    private readonly AtlasTexture _skill = Ui.SkillTexture(profession), _firecracker = Art.Icon(Art.Item.Firecracker), _special = Art.Icon(Trick.None);

    public event Action? MenuRequested, ChatRequested;

    /// <summary>教學正在教的圓盤或圓鈕，外面一閃一閃地圈起來；沒有就是 null。</summary>
    public string? Pointed { get; set; }
    /// <summary>現在這一格要不要畫出圈。</summary>
    private string? _lit;

    /// <summary>正在搬操作鈕：拖動時移動鈕，不送出動作。</summary>
    public bool Arranging { get; init; }
    /// <summary>放好一顆之後。</summary>
    public event Action? Arranged;
    private string? _grabbed;
    private int _grabber;
    private Vector2 _from, _touched;

    public TouchPad() : this(Profession.Commoner, false, false) { }

    private bool Active => IsVisibleInTree() && !PlayerInput.Typing;
    private Vector2 Home => Settle(Stick, new(172 * Spread, Size.Y - 160 * Spread), Disc);
    /// <summary>慣用左手時左右對調；觀戰只有換人看與遠近，箭頭的方向不能反。</summary>
    private bool Flipped => Lefty && !watching;
    private float Mirror(float x) => Flipped ? Size.X - x : x;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        if (!watching && !Arranging) Handheld.KeepEdges(true);
    }

    /// <summary>畫面上的操作鈕；按著鈕的手指不能再被挪去按旁邊的按鈕，見 <see cref="TapHelp"/>。</summary>
    private static readonly List<TouchPad> Live = [];
    public override void _EnterTree() => Live.Add(this);

    /// <summary>這根手指正按著哪個操作鈕或圓盤，或正在搬操作鈕。</summary>
    public static bool Holding(int finger) => Live.Any(p => p._stick == finger || p._fingers.ContainsKey(finger) || p._grabbed != null && p._grabber == finger);

    public override void _ExitTree()
    {
        Live.Remove(this);
        if (!watching && !Arranging) Handheld.KeepEdges(false);
        ReleaseAll();
        _stolen = false;
    }

    /// <summary>
    /// 手指從螢幕邊緣推圓盤或按鈕，被系統當成「滑一下返回」拿走了。那是在操作，不是要暫停；
    /// 從沒有操作鈕的地方滑才算返回。一次只擋一下，問過就忘。
    /// </summary>
    public static bool TakeStolen()
    {
        // 只算剛剛被拿走的：系統拿走手勢時馬上就會送返回，過了一陣子才按的返回是另一回事
        bool was = _stolen && Time.GetTicksMsec() - _stolenAt < StolenMs;
        _stolen = false;
        return was;
    }

    private static bool _stolen;
    private static ulong _stolenAt;
    private const ulong StolenMs = 1000;

    /// <summary>每個 tick 呼叫：手上的特殊爆竹、技能還剩幾成冷卻，以及人是不是站著。</summary>
    public void Refresh(Trick trick, float cooling, bool standing) => (_trick, _cooling, _standing) = (trick, cooling, standing);

    /// <summary>木匠的技能看姿勢決定做什麼，先寫出來免得按錯；判斷和 <see cref="WorkSite.Plan"/> 一樣。</summary>
    private string Craft => profession != Profession.Carpenter ? "" : !_standing ? "台" : _held.Contains(Down) ? "拆" : "牆";

    /// <summary>自己、其他人與爆竹在畫面上的位置；被按鈕蓋住時把按鈕變淡。</summary>
    public void MakeRoom(Rect2 me, IReadOnlyList<Rect2> others) => (_me, _others) = (me, others);

    /// <summary>上方的選單、喊話與聊天不跟著變大小，那裡沒有多的位置。</summary>
    private Vector2 At(Pad p)
    {
        if (p.Action == "") return new(Size.X * p.Corner + p.Offset.X, p.Offset.Y);
        Vector2 at = new(Size.X * p.Corner + p.Offset.X * Spread, Size.Y + p.Offset.Y * Spread);
        return watching ? at : Settle(p.Action, at, Wide(p));
    }

    /// <summary>原位加上玩家搬的距離。圓盤與圓鈕各留在自己那半邊，也不蓋住最上面的狀態與選單；換了大小或螢幕後一樣算得回畫面裡。</summary>
    private Vector2 Settle(string what, Vector2 at, float radius)
    {
        bool stick = what == Stick;
        Vector2 min = new((stick ? 0 : Size.X / 2) + radius, Ceiling + radius), max = new((stick ? Size.X * StickSide : Size.X) - radius, Size.Y - radius);
        at = (at + Moved(what)).Clamp(min, max.Max(min));
        return new(Mirror(at.X), at.Y);
    }

    /// <summary>搬操作鈕時最高只能到這裡。</summary>
    private const float Ceiling = 170;
    private static float Wide(Pad p) => p.Action == "" ? p.Radius : p.Radius * Scaled;

    private Pad? Hit(Vector2 at)
    {
        Pad near = _pads.MinBy(p => At(p).DistanceTo(at) / Wide(p))!;
        return At(near).DistanceTo(at) <= Wide(near) * Slack ? near : null;
    }

    private Rect2 Pop(int i)
    {
        float wide = Shouts.Slots * (PopWide + PopGap) - PopGap;
        return new((Size.X - wide) / 2 + i * (PopWide + PopGap), PopTop, PopWide, PopTall);
    }

    public override void _Input(InputEvent e) => Feed(e);

    /// <summary>對局裝在另一個畫面框裡時收不到觸控，要由外面轉交。</summary>
    public void Feed(InputEvent e)
    {
        if (e is InputEventScreenTouch { Pressed: true }) _stolen = false;
        if (!Active) return;
        if (Arranging) { Arrange(e); return; }
        switch (e)
        {
            case InputEventScreenTouch { Pressed: true } t: Press(t.Index, t.Position - GlobalPosition); break;
            case InputEventScreenTouch t:
                if (t.Canceled && !watching && (t.Index == _stick || _fingers.ContainsKey(t.Index))) (_stolen, _stolenAt) = (true, Time.GetTicksMsec());
                Lift(t.Index);
                break;
            case InputEventScreenDrag d: Slide(d.Index, d.Position - GlobalPosition); break;
            default: return;
        }
        Send();
    }

    private void Arrange(InputEvent e)
    {
        switch (e)
        {
            case InputEventScreenTouch { Pressed: true } t when _grabbed == null:
                Vector2 at = t.Position - GlobalPosition;
                _grabbed = Hit(at)?.Action ?? (Home.DistanceTo(at) <= Disc ? Stick : null);
                if (_grabbed != null) (_grabber, _from, _touched) = (t.Index, Moved(_grabbed), at);
                break;
            case InputEventScreenDrag d when _grabbed != null && d.Index == _grabber:
                Vector2 way = d.Position - GlobalPosition - _touched;
                Moves[Array.IndexOf(Movable, _grabbed)] = _from + (Flipped ? way * new Vector2(-1, 1) : way);
                break;
            case InputEventScreenTouch { Pressed: false } t when _grabbed != null && t.Index == _grabber:
                Drop(_grabbed);
                _grabbed = null;
                Arranged?.Invoke();
                break;
            default: return;
        }
        QueueRedraw();
    }

    /// <summary>放手：記住實際停下的位置，不記拖出界的部分；疊在別顆上就回到原來的地方。</summary>
    private void Drop(string what)
    {
        int i = Array.IndexOf(Movable, what);
        Pad? pad = _pads.FirstOrDefault(p => p.Action == what);
        Vector2 Now() => pad == null ? Home : At(pad);
        if (pad != null && _pads.Any(p => p != pad && p.Action != "" && At(p).DistanceTo(At(pad)) < (Wide(p) + Wide(pad)) * .95f)) { Moves[i] = _from; return; }
        Vector2 stopped = Now(), wanted = Moves[i];
        Moves[i] = default;
        // 原位一定在畫面裡，兩者相減就是真正搬了多遠
        Vector2 way = stopped - Now();
        Moves[i] = wanted == default ? default : Flipped ? way * new Vector2(-1, 1) : way;
    }

    private void Press(int finger, Vector2 at)
    {
        if (_shouting)
        {
            _shouting = false;
            int line = Enumerable.Range(0, Shouts.Slots).FirstOrDefault(i => Pop(i).Grow(PopGap / 2).HasPoint(at), -1);
            if (line >= 0)
            {
                // 按下與放開在同一格，下一格的 IsActionJustPressed 仍讀得到
                Input.ActionPress(PlayerInput.ShoutAction(line));
                Input.ActionRelease(PlayerInput.ShoutAction(line));
                return;
            }
        }
        Pad? pad = Hit(at);
        switch (pad?.Mark)
        {
            case Mark.Menu: MenuRequested?.Invoke(); return;
            case Mark.Chat: ChatRequested?.Invoke(); return;
            case Mark.Shout: _shouting = true; return;
        }
        if (pad != null) _fingers[finger] = pad;
        else if (!watching && _stick == null && Mirror(at.X) < Size.X * StickSide && at.Y > Mathf.Min(StickTop, Home.Y - Disc))
        {
            _stick = finger;
            // 在原本的圓盤裡就不移動它，按左緣可以馬上往左走
            _disc = Home.DistanceTo(at) <= Disc ? Home : at;
            _knob = at;
        }
    }

    private void Slide(int finger, Vector2 at)
    {
        if (finger == _stick)
        {
            _knob = at;
            // 推過頭時圓盤跟著走，往回推一點就能立刻轉向
            if (_disc.DistanceTo(at) > Disc) _disc = at + (_disc - at).LimitLength(Disc);
        }
        // 不放開就能從一顆滑到另一顆
        else if (_fingers.ContainsKey(finger)) _fingers[finger] = Hit(at) is { Action: not "" } pad ? pad : null;
    }

    private void Lift(int finger)
    {
        if (finger == _stick) _stick = null;
        _fingers.Remove(finger);
    }

    /// <summary>把手指現在的位置換成按著哪些動作，和上次不同的才送出。</summary>
    private void Send()
    {
        HashSet<string> now = [.. _fingers.Values.Where(p => p != null).Select(p => p!.Action)];
        if (_stick != null)
        {
            Vector2 push = _knob - _disc;
            if (push.X < -Dead) now.Add(Left);
            if (push.X > Dead) now.Add(Right);
            if (push.Y > DropDead && push.Y > Mathf.Abs(push.X) * .8f) now.Add(Down);
        }
        foreach (string action in now.Except(_held).ToArray()) { Input.ActionPress(action); _held.Add(action); }
        foreach (string action in _held.Except(now).ToArray()) { Input.ActionRelease(action); _held.Remove(action); }
    }

    /// <summary>開選單、切到別的程式或離開時放開全部，免得角色自己一直走。</summary>
    public void ReleaseAll()
    {
        _fingers.Clear();
        (_stick, _shouting) = (null, false);
        Send();
        // 搬到一半被打斷（關掉選單、切出去），就當作在這裡放手：檢查有沒有疊到別顆、存起來，之後也拿得起別顆
        if (_grabbed is not { } held) return;
        _grabbed = null;
        Drop(held);
        Arranged?.Invoke();
        QueueRedraw();
    }

    public override void _Notification(int what)
    {
        if (what == NotificationApplicationPaused || what == NotificationApplicationFocusOut) ReleaseAll();
    }

    public override void _Process(double delta)
    {
        // 打字時不畫，也要重畫一次才會消失
        if (PlayerInput.Typing != _typing) { _typing = !_typing; QueueRedraw(); }
        if (!Active) { if (_held.Count > 0 || _fingers.Count > 0 || _stick != null) ReleaseAll(); return; }
        var me = new Rect2(_me.Position - GlobalPosition, _me.Size);
        Rect2[] all = [me, .. _others.Select(r => new Rect2(r.Position - GlobalPosition, r.Size))];
        bool Hides(Vector2 at, float radius) => !watching && all.Any(r => r.Grow(radius * .7f).HasPoint(at));
        bool[] hiding = [Hides(Home, Disc), _pads.Any(p => p.Action != "" && Hides(At(p), Wide(p)))];
        for (int i = 0; i < 2; i++) _fade[i] = Mathf.MoveToward(_fade[i], hiding[i] ? .45f : 1, (float)delta * 4);
        // 圓與弧每次重畫都要在顯示卡上重建，手機上很花時間，看起來有變才重畫
        int held = 0;
        foreach (string action in _held) held += action.GetHashCode();
        _lit = Time.GetTicksMsec() % 900 < 600 ? Pointed : null;
        var look = (_fade[0], _fade[1], held, _stick != null, _disc, _knob, _shouting, _trick, Mathf.CeilToInt(_cooling * RingParts), Size, _size, Lefty, Craft, _lit);
        if (look == _look) return;
        _look = look;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (PlayerInput.Typing) return;
        if (!watching)
        {
            Vector2 disc = _stick != null ? _disc : Home, push = _stick != null ? (_knob - _disc).LimitLength(Disc - Knob / 2) : Vector2.Zero;
            Round(disc, Disc, _grabbed == Stick, .3f, _fade[0]);
            foreach (var (action, angle) in (ReadOnlySpan<(string, float)>)[(Left, Mathf.Pi), (Right, 0), (Down, Mathf.Pi / 2)])
                Arrow(disc + Vector2.FromAngle(angle) * (Disc - 18), angle, 12, new Color(_held.Contains(action) ? Palette.Gold : Palette.Paper, .8f * _fade[0]));
            Round(disc + push, Knob, _stick != null, .5f, _fade[0]);
        }
        foreach (Pad p in _pads) Paint(p);
        // 被人擋住而變淡時也照樣亮著
        if (_lit != null && !watching)
        {
            var (at, radius) = _pads.FirstOrDefault(p => p.Action == _lit) is { } pad ? (At(pad), Wide(pad)) : (_stick != null ? _disc : Home, Disc);
            DrawArc(at, radius + 7, 0, Mathf.Tau, 48, Palette.Ink, 12);
            DrawArc(at, radius + 7, 0, Mathf.Tau, 48, Palette.Gold, 6);
        }
        if (!_shouting) return;
        for (int i = 0; i < Shouts.Slots; i++)
        {
            Rect2 r = Pop(i);
            DrawRect(r, new Color(Palette.Ink, .85f));
            DrawRect(r.Grow(-3), Palette.Gold, false, 2);
            Word(r.GetCenter(), Shouts.Lines[PlayerInput.Phrases[i]], 24, Palette.Paper);
        }
    }

    private void Paint(Pad p)
    {
        Vector2 at = At(p);
        bool down = p.Action != "" && _held.Contains(p.Action) || p.Mark == Mark.Shout && _shouting || _grabbed != null && _grabbed == p.Action;
        // 上方的選單與喊話不會擋到人
        float fade = p.Action == "" ? 1 : _fade[(int)p.Corner];
        Round(at, Wide(p), down, .45f, fade);
        var ink = new Color(Palette.Paper, fade);
        switch (p)
        {
            case { Mark: Mark.Menu }:
                foreach (int x in (int[])[-10, 4]) DrawRect(new(at + new Vector2(x, -12), new(7, 24)), ink);
                break;
            case { Mark: Mark.Shout }: Word(at, "喊", 36, ink); break;
            case { Mark: Mark.Chat }: Word(at, "聊", 36, ink); break;
            case { Mark: Mark.Prev }: Arrow(at, Mathf.Pi, 24, ink); break;
            case { Mark: Mark.Next }: Arrow(at, 0, 24, ink); break;
            case { Mark: Mark.Whole }: Word(at, "遠近", 36, ink); break;
            case { Action: Jump }: Word(at, p.Label, 60, ink); break;
            case { Action: "lf_skill" }:
                Picture(_skill, at + new Vector2(0, -10), 48, _cooling > 0 ? new Color(.5f, .48f, .5f, fade) : new Color(1, 1, 1, fade));
                // 外圈順時針補滿就能再用
                DrawArc(at, Wide(p) - 5, -Mathf.Pi / 2, -Mathf.Pi / 2 + Mathf.Tau * (1 - _cooling), RingParts, new Color(Palette.Jade, fade), 6);
                // 小號的鈕放不下空格，字也要離外圈遠一點
                bool tight = Scaled < 1;
                Word(at + new Vector2(0, tight ? 22 : 28), Craft == "" ? p.Label : $"{p.Label}{(tight ? "" : " ")}{Craft}", 24, ink);
                break;
            default:
                AtlasTexture icon = _firecracker;
                if (_trick != Trick.None) (icon, _special.Region) = (_special, Art.Icon(_trick).Region);
                Picture(icon, at + new Vector2(0, -12), 48, new Color(1, 1, 1, fade));
                Word(at + new Vector2(0, Mathf.Max(p.Radius, Wide(p)) * .5f), p.Label, 24, ink);
                if (p.Action == "lf_throw") Arrow(at + new Vector2(26, -26), -Mathf.Pi / 4, 10, ink);
                break;
        }
    }

    private void Round(Vector2 at, float radius, bool down, float strength, float fade)
    {
        DrawCircle(at, radius, new Color(down ? Palette.Cinnabar : Palette.Ink, (down ? .7f : strength) * fade));
        DrawArc(at, radius - 2, 0, Mathf.Tau, 48, new Color(Palette.Paper, .75f * fade), 4);
    }

    private void Arrow(Vector2 at, float angle, float size, Color color)
    {
        Vector2 ahead = Vector2.FromAngle(angle) * size, side = ahead.Orthogonal();
        DrawColoredPolygon([at + ahead * .6f, at - ahead * .5f + side, at - ahead * .5f - side], color);
    }

    private void Picture(AtlasTexture icon, Vector2 at, float size, Color tint) =>
        DrawTextureRect(icon, new(at - Vector2.One * size / 2, Vector2.One * size), false, tint);

    private void Word(Vector2 at, string text, int size, Color color)
    {
        Font font = GetThemeDefaultFont();
        Vector2 wide = font.GetStringSize(text, HorizontalAlignment.Left, -1, size);
        Vector2 from = (at + new Vector2(-wide.X / 2, (font.GetAscent(size) - font.GetDescent(size)) / 2)).Round();
        DrawStringOutline(font, from, text, HorizontalAlignment.Left, -1, size, 8, new Color(Palette.Ink, color.A * .8f));
        DrawString(font, from, text, HorizontalAlignment.Left, -1, size, color);
    }
}
