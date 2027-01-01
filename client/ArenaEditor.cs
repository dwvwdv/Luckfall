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
        (Stage.Hand, "搬移", "先框一塊，再從框裡拖走\n再按一次改成複製"),
    ];

    private static readonly (int Width, int Height, string Name)[] Sizes = [(40, 24, "小"), (52, 26, "中"), (60, 34, "大")];

    private readonly Label _help = Ui.Text("", 24, Palette.InkSoft), _status = Ui.Text("", 24, Palette.Ink), _quota = Ui.Text("", 24, Palette.InkSoft);
    private readonly List<string> _undo = [], _redo = [];
    private readonly Button[] _tools = new Button[Tools.Length];
    private List<ArenaCheck.Problem> _problems = [];
    private int _tool, _problemIndex;
    private const int MaxOthers = 9;
    private ArenaDraft _draft = null!;
    private Stage _stage = null!;
    private LineEdit _name = null!;
    private Button _play = null!, _back = null!, _again = null!, _look = null!, _size = null!, _trial = null!, _nextProblem = null!;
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
        _stage.Copied += (from, to, by) => Change(() => _draft.Copy(from.X, from.Y, to.X, to.Y, by.X, by.Y));
        _stage.Entered += () => Say(PlayerInput.UsingPad
            ? "方向鍵移動，按住 A 拉出一塊，X 擦掉，LB／RB 換工具，Y 復原，按下右搖桿重做，B 回工具列"
            : "方向鍵移動，按住 Enter 拉出一塊，Delete 擦掉，PageUp／Down 換工具，Ctrl+Z／Y 復原重做，Esc 回工具列", wide: true);
        _stage.Sampled += tile => Choose(Array.FindIndex(Tools, t => t.Tile == tile));
        _stage.Left += () => { _tools[_tool].GrabFocus(); _returned = true; };
        HBoxContainer top = Ui.Row(_stage, Side());
        top.AddThemeConstantOverride("separation", 10);
        page.AddChild(top);

        (_status.SizeFlagsHorizontal, _status.TextOverrunBehavior) = (SizeFlags.ExpandFill, TextServer.OverrunBehavior.TrimEllipsis);
        _nextProblem = Ui.Link("下一個問題", NextProblem);
        var bar = new HBoxContainer { CustomMinimumSize = new(0, 30) };
        bar.AddThemeConstantOverride("separation", 12);
        bar.AddChild(_status);
        bar.AddChild(_nextProblem);
        bar.AddChild(_quota);
        page.AddChild(bar);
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
        if (!Handheld.Is)
        {
            _back.TooltipText = "復原（Ctrl+Z）";
            _again.TooltipText = "重做（Ctrl+Y / Ctrl+Shift+Z）";
            _nextProblem.TooltipText = "下一個問題（Tab）";
        }
        Pick(0);
        Refresh();
        _tools[0].GrabFocus();
        // 有問題時那行要說是什麼問題，不然試玩按不下去卻不知道為什麼
        if (PlayerInput.UsingTouch && _problems.Count == 0) Say("點一下畫一格，拖曳拉出一塊；兩指張開放大，兩指一起移動看別處");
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
                bool keyed = Input.IsActionJustReleased("ui_accept") || Input.IsActionJustPressed("ui_accept");
                // 已經拿著搬移時再按一次就換成複製，手機與手把沒有 Shift 可按；
                // 剛從場地退回工具列再按確認，只是要回場地接著用，不換
                if (keyed && _returned && tool == _tool) { }
                else if (tool == _tool && Tools[tool].Tile == Stage.Hand) Twin(!_stage.Twin);
                else Pick(tool);
                _returned = false;
                // 用鍵盤或手把選的，直接到場地上去畫；用滑鼠的自己會移過去
                if (keyed) _stage.GrabFocus();
            });
            b.CustomMinimumSize = new((_sideWidth - 6 * (_columns - 1)) / _columns, _columns > 2 ? 64 : 0);
            (b.ToggleMode, b.ButtonGroup, b.ButtonPressed) = (true, group, i == 0);
            foreach (string state in (string[])["pressed", "hover_pressed"]) b.AddThemeStyleboxOverride(state, Ui.Skin("main", 16, 6));
            foreach (string state in (string[])["normal", "hover"]) b.AddThemeStyleboxOverride(state, Ui.Skin(state == "normal" ? "quiet" : "quiet_hover", 16, 6));
            foreach (string state in (string[])["font_pressed_color", "font_hover_pressed_color"]) b.AddThemeColorOverride(state, Palette.Paper);
            // 移到或選到工具鈕就先預覽用途，離開時還原成目前選中工具（含搬移／複製模式）的說明
            void Peek() { if (!PlayerInput.UsingTouch) ShowHelp(tool); }
            void Restore() { if (!PlayerInput.UsingTouch) ShowHelp(_tool); }
            b.MouseEntered += Peek;
            b.FocusEntered += Peek;
            b.MouseExited += Restore;
            b.FocusExited += Restore;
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
            // 新的外觀沒有這種天候時就不再指定，免得換回來時沒選過的天候自己冒出來，分享出去的代碼也帶著它
            if (_draft.Sky is { } sky && sky != Weather.Usual && !Skies.Of(Maps.All[look]).Contains(sky)) _draft.Sky = null;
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

    /// <summary>剛從場地退回工具列，焦點落在原本的工具上，還沒按過別的。</summary>
    private bool _returned;

    private void Pick(int tool)
    {
        _tool = tool;
        _stage.Tile = Tools[tool].Tile;
        Twin(false);
    }

    /// <summary>搬移工具改成複製，或改回來；框住的一塊留著。</summary>
    private void Twin(bool on)
    {
        _stage.Twin = on;
        _tools[Array.FindIndex(Tools, t => t.Tile == Stage.Hand)].Text = on ? "複製" : "搬移";
        ShowHelp(_tool);
    }

    /// <summary>顯示指定工具的說明；目前選中搬移且切在複製模式時維持複製說明。</summary>
    private void ShowHelp(int tool)
    {
        _help.Text = tool == _tool && _stage.Twin
            ? (Handheld.Is ? "先框一塊，再從框裡拖，就多一份" : "先框一塊再拖就多一份，\n搬移時按住 Shift 也行")
            : Tools[tool].Help;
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
        if (map >= 0) { Replace(ArenaDraft.From(map, name)); return; }
        // 空場地沿用原本的外觀，指定的天候也一起留著
        ArenaDraft blank = ArenaDraft.Blank(name, _draft.Look);
        blank.Sky = _draft.Sky;
        Replace(blank);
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
        string text = ArenaGift.Text(_draft);
        InviteClip.Finish(text);
        Handheld.Give(text);
        Say("已複製，貼給朋友，對方複製後打開遊戲就能玩");
    }

    private void Paste()
    {
        string clip = DisplayServer.ClipboardGet();
        if (ArenaGift.Parse(clip) is { } draft)
        {
            Replace(draft);
            // 已經貼進來了，回主選單時不必再問要不要玩它
            InviteClip.Finish(clip);
        }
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
        Say($"四人局每人每分鐘被炸 {result.Hits:F1} 次，{rate}{(result.Empty.Count > 0 ? "。標出來的平台沒什麼人去" : "")}", wide: true);
    }

    /// <param name="wide">句子長，先把同一行右邊的東西收起來，下一句再放回去。</param>
    private void Say(string text, bool bad = false, bool wide = false)
    {
        (_status.Text, _status.LabelSettings.FontColor) = (text, bad ? Palette.Cinnabar : Palette.Ink);
        (_quota.Visible, _nextProblem.Visible) = (!wide, !wide && _problems.Count > 1);
    }

    private void Refresh()
    {
        _edition++;
        _problems = ArenaCheck.Run(_draft, out ArenaMap map, out NavGraph nav);
        _problemIndex = 0;
        _stage.Show(_draft, map);
        IReadOnlyList<(int X, int Y)> lone = _problems.Count == 0 ? ArenaCheck.Unreached(map, nav) : [];
        _quota.Text = $"人 {map.PlayerSpawns.Count}/{MatchSim.MaxPlayers}  運 {map.LuckSpawns.Count}/{ArenaCheck.MinLuck}+  屏 {_draft.ScreenCount()}/{ArenaMap.MaxScreens}";
        if (_problems.Count > 0) ShowProblem();
        else
        {
            _stage.Highlight(lone, Palette.Gold);
            Say(lone.Count > 0 ? "可以開打，但標出來的平台沒有路上得去" : "沒有問題，可以開打");
        }
        _play.Disabled = _trial.Disabled = _problems.Count > 0;
        _back.Disabled = _undo.Count == 0;
        _again.Disabled = _redo.Count == 0;
        _size.Text = $"{Sizes.Last(s => s.Width <= Math.Max(_draft.Width, Sizes[0].Width)).Name}型";
        // 指定了天候就寫出來，字數和「外觀：」差不多
        // 指定了「平常」也要寫出來，和沒指定（每局不同）分得開
        _look.Text = _draft.Sky != null ? $"{Maps.All[_draft.Look].Name}・{Skies.NameOf(Skies.On(map))}" : $"外觀：{Maps.All[_draft.Look].Name}";
        if (_name.Text != _draft.Name && !_name.HasFocus()) _name.Text = _draft.Name;
    }

    private void ShowProblem()
    {
        ArenaCheck.Problem problem = _problems[_problemIndex];
        _stage.Highlight(problem.Cells, Palette.Cinnabar);
        Say(_problems.Count == 1 ? problem.Text : $"（{_problemIndex + 1}/{_problems.Count}）{problem.Text}", true);
    }

    private void NextProblem()
    {
        if (_problems.Count <= 1) return;
        _problemIndex = (_problemIndex + 1) % _problems.Count;
        ShowProblem();
        _stage.FocusCells(_problems[_problemIndex].Cells);
    }

    public override void _Input(InputEvent e)
    {
        if (_name.HasFocus() || FocusBehaviorRecursive == FocusBehaviorRecursiveEnum.Disabled) return;
        Control? focus = GetViewport().GuiGetFocusOwner();
        // Tab 會在進入 _UnhandledInput 前被焦點導覽吃掉；有多個問題時用來依序查看。
        // 焦點在工具列上、或按著 Shift 往回時，照常在按鈕間移動，鍵盤才走得到每一顆
        if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Tab, ShiftPressed: false } && _problems.Count > 1 && (focus == null || focus == _stage))
        {
            NextProblem();
            GetViewport().SetInputAsHandled();
        }
        // 用滑鼠按過的按鈕留著焦點；指著場地按住空白鍵是要拖曳畫面，不能順便又按一次那顆鈕（復原、試打……）
        else if (e is InputEventKey { Pressed: true, Keycode: Key.Space } && focus is BaseButton && _stage.GetGlobalRect().HasPoint(GetGlobalMousePosition()))
        {
            GetViewport().GuiReleaseFocus();
            GetViewport().SetInputAsHandled();
        }
    }

    public override void _UnhandledInput(InputEvent e)
    {
        bool typing = _name.HasFocus();
        if (PlayerInput.IsBack(e)) BackRequested?.Invoke();
        // 僅字母與頂排數字改用 PhysicalKeycode；Home／PageUp／PageDown／Kp0 保留 Keycode，NumLock 關閉時小鍵盤仍可用
        // 復原與重做保留按住連發，名稱欄輸入時僅擋鍵盤快速鍵、不擋手把與 Esc
        else if (!typing && e is InputEventKey { Pressed: true } redo && redo.IsCommandOrControlPressed() && (redo.PhysicalKeycode == Key.Y || redo.PhysicalKeycode == Key.Z && redo.ShiftPressed)
            || e is InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.RightStick }) Redo();
        else if (!typing && e is InputEventKey { Pressed: true, PhysicalKeycode: Key.Z } key && key.IsCommandOrControlPressed()
            || e is InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.Y }) Undo();
        else if (!typing && e is InputEventKey { Pressed: true, Echo: false } reset && (reset.PhysicalKeycode == Key.Key0 || reset.Keycode is Key.Kp0 or Key.Home) && !reset.IsCommandOrControlPressed() && !reset.AltPressed) _stage.ResetZoom();
        else if (!typing && e is InputEventKey { Pressed: true, Keycode: Key.Pagedown }
            || e is InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.RightShoulder }) Turn(1);
        else if (!typing && e is InputEventKey { Pressed: true, Keycode: Key.Pageup }
            || e is InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.LeftShoulder }) Turn(-1);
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
        private HudOverlay _hudOverlay = null!;
        private Button _zoomBadge = null!;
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
        private enum PanMode { None, Middle, SpaceLeft }
        private PanMode _panning;
        private Vector2 _panStart, _panLast;
        private bool _panned;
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
            set { (_tile, _held) = (value, null); Redraw(); }
        }
        /// <summary>搬移工具框住的一塊。</summary>
        private (Vector2I From, Vector2I To)? _held;
        /// <summary>框好的一塊要搬多遠。</summary>
        public event Action<Vector2I, Vector2I, Vector2I>? Moved;
        /// <summary>框好的一塊要複製到多遠。</summary>
        public event Action<Vector2I, Vector2I, Vector2I>? Copied;
        public event Action<Vector2I, Vector2I, char>? Painted;
        /// <summary>滑鼠中鍵點了場地上的這種東西，想接著畫一樣的。</summary>
        public event Action<char>? Sampled;

        private Vector2 Drawn => new Vector2(_draft!.Width, _draft.Height) * S * _zoom;
        private Vector2 Origin => ((Size - Drawn) / 2 + _shift).Round();
        private char Brush => _erasing ? '.' : Tile;
        /// <summary>搬移工具留下原來的那一份。</summary>
        public bool Twin { get; set { field = value; Redraw(); } }
        private bool Duplicates => Twin || Input.IsKeyPressed(Key.Shift);
        private bool Copying => _tile == Hand && _held is { } h && _from is { } f && Within(h, f) && Duplicates;

        private void Redraw()
        {
            _overlay?.QueueRedraw();
            _hudOverlay?.QueueRedraw();
        }

        public override void _Ready()
        {
            (CustomMinimumSize, ClipContents) = (new(ArenaDraft.MaxWidth * S, ArenaDraft.MaxHeight * S), true);
            AddChild(_frame);
            AddToGroup(TapHelp.Keep);
            AddChild(_overlay = new Overlay(this) { ZIndex = 40 });
            AddChild(_hudOverlay = new HudOverlay(this) { ZIndex = 45 });
            _zoomBadge = Ui.Small("1×", ResetZoom);
            (_zoomBadge.Visible, _zoomBadge.ZIndex, _zoomBadge.FocusMode, _zoomBadge.CustomMinimumSize) = (false, 50, FocusModeEnum.None, default);
            if (!Handheld.Is) _zoomBadge.TooltipText = "回到 1× 原始大小（0 / Home）";
            foreach (string state in (string[])["normal", "hover", "pressed"]) _zoomBadge.AddThemeStyleboxOverride(state, Ui.Skin(state == "normal" ? "quiet" : $"quiet_{state}", 10, 4));
            AddChild(_zoomBadge);
            Resized += Place;
            FocusMode = FocusModeEnum.All;
            FocusEntered += () =>
            {
                // 點一下也會拿到焦點，那是滑鼠在畫
                if (Clicking) return;
                if (_at.X < 0) _at = new(_draft!.Width / 4, _draft.Height / 2);
                Entered?.Invoke();
                Redraw();
            };
            FocusExited += () =>
            {
                if (_keyed) (_from, _keyed, _erasing) = (null, false, false);
                if (!Clicking) _at = new(-1, -1);
                Redraw();
            };
        }

        /// <summary>框出有問題或值得注意的格子。</summary>
        public void Highlight(IReadOnlyList<(int X, int Y)> cells, Color color)
        {
            (_marked, _markColor) = (cells, color);
            Redraw();
        }

        /// <summary>回到 1× 原始縮放與置中位置。</summary>
        public void ResetZoom()
        {
            if (_zoom <= 1.001f && _shift == Vector2.Zero) return;
            (_zoom, _shift) = (1, Vector2.Zero);
            Place();
        }

        /// <summary>放大檢視時，將鏡頭捲到指定格子的中心。</summary>
        public void FocusCells(IReadOnlyList<(int X, int Y)> cells)
        {
            if (_draft == null || _zoom <= 1.01f || cells.Count == 0) return;
            Vector2 avg = new((float)cells.Average(c => c.X) + .5f, (float)cells.Average(c => c.Y) + .5f);
            Vector2 target = avg * S * _zoom;
            _shift = Drawn / 2 - target;
            Place();
        }

        public void Show(ArenaDraft draft, ArenaMap? built = null)
        {
            (_draft, _held) = (draft, null);
            if (_at.X >= 0) _at = _at.Clamp(Vector2I.Zero, new(draft.Width - 1, draft.Height - 1));
            _world?.QueueFree();
            ArenaMap map = built ?? draft.Build();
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
            if (_zoomBadge != null)
            {
                _zoomBadge.Visible = _zoom > 1.01f;
                if (_zoomBadge.Visible)
                {
                    _zoomBadge.Text = $"{_zoom:0.#}×  歸位";
                    _zoomBadge.Position = new Vector2(Size.X - _zoomBadge.GetCombinedMinimumSize().X - 8, 8).Round();
                }
            }
            Redraw();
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

        /// <summary>手指可能在場地外面離開，平移滑鼠與 Shift 切換也在這裡接住。</summary>
        public override void _Input(InputEvent e)
        {
            if (e is InputEventScreenTouch { Pressed: false } touch)
            {
                _fingers.Remove(touch.Index);
                if (_fingers.Count == 0) _pinched = false;
            }
            else if (_panning == PanMode.Middle && e is InputEventMouseButton { ButtonIndex: MouseButton.Middle, Pressed: false } && !GetGlobalRect().HasPoint(GetGlobalMousePosition()))
                _panning = PanMode.None;
            else if (_panning == PanMode.SpaceLeft && e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false } && !GetGlobalRect().HasPoint(GetGlobalMousePosition()))
                _panning = PanMode.None;
            else if (e is InputEventKey { Keycode: Key.Shift } && _tile == Hand && _held != null && _from != null)
                Redraw();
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
                Redraw();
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
                bool copy = Duplicates;
                // 放下就不再框著：框裡可能多了原本在那裡的東西，再拖會一起帶走
                _held = null;
                Vector2I by = Carry(held, from);
                if (copy) Copied?.Invoke(held.From, held.To, by);
                else Moved?.Invoke(held.From, held.To, by);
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
            if (e is InputEventMouseMotion move)
            {
                if (_panning != PanMode.None)
                {
                    if (!_panned && move.Position.DistanceTo(_panStart) >= 5f) _panned = true;
                    if (_panned) { _shift += move.Position - _panLast; _panLast = move.Position; Place(); }
                }
                _at = Cell(move.Position);
            }
            else if (e is InputEventMouseButton { ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } wheel)
            {
                if (wheel.Pressed) ZoomBy(wheel.ButtonIndex == MouseButton.WheelUp ? 1.25f : .8f, wheel.Position, wheel.Position);
                _at = Cell(wheel.Position);
            }
            else if (e is InputEventMouseButton { ButtonIndex: MouseButton.Middle } mid)
            {
                _at = Cell(mid.Position);
                if (mid.Pressed) (_panning, _panStart, _panLast, _panned) = (PanMode.Middle, mid.Position, mid.Position, false);
                else if (_panning == PanMode.Middle)
                {
                    bool sample = !_panned;
                    _panning = PanMode.None;
                    if (sample) Sampled?.Invoke(_draft![_at.X, _at.Y]);
                }
            }
            else if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left or MouseButton.Right } click)
            {
                _at = Cell(click.Position);
                if (click.ButtonIndex == MouseButton.Left && _panning == PanMode.SpaceLeft)
                {
                    if (!click.Pressed) _panning = PanMode.None;
                }
                else if (click.ButtonIndex == MouseButton.Left && click.Pressed && (_from == null || _keyed) && Input.IsKeyPressed(Key.Space))
                {
                    (_from, _keyed, _erasing) = (null, false, false);
                    (_panning, _panStart, _panLast, _panned) = (PanMode.SpaceLeft, click.Position, click.Position, true);
                    GetViewport().GuiReleaseFocus();
                }
                else
                {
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
            }
            else if (!Press(e)) return;
            AcceptEvent();
            Redraw();
        }

        public override void _Notification(int what)
        {
            // 切出去或離開時收不到手指放開，留著的話下次單指一按就被當成兩指，再也畫不了
            if (what == (int)NotificationApplicationFocusOut || what == (int)NotificationExitTree) { _fingers.Clear(); _pinched = false; return; }
            if (what != NotificationMouseExit || _from != null || _panning != PanMode.None || HasFocus()) return;
            _at = new(-1, -1);
            Redraw();
        }

        /// <summary>出生點、氣運點、對稱中線、放大格線、有問題的格子與筆刷，疊在場地上面。</summary>
        private partial class Overlay(Stage stage) : Node2D
        {
            public Overlay() : this(null!) { }

            public override void _Draw()
            {
                ArenaDraft draft = stage._draft!;
                Font font = ThemeDB.GetProjectTheme()?.DefaultFont ?? ThemeDB.FallbackFont;
                float px = 1f / stage._zoom;
                // 放大時顯示淡格線，方便對齊平台與機關
                if (stage._zoom >= 2f)
                {
                    var gridColor = new Color(Palette.Ink, .15f);
                    for (int x = 1; x < draft.Width; x++)
                        DrawLine(new(x * S, 0), new(x * S, draft.Height * S), gridColor, px);
                    for (int y = 1; y < draft.Height; y++)
                        DrawLine(new(0, y * S), new(draft.Width * S, y * S), gridColor, px);
                }
                // 場地永遠左右對稱，標出中央對稱軸
                float midX = draft.Width / 2f * S;
                DrawLine(new(midX, S), new(midX, (draft.Height - 1) * S), new Color(Palette.Ink, .35f), 2f * px);
                DrawLine(new(midX, S), new(midX, (draft.Height - 1) * S), new Color(Palette.Paper, .5f), px);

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

            /// <summary>框住的一塊；拖著走時東西先畫在新位置，按住 Shift 複製時保留原框提示。</summary>
            private void DrawHeld(ArenaDraft draft)
            {
                if (stage._held is { } held && (stage._from is not { } grip || Within(held, grip)))
                {
                    Vector2I by = stage._from is { } from ? stage.Carry(held, from) : Vector2I.Zero;
                    bool copy = stage.Copying;
                    Color tone = copy ? Palette.Jade : Palette.Gold;
                    if (copy && by != Vector2I.Zero) Frame(held.From, held.To, new Color(Palette.Paper, .6f));
                    foreach ((int x, int y) in draft.Pieces(held.From.X, held.From.Y, held.To.X, held.To.Y))
                    {
                        Mark(x + by.X, y + by.Y, tone);
                        Mark(draft.Width - 1 - x - by.X, y + by.Y, new Color(tone, .5f));
                    }
                    Frame(held.From + by, held.To + by, copy ? Palette.Jade : Palette.Paper);
                }
                else if (stage._at.X >= 0) Frame(stage._from ?? stage._at, stage._at, Palette.Paper);
            }

            private void Frame(Vector2I from, Vector2I to, Color inner)
            {
                var box = new Rect2((Vector2)new Vector2I(Math.Min(from.X, to.X), Math.Min(from.Y, to.Y)) * S, (Vector2)((from - to).Abs() + Vector2I.One) * S);
                DrawRect(box.Grow(1), Palette.Ink, false, 4);
                DrawRect(box.Grow(1), inner, false, 2);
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

        /// <summary>不隨畫布縮放的提示層：拖曳尺寸與複製／搬移標牌，放大到 4× 依然清晰不裁切。</summary>
        private partial class HudOverlay(Stage stage) : Node2D
        {
            public HudOverlay() : this(null!) { }

            public override void _Draw()
            {
                if (stage._draft is not { } draft || stage._from is not { } from || stage._at.X < 0) return;
                string? label = null;
                Color fill = Palette.Ink;
                if (stage._tile == Hand && !stage._erasing)
                {
                    if (stage._held is { } held && Within(held, from))
                    {
                        Vector2I by = stage.Carry(held, from);
                        bool copy = stage.Copying;
                        label = copy ? $"複製 {by.X:+0;-0;0},{by.Y:+0;-0;0}" : $"搬移 {by.X:+0;-0;0},{by.Y:+0;-0;0}";
                        fill = copy ? Palette.Jade : Palette.Ink;
                    }
                    else
                    {
                        int w = Math.Abs(stage._at.X - from.X) + 1, h = Math.Abs(stage._at.Y - from.Y) + 1;
                        label = $"框選 {w}×{h}";
                    }
                }
                else
                {
                    (int X, int Y)[] area = [.. draft.Area(from.X, from.Y, stage._at.X, stage._at.Y, stage.Brush)];
                    if (area.Length == 0) return;
                    int w = area.Max(c => c.X) - area.Min(c => c.X) + 1;
                    int h = area.Max(c => c.Y) - area.Min(c => c.Y) + 1;
                    label = $"{w}×{h}";
                    fill = stage.Brush switch
                    {
                        '^' or '!' => h >= ArenaCheck.MinDraft ? Palette.Jade : Palette.Cinnabar,
                        '@' => h >= 2 ? Palette.Jade : Palette.Cinnabar,
                        'O' => w % 2 == 0 ? Palette.Jade : Palette.Cinnabar,
                        _ => Palette.Ink,
                    };
                }
                if (label == null) return;
                Font font = ThemeDB.GetProjectTheme()?.DefaultFont ?? ThemeDB.FallbackFont;
                const int FontSize = 24;
                Vector2 textSize = font.GetStringSize(label, HorizontalAlignment.Left, -1, FontSize);
                Vector2 pad = new(8, 4);
                Vector2 boxSize = textSize + pad * 2;
                Vector2 anchor = stage.Origin + ((Vector2)stage._at + new Vector2(1, 0)) * S * stage._zoom + new Vector2(8, -boxSize.Y - 4);
                Vector2 pos = anchor.Clamp(new Vector2(4, 4), (stage.Size - boxSize - new Vector2(4, 4)).Max(new Vector2(4, 4))).Round();
                DrawRect(new Rect2(pos, boxSize), Palette.Ink);
                DrawRect(new Rect2(pos + Vector2.One, boxSize - new Vector2(2, 2)), fill);
                DrawString(font, pos + new Vector2(pad.X, pad.Y + textSize.Y - 6), label, HorizontalAlignment.Left, -1, FontSize, Palette.Paper);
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
            card.AddChild(Ui.Centered(other?.Shown ?? (map == Random ? "隨機排" : map < 0 ? "空場地" : Maps.All[map].Name), 24, other == null ? Palette.Ink : Palette.Jade));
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
