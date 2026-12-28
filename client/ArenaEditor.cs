using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>自訂場地：用滑鼠、鍵盤或手把擺平台與機關，另一邊自動對稱。每畫一筆就檢查一次並存檔，沒有問題才能開打。</summary>
public partial class ArenaEditor(int slot) : Panel
{
    private const int Undos = 100;
    /// <summary>右欄的寬度與工具排幾欄。手機的畫面比較寬，工具排三欄，每顆就能高一點，手指才按得準。</summary>
    private int _sideWidth = 284, _columns = 2;
    private static readonly (char Tile, string Name, string Help)[] Tools =
    [
        ('=', "平台", "可以從下面跳上去，按下加跳躍會穿過"),
        ('#', "磚牆", "擋人也擋爆炸"),
        ('.', "擦掉", Handheld.Is ? "點一下擦一格，拖曳擦掉一塊" : "滑鼠右鍵、Delete、手把 X 也能擦"),
        ('P', "出生點", "放在地面或平台正上方，左右共八個"),
        ('L', "氣運", "氣運會掉在這裡，至少四個"),
        ('O', "大鼓", "踩上去彈得很高，兩格一面"),
        ('^', "上升氣流", "按住跳躍往上飛，至少七格高"),
        ('!', "間歇泉", "每八秒噴一次，把人和爆竹往上沖，至少七格高"),
        ('*', "雲台", "像平台，但每八秒會散開一陣子，上下兩層輪流"),
        ('|', "屏風", "擋爆炸不擋人，左右共八面"),
        ('@', "密道", "畫在最左或最右的牆上，通到對面"),
        ('>', "往右滾", "會動的地面，人和爆竹都被帶著走"),
        ('<', "往左滾", "會動的地面，人和爆竹都被帶著走"),
        ('}', "往右吹", "橫風，推著人和爆竹走"),
        ('{', "往左吹", "橫風，推著人和爆竹走"),
        ('~', "冰面", "站在上面煞不住"),
        ('w', "水", "走得慢，但跳得更高；拉出一片會避開平台"),
        (Stage.Hand, "搬移", "先框一塊，再從框裡拖到新位置"),
    ];

    private static readonly (int Width, int Height, string Name)[] Sizes = [(40, 24, "小"), (52, 26, "中"), (60, 34, "大")];

    private readonly Label _help = Ui.Text("", 24, Palette.InkSoft), _status = Ui.Text("", 24, Palette.Ink);
    private readonly List<string> _undo = [], _redo = [];
    private readonly Button[] _tools = new Button[Tools.Length];
    private int _tool;
    private const int MaxOthers = 9;
    private ArenaDraft _draft = null!;
    private Stage _stage = null!;
    private LineEdit _name = null!;
    private Button _play = null!, _back = null!, _again = null!, _look = null!, _size = null!, _trial = null!;
    /// <summary>每改一次加一，電腦試打的結果回來時才知道是不是舊的。</summary>
    private int _edition;

    /// <summary>試玩這張場地。</summary>
    public event Action<ArenaMap>? PlayRequested;
    public event Action? BackRequested;

    public ArenaEditor() : this(0) { }

    public static string NameOf(int slot) => $"自訂場地{"一二三四五六"[slot]}";

    public override void _Ready()
    {
        _draft = ArenaStore.Load(slot) ?? ArenaDraft.Blank(NameOf(slot));
        AddThemeStyleboxOverride("panel", Ui.Box(Palette.Paper, 0));
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        // 視窗比例不同時整組置中
        var center = new CenterContainer();
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(center);
        var page = new VBoxContainer();
        page.AddThemeConstantOverride("separation", 6);
        center.AddChild(page);

        _stage = new Stage { Tile = Tools[0].Tile };
        _stage.Painted += (from, to, tile) => Change(() => _draft.Paint(from.X, from.Y, to.X, to.Y, tile));
        _stage.Moved += (from, to, by) => Change(() => _draft.Move(from.X, from.Y, to.X, to.Y, by.X, by.Y));
        _stage.Entered += () => Say(PlayerInput.UsingPad
            ? "方向鍵移動，按住 A 拉出一塊，X 擦掉，LB／RB 換工具，Y 復原，按下右搖桿重做，B 回工具列"
            : "方向鍵移動，按住 Enter 拉出一塊，Delete 擦掉，PageUp／PageDown 換工具，Ctrl+Z 復原，Ctrl+Y 重做，Esc 回工具列");
        _stage.Sampled += tile => Choose(Array.FindIndex(Tools, t => t.Tile == tile));
        _stage.Left += () => _tools[_tool].GrabFocus();
        HBoxContainer top = Ui.Row(_stage, Side());
        top.AddThemeConstantOverride("separation", 10);
        page.AddChild(top);

        _status.CustomMinimumSize = new(0, 30);
        page.AddChild(_status);
        _play = Ui.Dress(Ui.Small("試玩", () => PlayRequested?.Invoke(_draft.Build())), Ui.Look.Main);
        page.AddChild(Ui.Row(
            Ui.Small("返回", () => BackRequested?.Invoke()),
            _back = Ui.Small("復原", Undo),
            _again = Ui.Small("重做", Redo),
            Ui.Small("換底稿", () =>
            {
                // 別台裝置畫的接在內建場地後面，選了連名字一起拿來；最多排滿四列
                ArenaDraft[] others = [.. Elsewhere.Arenas().Take(MaxOthers)];
                AddChild(new TemplatePicker("從哪一張開始改", TemplatePicker.Random, TemplatePicker.Random, i => i < 0 ? ArenaDraft.Blank("").Build() : Maps.All[i],
                    i => { if (i < Maps.All.Count) PickTemplate(i); else Replace(others[i - Maps.All.Count]); }) { Others = others });
            }),
            Ui.Small(Handheld.GiveLabel("複製代碼"), Copy),
            Ui.Small("貼上代碼", Paste),
            _trial = Ui.Small("電腦試打", Trial),
            _play));
        foreach (Control b in _play.GetParent().GetChildren().Cast<Control>()) b.CustomMinimumSize = new(142, 0);
        Pick(0);
        Refresh();
        _tools[0].GrabFocus();
        if (PlayerInput.UsingTouch) Say("點一下畫一格，拖曳拉出一塊；兩指張開放大，兩指一起移動看別處");
    }

    private VBoxContainer Side()
    {
        if (Handheld.Is && GetViewportRect().Size.X >= 1500) (_sideWidth, _columns) = (429, 3);
        var side = new VBoxContainer { CustomMinimumSize = new(_sideWidth, 0) };
        side.AddThemeConstantOverride("separation", 6);
        _name = Ui.Field(_draft.Name, ArenaDraft.MaxName, text => { _draft.Name = text; ArenaStore.Save(slot, _draft); });
        _name.PlaceholderText = "場地名稱";
        side.AddChild(_name);
        var grid = new GridContainer { Columns = _columns };
        grid.AddThemeConstantOverride("h_separation", 6);
        grid.AddThemeConstantOverride("v_separation", 4);
        var group = new ButtonGroup();
        for (int i = 0; i < Tools.Length; i++)
        {
            int tool = i;
            Button b = _tools[i] = Ui.Small(Tools[i].Name, () =>
            {
                Pick(tool);
                // 用鍵盤或手把選的，直接到場地上去畫；用滑鼠的自己會移過去
                if (Input.IsActionJustReleased("ui_accept") || Input.IsActionJustPressed("ui_accept")) _stage.GrabFocus();
            });
            b.CustomMinimumSize = new((_sideWidth - 6 * (_columns - 1)) / _columns, _columns > 2 ? 64 : 0);
            (b.ToggleMode, b.ButtonGroup, b.ButtonPressed) = (true, group, i == 0);
            foreach (string state in (string[])["pressed", "hover_pressed"]) b.AddThemeStyleboxOverride(state, Ui.Skin("main", 16, 6));
            foreach (string state in (string[])["normal", "hover"]) b.AddThemeStyleboxOverride(state, Ui.Skin(state == "normal" ? "quiet" : "quiet_hover", 16, 6));
            foreach (string state in (string[])["font_pressed_color", "font_hover_pressed_color"]) b.AddThemeColorOverride(state, Palette.Paper);
            grid.AddChild(b);
        }
        _size = Ui.Small("", () => Change(() =>
        {
            // 內建場地有各種大小，按一下換到下一個常用的
            int next = Array.FindIndex(Sizes, s => s.Width > _draft.Width);
            (int width, int height, _) = Sizes[Math.Max(0, next)];
            _draft = _draft.Resize(width, height);
            return true;
        }));
        const int small = 100;
        _size.CustomMinimumSize = new(small, 0);
        foreach (string state in (string[])["normal", "hover", "pressed"]) _size.AddThemeStyleboxOverride(state, Ui.Skin(state == "normal" ? "quiet" : $"quiet_{state}", 10, 8));
        side.AddChild(grid);
        _look = Ui.Small("", () => AddChild(new TemplatePicker("換成哪一張的樣子", 0, _draft.Look, Dressed, look => Change(() =>
        {
            if (_draft.Look == look) return false;
            _draft.Look = look;
            return true;
        })) { Extra = SkyButton() }));
        _look.CustomMinimumSize = new(_sideWidth - small - 6, 0);
        foreach (string state in (string[])["normal", "hover", "pressed"]) _look.AddThemeStyleboxOverride(state, Ui.Skin(state == "normal" ? "quiet" : $"quiet_{state}", 10, 8));
        HBoxContainer whole = Ui.Row(_look, _size);
        whole.AddThemeConstantOverride("separation", 6);
        side.AddChild(whole);
        // 說明長短不同，留好兩行
        (_help.AutowrapMode, _help.CustomMinimumSize) = (TextServer.AutowrapMode.Arbitrary, new(_sideWidth, 60));
        side.AddChild(_help);
        return side;
    }

    private void Pick(int tool)
    {
        _tool = tool;
        _stage.Tile = Tools[tool].Tile;
        _help.Text = Tools[tool].Help;
    }

    /// <summary>所有修改都走這裡：記下原狀、存檔、重畫。</summary>
    private void Change(Func<bool> edit)
    {
        string before = _draft.ToCode();
        if (!edit()) return;
        _undo.Add(before);
        if (_undo.Count > Undos) _undo.RemoveAt(0);
        _redo.Clear();
        Refresh();
        if (!ArenaStore.Save(slot, _draft)) Say("存檔失敗，請確認磁碟空間", true);
    }

    /// <summary>自己的場地換成另一張的外觀會是什麼樣子。</summary>
    private ArenaMap Dressed(int look)
    {
        ArenaDraft copy = ArenaDraft.FromCode(_draft.ToCode())!;
        copy.Look = look;
        return copy.Build();
    }

    /// <summary>每按一次換下一種這個外觀會有的天候。</summary>
    private Button SkyButton()
    {
        Weather[] skies = [Weather.Usual, .. Skies.Of(_draft.Build())];
        Button b = null!;
        string Text() => $"天候：{(_draft.Sky is { } sky ? Skies.NameOf(skies.Contains(sky) ? sky : Weather.Usual) : skies.Length == 1 ? "平常" : "每局不同")}";
        b = Ui.Button(Text(), () =>
        {
            Change(() =>
            {
                int next = _draft.Sky is { } sky ? Math.Max(0, Array.IndexOf(skies, sky)) + 1 : 0;
                _draft.Sky = next < skies.Length ? skies[next] : null;
                return true;
            });
            b.Text = Text();
        });
        (b.Disabled, b.CustomMinimumSize) = (skies.Length == 1, new(300, 0));
        return b;
    }

    private void Replace(ArenaDraft draft) => Change(() => { _draft = draft; return true; });

    private void PickTemplate(int map)
    {
        string name = _draft.Name;
        if (map == TemplatePicker.Random) { MakeRandom(name); return; }
        Replace(map < 0 ? ArenaDraft.Blank(name, _draft.Look) : ArenaDraft.From(map, name));
    }

    private async void MakeRandom(string name)
    {
        int edition = _edition;
        ulong seed = (ulong)Random.Shared.NextInt64();
        Say("正在排一張新的場地，要等幾秒……");
        ArenaDraft draft = await Task.Run(() => ArenaMaker.Make(name, seed));
        if (!IsInstanceValid(this) || !IsInsideTree() || edition != _edition) return;
        Replace(draft);
        Say("排好了，不喜歡就再換一次底稿");
    }

    private void Undo() => Step(_undo, _redo);

    private void Redo() => Step(_redo, _undo);

    /// <summary>從一疊拿回上一個樣子，現在的樣子放到另一疊。</summary>
    private void Step(List<string> from, List<string> to)
    {
        if (from.Count == 0) return;
        to.Add(_draft.ToCode());
        _draft = ArenaDraft.FromCode(from[^1])!;
        from.RemoveAt(from.Count - 1);
        Refresh();
        ArenaStore.Save(slot, _draft);
    }

    private void Copy()
    {
        Handheld.Give(_draft.ToCode());
        Say("已複製，貼給朋友，對方按「貼上代碼」就能玩");
    }

    private void Paste()
    {
        if (ArenaDraft.FromCode(DisplayServer.ClipboardGet()) is { } draft) Replace(draft);
        else Say("剪貼簿裡沒有場地代碼", true);
    }

    /// <summary>在背景讓四個電腦打幾場，告訴玩家熱不熱鬧、哪裡沒人去。</summary>
    private async void Trial()
    {
        int edition = _edition;
        ArenaMap map = _draft.Build();
        _trial.Disabled = true;
        Say("電腦試打中……");
        ArenaTrial result = await Task.Run(() => ArenaTrial.Run(map));
        // 等待時可能已經離開，或又改了場地
        if (!IsInstanceValid(this) || !IsInsideTree() || edition != _edition) return;
        _trial.Disabled = false;
        string rate = result.Hits < 2.2 ? "很冷清，場地可能太大或太高" : result.Hits < 3 ? "有點冷清" : result.Hits < 5 ? "很熱鬧" : "非常激烈，幾乎沒地方躲";
        _stage.Highlight(result.Empty, Palette.Gold);
        Say($"四人局每人每分鐘被炸 {result.Hits:F1} 次，{rate}{(result.Empty.Count > 0 ? "。標出來的平台沒什麼人去" : "")}");
    }

    private void Say(string text, bool bad = false) => (_status.Text, _status.LabelSettings.FontColor) = (text, bad ? Palette.Cinnabar : Palette.Ink);

    private void Refresh()
    {
        _edition++;
        List<ArenaCheck.Problem> problems = ArenaCheck.Run(_draft);
        _stage.Show(_draft);
        IReadOnlyList<(int X, int Y)> lone = problems.Count == 0 ? ArenaCheck.Unreached(_draft.Build()) : [];
        if (problems.Count > 0) _stage.Highlight(problems[0].Cells, Palette.Cinnabar);
        else _stage.Highlight(lone, Palette.Gold);
        if (lone.Count > 0) Say("可以開打，但標出來的平台沒有路上得去");
        else if (problems.Count == 0) Say("沒有問題，可以開打");
        else Say(problems.Count == 1 ? problems[0].Text : $"{problems[0].Text}（還有 {problems.Count - 1} 個問題）", true);
        _play.Disabled = _trial.Disabled = problems.Count > 0;
        _back.Disabled = _undo.Count == 0;
        _again.Disabled = _redo.Count == 0;
        _size.Text = $"{Sizes.Last(s => s.Width <= Math.Max(_draft.Width, Sizes[0].Width)).Name}型";
        // 指定了天候就寫出來，字數和「外觀：」差不多
        _look.Text = _draft.Sky != null && Skies.On(_draft.Build()) is var sky && sky != Weather.Usual ? $"{Maps.All[_draft.Look].Name}・{Skies.NameOf(sky)}" : $"外觀：{Maps.All[_draft.Look].Name}";
        if (_name.Text != _draft.Name && !_name.HasFocus()) _name.Text = _draft.Name;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (PlayerInput.IsBack(e)) BackRequested?.Invoke();
        else if (e is InputEventKey { Pressed: true } redo && redo.IsCommandOrControlPressed() && (redo.Keycode == Key.Y || redo.Keycode == Key.Z && redo.ShiftPressed)
            || e is InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.RightStick }) Redo();
        else if (e is InputEventKey { Pressed: true, Keycode: Key.Z } key && key.IsCommandOrControlPressed() || e is InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.Y }) Undo();
        else if (e is InputEventKey { Pressed: true, Keycode: Key.Pagedown } or InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.RightShoulder }) Turn(1);
        else if (e is InputEventKey { Pressed: true, Keycode: Key.Pageup } or InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.LeftShoulder }) Turn(-1);
        // 滑鼠畫過之後沒有東西在等按鍵，按方向鍵就接著用鍵盤畫
        else if (GetViewport().GuiGetFocusOwner() == null && Stage.Directions.Any(d => e.IsActionPressed(d.Action))) _stage.GrabFocus();
        else return;
        GetViewport().SetInputAsHandled();
    }

    /// <summary>不離開場地就換到前後一個工具。</summary>
    private void Turn(int by) => Choose((_tool + by + Tools.Length) % Tools.Length);

    private void Choose(int tool)
    {
        if (tool < 0) return;
        _tools[tool].ButtonPressed = true;
        if (!_stage.HasFocus()) _tools[tool].GrabFocus();
        Pick(tool);
    }

    /// <summary>實際大小的場地，和對局裡看到的一樣；按住拖曳畫出一塊。</summary>
    private partial class Stage : Control
    {
        private const int S = ArenaMap.TileSize;
        /// <summary>只露出場地本身，場外的牆與遠景裁掉。</summary>
        private readonly Control _frame = new() { ClipContents = true, MouseFilter = MouseFilterEnum.Ignore };
        private Node2D? _world;
        private Overlay _overlay = null!;
        private ArenaDraft? _draft;
        private IReadOnlyList<(int X, int Y)> _marked = [];
        private Color _markColor;
        private Vector2I? _from;
        private Vector2I _at = new(-1, -1);
        private bool _erasing;
        /// <summary>這一塊是用按鍵拉的，離開場地就作廢。</summary>
        private bool _keyed;
        private float _repeat;
        private const float MaxZoom = 4;
        private float _zoom = 1;
        /// <summary>放大後看的地方離正中央多遠。</summary>
        private Vector2 _shift;
        /// <summary>按在場地上的每根手指。</summary>
        private readonly Dictionary<int, Vector2> _fingers = [];
        /// <summary>這次用了兩指，到手指全部離開前都不畫。</summary>
        private bool _pinched;

        public static readonly (string Action, Vector2I Step)[] Directions =
            [("ui_left", new(-1, 0)), ("ui_right", new(1, 0)), ("ui_up", new(0, -1)), ("ui_down", new(0, 1))];

        /// <summary>輪到按鍵操作場地。</summary>
        public event Action? Entered;
        /// <summary>按了返回，不再操作場地。</summary>
        public event Action? Left;

        /// <summary>不是圖塊，是搬移工具。</summary>
        public const char Hand = 'M';
        private char _tile;
        public char Tile
        {
            get => _tile;
            set => (_tile, _held) = (value, null);
        }
        /// <summary>搬移工具框住的一塊。</summary>
        private (Vector2I From, Vector2I To)? _held;
        /// <summary>框好的一塊要搬多遠。</summary>
        public event Action<Vector2I, Vector2I, Vector2I>? Moved;
        public event Action<Vector2I, Vector2I, char>? Painted;
        /// <summary>滑鼠中鍵點了場地上的這種東西，想接著畫一樣的。</summary>
        public event Action<char>? Sampled;

        private Vector2 Drawn => new Vector2(_draft!.Width, _draft.Height) * S * _zoom;
        private Vector2 Origin => ((Size - Drawn) / 2 + _shift).Round();
        private char Brush => _erasing ? '.' : Tile;

        public override void _Ready()
        {
            (CustomMinimumSize, ClipContents) = (new(ArenaDraft.MaxWidth * S, ArenaDraft.MaxHeight * S), true);
            AddChild(_frame);
            AddToGroup(TapHelp.Keep);
            AddChild(_overlay = new Overlay(this) { ZIndex = 40 });
            Resized += Place;
            FocusMode = FocusModeEnum.All;
            FocusEntered += () =>
            {
                // 點一下也會拿到焦點，那是滑鼠在畫
                if (Clicking) return;
                if (_at.X < 0) _at = new(_draft!.Width / 4, _draft.Height / 2);
                Entered?.Invoke();
                _overlay.QueueRedraw();
            };
            FocusExited += () =>
            {
                if (_keyed) (_from, _keyed, _erasing) = (null, false, false);
                if (!Clicking) _at = new(-1, -1);
                _overlay.QueueRedraw();
            };
        }

        /// <summary>框出有問題或值得注意的格子。</summary>
        public void Highlight(IReadOnlyList<(int X, int Y)> cells, Color color)
        {
            (_marked, _markColor) = (cells, color);
            _overlay.QueueRedraw();
        }

        public void Show(ArenaDraft draft)
        {
            (_draft, _held) = (draft, null);
            if (_at.X >= 0) _at = _at.Clamp(Vector2I.Zero, new(draft.Width - 1, draft.Height - 1));
            _world?.QueueFree();
            ArenaMap map = draft.Build();
            // 和 MatchView 同樣的疊法；整組墊高，才不會被紙底蓋住
            _world = new Node2D { ZIndex = 25 };
            var backdrop = new Backdrop(map) { ZIndex = -20 };
            _world.AddChild(backdrop);
            backdrop.Follow(new(map.PixelWidth / 2, map.PixelHeight / 2), new(map.PixelWidth, map.PixelHeight));
            // 天候只換顏色；最後兩分鐘才有的黃昏不算在內
            backdrop.Fade(int.MaxValue);
            Weather sky = Skies.On(map);
            _world.AddChild(new AirView(map) { ZIndex = -15 });
            if (sky == Weather.Mist) _world.AddChild(new MistView(map) { ZIndex = -14 });
            var arena = new ArenaView(map) { ZIndex = -10 };
            _world.AddChild(arena);
            if (sky is Weather.Rain or Weather.Snow) _world.AddChild(new SettleView(map, sky) { ZIndex = -9 });
            _world.AddChild(new WindView(map) { ZIndex = -9 });
            _world.AddChild(new BeltView(map) { ZIndex = -9 });
            _world.AddChild(new GustView(map) { ZIndex = -8 });
            _world.AddChild(new GeyserView(map) { ZIndex = -8 });
            _world.AddChild(new CloudView(map) { ZIndex = -9 });
            _world.AddChild(new WaterView(map, .5f) { ZIndex = map.Sunken ? -11 : -8 });
            _world.AddChild(new ScreenView(map) { ZIndex = -7 });
            _frame.AddChild(_world);
            // 放進畫面後擺飾才排好，知道燈在哪裡
            if (Skies.Dark(map)) _world.AddChild(new GlowView(arena.Decor) { ZIndex = -9 });
            _frame.Size = new(map.PixelWidth, map.PixelHeight);
            Place();
        }

        private void Place()
        {
            if (_draft == null) return;
            // 不能拖到場地外面去
            Vector2 slack = ((Drawn - Size) / 2).Max(Vector2.Zero);
            _shift = _shift.Clamp(-slack, slack);
            _frame.Position = _overlay.Position = Origin;
            _frame.Scale = _overlay.Scale = new(_zoom, _zoom);
            _overlay.QueueRedraw();
        }

        /// <summary>縮放，讓原本在 <paramref name="from"/> 底下的那一點移到 <paramref name="to"/> 底下。</summary>
        private void ZoomBy(float by, Vector2 from, Vector2 to)
        {
            float before = _zoom;
            _zoom = Math.Clamp(_zoom * by, 1, MaxZoom);
            Vector2 middle = Size / 2;
            _shift = to - middle - (from - middle - _shift) * (_zoom / before);
            Place();
        }

        /// <summary>手指可能在場地外面離開，所以不等輪到場地才看。模擬的滑鼠比觸控先到，放開後才清掉，下一次按下就能畫。</summary>
        public override void _Input(InputEvent e)
        {
            if (e is not InputEventScreenTouch { Pressed: false } touch) return;
            _fingers.Remove(touch.Index);
            if (_fingers.Count == 0) _pinched = false;
        }

        /// <summary>兩指張合縮放，一起移動就捲動。單指交給模擬的滑鼠去畫。</summary>
        private void Fingers(InputEvent e)
        {
            if (e is InputEventScreenTouch { Pressed: true } touch)
            {
                _fingers[touch.Index] = touch.Position;
                if (_fingers.Count < 2) return;
                // 第二根手指放下來，剛才拉的那塊就不算
                (_pinched, _from, _at) = (true, null, new(-1, -1));
                _overlay.QueueRedraw();
            }
            else if (e is InputEventScreenDrag drag && _fingers.ContainsKey(drag.Index))
            {
                Vector2[] was = [.. _fingers.Values.Take(2)];
                _fingers[drag.Index] = drag.Position;
                if (was.Length < 2) return;
                Vector2[] now = [.. _fingers.Values.Take(2)];
                ZoomBy(now[0].DistanceTo(now[1]) / Math.Max(1, was[0].DistanceTo(was[1])), (was[0] + was[1]) / 2, (now[0] + now[1]) / 2);
            }
        }

        private static bool Clicking => Input.IsMouseButtonPressed(MouseButton.Left) || Input.IsMouseButtonPressed(MouseButton.Right);

        /// <summary>按住方向鍵連續移動。手把不會自己重複送出按鍵，所以鍵盤也一起在這裡算。</summary>
        public override void _Process(double delta)
        {
            if (!HasFocus()) return;
            Vector2I step = Vector2I.Zero;
            foreach (var (action, by) in Directions)
                if (Input.IsActionJustPressed(action)) (step, _repeat) = (step + by, .3f);
            if (step == Vector2I.Zero && (_repeat -= (float)delta) <= 0)
            {
                foreach (var (action, by) in Directions)
                    if (Input.IsActionPressed(action)) step += by;
                _repeat = .05f;
            }
            if (step == Vector2I.Zero) return;
            _at = (_at + step).Clamp(Vector2I.Zero, new(_draft!.Width - 1, _draft.Height - 1));
            // 放大時游標走到哪就看到哪
            Vector2 cell = Origin + ((Vector2)_at + new Vector2(.5f, .5f)) * S * _zoom, edge = new(S * 3, S * 3);
            _shift += cell.Clamp(edge, Size - edge) - cell;
            Place();
        }

        /// <summary>按下定住一角，放開就畫到游標所在的格子，和滑鼠拖曳一樣。</summary>
        private bool Press(InputEvent e)
        {
            // 方向在 _Process 處理，這裡只是不讓焦點跑掉
            if (Directions.Any(d => e.IsAction(d.Action))) return true;
            if (PlayerInput.IsBack(e))
            {
                if (_from != null) (_from, _keyed, _erasing) = (null, false, false);
                else Left?.Invoke();
                return true;
            }
            bool erase = e is InputEventKey { Keycode: Key.Delete or Key.Backspace } or InputEventJoypadButton { ButtonIndex: JoyButton.X };
            if (!erase && !e.IsAction("ui_accept")) return false;
            if (e.IsEcho()) return true;
            if (e.IsPressed())
            {
                if (_from == null) (_from, _erasing, _keyed) = (_at, erase, true);
            }
            else if (_from is { } from && _keyed && _erasing == erase)
            {
                char tile = Brush;
                (_from, _erasing, _keyed) = (null, false, false);
                Finish(from, tile);
            }
            return true;
        }

        /// <summary>從 <paramref name="from"/> 拉到游標所在的格子，放開了。</summary>
        private void Finish(Vector2I from, char tile)
        {
            if (tile != Hand) { Painted?.Invoke(from, _at, tile); return; }
            if (_held is { } held && Within(held, from))
            {
                // 放下就不再框著：框裡可能多了原本在那裡的東西，再拖會一起帶走
                _held = null;
                Moved?.Invoke(held.From, held.To, Carry(held, from));
            }
            else _held = _draft!.Pieces(from.X, from.Y, _at.X, _at.Y).Any() ? (from, _at) : null;
        }

        private static bool Within((Vector2I From, Vector2I To) held, Vector2I at) =>
            at.X >= Math.Min(held.From.X, held.To.X) && at.X <= Math.Max(held.From.X, held.To.X) && at.Y >= Math.Min(held.From.Y, held.To.Y) && at.Y <= Math.Max(held.From.Y, held.To.Y);

        private Vector2I Carry((Vector2I From, Vector2I To) held, Vector2I from)
        {
            (int x, int y) = _draft!.Reach(held.From.X, held.From.Y, held.To.X, held.To.Y, _at.X - from.X, _at.Y - from.Y);
            return new(x, y);
        }

        private Vector2I Cell(Vector2 at)
        {
            Vector2 cell = ((at - Origin) / (S * _zoom)).Floor();
            return new(Math.Clamp((int)cell.X, 0, _draft!.Width - 1), Math.Clamp((int)cell.Y, 0, _draft.Height - 1));
        }

        public override void _GuiInput(InputEvent e)
        {
            if (e is InputEventScreenTouch or InputEventScreenDrag) { Fingers(e); return; }
            if (_pinched && e is InputEventMouse { Device: (int)InputEvent.DeviceIdEmulation }) { AcceptEvent(); return; }
            if (e is InputEventMouseMotion move) _at = Cell(move.Position);
            else if (e is InputEventMouseButton { ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } wheel)
            {
                if (wheel.Pressed) ZoomBy(wheel.ButtonIndex == MouseButton.WheelUp ? 1.25f : .8f, wheel.Position, wheel.Position);
                _at = Cell(wheel.Position);
            }
            else if (e is InputEventMouseButton { ButtonIndex: MouseButton.Middle, Pressed: true } pick)
            {
                _at = Cell(pick.Position);
                Sampled?.Invoke(_draft![_at.X, _at.Y]);
            }
            else if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left or MouseButton.Right } click)
            {
                _at = Cell(click.Position);
                if (click.Pressed)
                {
                    // 還在拖曳時按另一個鍵就是反悔
                    if (_from != null) _from = null;
                    else (_from, _erasing) = (_at, click.ButtonIndex == MouseButton.Right);
                }
                else if (_from is { } from && _erasing == (click.ButtonIndex == MouseButton.Right))
                {
                    _from = null;
                    Finish(from, Brush);
                    _erasing = false;
                }
                // 手指離開後沒有停在哪一格
                if (!click.Pressed && PlayerInput.UsingTouch) _at = new(-1, -1);
                // 名字欄還有焦點的話，快速鍵會打進去
                GetViewport().GuiReleaseFocus();
            }
            else if (!Press(e)) return;
            AcceptEvent();
            _overlay.QueueRedraw();
        }

        public override void _Notification(int what)
        {
            if (what != NotificationMouseExit || _from != null || HasFocus()) return;
            _at = new(-1, -1);
            _overlay.QueueRedraw();
        }

        /// <summary>出生點、氣運點、有問題的格子與筆刷，疊在場地上面。</summary>
        private partial class Overlay(Stage stage) : Node2D
        {
            public Overlay() : this(null!) { }

            public override void _Draw()
            {
                ArenaDraft draft = stage._draft!;
                Font font = ThemeDB.GetProjectTheme()?.DefaultFont ?? ThemeDB.FallbackFont;
                for (int y = 0; y < draft.Height; y++)
                    for (int x = 0; x < draft.Width; x++)
                    {
                        if (draft[x, y] is not ('P' or 'L')) continue;
                        bool player = draft[x, y] == 'P';
                        var at = new Vector2(x * S, y * S);
                        DrawRect(new Rect2(at, new(S, S)), Palette.Ink);
                        DrawRect(new Rect2(at + Vector2.One, new(S - 2, S - 2)), player ? Palette.Jade : Palette.Gold);
                        DrawString(font, at + new Vector2(2, 12), player ? "人" : "運", HorizontalAlignment.Left, -1, 12, player ? Palette.Paper : Palette.Ink);
                    }
                foreach ((int x, int y) in stage._marked) Mark(x, y, stage._markColor);
                if (stage._tile == Hand && !stage._erasing) { DrawHeld(draft); return; }
                if (stage._at.X < 0) return;
                Vector2I from = stage._from ?? stage._at, to = stage._at;
                (int X, int Y)[] area = [.. draft.Area(from.X, from.Y, to.X, to.Y, stage.Brush)];
                if (Floors.Contains(stage.Brush)) Reach(area, font);
                foreach ((int x, int y) in area)
                {
                    Mark(x, y, Palette.Gold);
                    Mark(draft.Width - 1 - x, y, new Color(Palette.Gold, .5f));
                }
            }

            /// <summary>框住的一塊；拖著走時東西先畫在新位置。</summary>
            private void DrawHeld(ArenaDraft draft)
            {
                if (stage._held is { } held && (stage._from is not { } grip || Within(held, grip)))
                {
                    Vector2I by = stage._from is { } from ? stage.Carry(held, from) : Vector2I.Zero;
                    foreach ((int x, int y) in draft.Pieces(held.From.X, held.From.Y, held.To.X, held.To.Y))
                    {
                        Mark(x + by.X, y + by.Y, Palette.Gold);
                        Mark(draft.Width - 1 - x - by.X, y + by.Y, new Color(Palette.Gold, .5f));
                    }
                    Frame(held.From + by, held.To + by);
                }
                else if (stage._at.X >= 0) Frame(stage._from ?? stage._at, stage._at);
            }

            private void Frame(Vector2I from, Vector2I to)
            {
                var box = new Rect2((Vector2)new Vector2I(Math.Min(from.X, to.X), Math.Min(from.Y, to.Y)) * S, (Vector2)((from - to).Abs() + Vector2I.One) * S);
                DrawRect(box.Grow(1), Palette.Ink, false, 4);
                DrawRect(box.Grow(1), Palette.Paper, false, 2);
            }

            /// <summary>踩得住的圖塊，畫的時候標出從上面跳得到多高。</summary>
            private const string Floors = "=#~*><";

            /// <summary>從這一塊起跳，上面的平台最高能擺在虛線那一列；左右長度是跳得到的距離。水裡跳得更高，不標。</summary>
            private void Reach((int X, int Y)[] area, Font font)
            {
                if (area.Length == 0) return;
                int top = area.Min(c => c.Y), row = top - PlayerMotion.JumpRows;
                if (row < 1 || stage._draft![area[0].X, top - 1] == 'w') return;
                int left = Math.Max(1, area.Min(c => c.X) - PlayerMotion.JumpRows), right = Math.Min(stage._draft.Width - 1, area.Max(c => c.X) + PlayerMotion.JumpRows + 1);
                for (int x = left * S; x < right * S; x += 8)
                {
                    DrawRect(new Rect2(x, row * S - 1, 6, 4), Palette.Ink);
                    DrawRect(new Rect2(x + 1, row * S, 4, 2), Palette.Paper);
                }
                const string Text = "跳得到這裡";
                var at = new Vector2(left * S, row * S - 4);
                DrawStringOutline(font, at, Text, HorizontalAlignment.Left, -1, 12, 4, Palette.Ink);
                DrawString(font, at, Text, HorizontalAlignment.Left, -1, 12, Palette.Paper);
            }

            private void Mark(int x, int y, Color color)
            {
                DrawRect(new Rect2(x * S, y * S, S, S), new Color(color, color.A * .35f));
                DrawRect(new Rect2(x * S + 1, y * S + 1, S - 2, S - 2), color, false, 2);
            }
        }
    }

    /// <summary>看縮圖挑一張：從哪張改起，或借用哪張的外觀。選了可以復原。</summary>
    /// <param name="first">從哪一項列起：<see cref="Random"/> 含隨機排與空場地，0 只有內建場地。</param>
    /// <param name="current">一開始停在哪一項。</param>
    /// <param name="preview">縮圖畫哪張場地；隨機排不會問。</param>
    private partial class TemplatePicker(string title, int first, int current, Func<int, ArenaMap> preview, Action<int> picked) : Panel
    {
        public const int Random = -2;
        /// <summary>別台裝置上自己畫的，接在內建場地後面。</summary>
        public ArenaDraft[] Others { get; init; } = [];
        /// <summary>放在「返回」旁邊的按鈕。</summary>
        public Button? Extra { get; init; }
        private Action _close = null!;

        public TemplatePicker() : this("", 0, 0, i => Maps.All[i], _ => { }) { }

        public override void _Ready()
        {
            // 編輯器的場地畫在較高的圖層
            ZIndex = 60;
            _close = Ui.Cover(this);
            VBoxContainer box = Ui.Screen(this);
            // 多了別台裝置的可能到四列，排緊一點才放得進 720
            bool tight = Others.Length > 0;
            box.AddChild(Ui.Centered(title, tight ? 32 : 48, Palette.Cinnabar));
            var grid = new GridContainer { Columns = 7 };
            grid.AddThemeConstantOverride("h_separation", 12);
            grid.AddThemeConstantOverride("v_separation", tight ? 4 : 12);
            for (int i = first; i < Maps.All.Count + Others.Length; i++) grid.AddChild(Card(i));
            box.AddChild(grid);
            HBoxContainer foot = Ui.Row(Ui.Button("返回", _close));
            if (Extra != null) foot.AddChild(Extra);
            if (tight) foot.AddChild(Ui.Text("綠字是你在別台裝置畫的", 24, Palette.Jade));
            box.AddChild(foot);
            grid.GetChild<Control>(current - first).GetChild<Control>(1).GrabFocus();
        }

        private PanelContainer Card(int map)
        {
            var card = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
            card.AddThemeConstantOverride("separation", 4);
            var thumb = new MapCard.Thumb(2);
            ArenaDraft? other = map >= Maps.All.Count ? Others[map - Maps.All.Count] : null;
            thumb.Show(map == Random ? null : other?.Build() ?? preview(map));
            card.AddChild(thumb);
            card.AddChild(Ui.Centered(other?.Name ?? (map == Random ? "隨機排" : map < 0 ? "空場地" : Maps.All[map].Name), 24, other == null ? Palette.Ink : Palette.Jade));
            PanelContainer plate = Ui.Plate(card, "inset", 8);
            Ui.Cover(plate, () => { _close(); picked(map); });
            return plate;
        }

        public override void _UnhandledInput(InputEvent e)
        {
            if (!PlayerInput.IsBack(e)) return;
            GetViewport().SetInputAsHandled();
            _close();
        }
    }
}
