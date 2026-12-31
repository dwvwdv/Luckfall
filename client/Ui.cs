using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>介面元件的共用樣式。字級一律用 12 的倍數，像素字才會銳利。</summary>
public static class Ui
{
    public static Label Text(string text, int size, Color color, Color? outline = null) => new()
    {
        Text = text,
        MouseFilter = Control.MouseFilterEnum.Ignore,
        LabelSettings = new() { FontSize = size, FontColor = color, OutlineColor = outline ?? new Color(Palette.Gold, .45f), OutlineSize = outline == null ? 0 : 8 },
    };

    public static Label Centered(string text, int size, Color color)
    {
        Label label = Text(text, size, color);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        return label;
    }

    /// <summary>紙底墨框的資訊牌。</summary>
    public static PanelContainer Plate(Control content) => Plate(content, "plate", 12);

    public static PanelContainer Plate(Control content, string skin, int margin)
    {
        var plate = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        plate.AddThemeStyleboxOverride("panel", Skin(skin, margin));
        plate.AddChild(content);
        return plate;
    }

    public static Texture2D Image(string name) => GD.Load<Texture2D>($"res://assets/ui/{name}.png");

    /// <summary>assets/ui 裡的九宮格圖，已放大兩倍，四角各 16 像素。</summary>
    public static StyleBoxTexture Skin(string name, int marginX, int? marginY = null)
    {
        var box = new StyleBoxTexture { Texture = Image(name) };
        box.SetTextureMarginAll(16);
        (box.ContentMarginLeft, box.ContentMarginRight) = (marginX, marginX);
        (box.ContentMarginTop, box.ContentMarginBottom) = (marginY ?? marginX, marginY ?? marginX);
        return box;
    }

    /// <summary>手把與鍵盤的焦點：框在元件外圍的金框。</summary>
    public static StyleBoxTexture FocusFrame()
    {
        StyleBoxTexture box = Skin("focus", 0);
        box.SetExpandMarginAll(6);
        return box;
    }

    /// <summary>這間房裡誰贏過幾局，多的在前；還沒有人贏過時是空字串。</summary>
    public static string Tally(IEnumerable<(string Name, int Wins)> players, int most = 4)
    {
        string[] won = [.. players.Where(p => p.Wins > 0).OrderByDescending(p => p.Wins).Take(most).Select(p => $"{p.Name} {p.Wins} 勝")];
        return won.Length == 0 ? "" : "這間房：" + string.Join("、", won);
    }

    /// <summary>系列賽的累計氣運；打完最後一局就公布總冠軍，同分並列。還沒打過時是空字串。</summary>
    /// <param name="me">自己的名字；沒排進列出來的那幾個時，另外寫自己累計多少。</param>
    public static string Standings(SeriesInfo series, string me, int most = 4)
    {
        var (rounds, games, ranked) = series;
        if (rounds == 0 || ranked.Length == 0) return "";
        string List(IEnumerable<(string Name, int Score)> some) => string.Join("、", some.Select(p => $"{p.Name} {p.Score}"));
        string Mine(int listed) => ranked.Skip(listed).Where(p => p.Name == me).Select(p => $"；你 {p.Score}").FirstOrDefault("");
        if (rounds < games) return $"系列賽 {rounds}／{games} 局：{List(ranked.Take(Math.Max(most, 1)))}{Mine(Math.Max(most, 1))}";
        string[] champions = series.Champions;
        string rest = List(ranked.Skip(champions.Length).Take(most));
        return $"總冠軍 {string.Join("、", champions)}，{games} 局累計 {ranked[0].Score}{(rest == "" ? "" : $"　{rest}")}{Mine(champions.Length + most)}";
    }

    /// <summary>技能圖示，48x48。</summary>
    public static TextureRect SkillIcon(Profession p) => Picture(SkillTexture(p));

    public static AtlasTexture SkillTexture(Profession p) => new() { Atlas = Image("skills"), Region = new((int)p * 48, 0, 48, 48) };

    /// <summary>依整數倍放大的像素圖。</summary>
    public static TextureRect Picture(Texture2D texture, int scale = 1) => new()
    {
        Texture = texture,
        MouseFilter = Control.MouseFilterEnum.Ignore,
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        StretchMode = TextureRect.StretchModeEnum.Scale,
        CustomMinimumSize = texture.GetSize() * scale,
        SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter,
        SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
    };

    public static StyleBoxFlat Box(Color fill, int margin, Color? border = null)
    {
        var box = new StyleBoxFlat { BgColor = fill, BorderColor = border ?? Palette.Ink };
        box.SetBorderWidthAll(margin > 0 ? 3 : 0);
        box.SetContentMarginAll(margin);
        return box;
    }

    /// <summary>按鈕的輕重：主要行動、一般、設定類。</summary>
    public enum Look { Main, Dark, Quiet }

    /// <summary>名單一列的底色；自己那列襯金色。</summary>
    public static StyleBoxFlat RowBox(bool mine, int marginX, int marginY)
    {
        StyleBoxFlat box = Box(mine ? new Color(Palette.Gold, .35f) : Colors.Transparent, 0);
        (box.ContentMarginLeft, box.ContentMarginRight, box.ContentMarginTop, box.ContentMarginBottom) = (marginX, marginX, marginY, marginY);
        return box;
    }

    public static Button Button(string text, Action pressed)
    {
        // 觸控要傳得到外面的捲動清單，手指按在按鈕上也滑得動；滑動時引擎會取消這次按下
        var b = new Button { Text = text, CustomMinimumSize = new(220, 0), MouseFilter = Control.MouseFilterEnum.Pass };
        b.AddThemeFontSizeOverride("font_size", 36);
        b.AddThemeStyleboxOverride("focus", FocusFrame());
        b.AddThemeStyleboxOverride("disabled", Skin("button_disabled", 16, 12));
        b.AddThemeColorOverride("font_disabled_color", new Color(Palette.Paper, .7f));
        Dress(b, Look.Dark);
        b.Pressed += pressed;
        b.Pressed += () => Audio.Instance?.Play(Audio.Sound.Click);
        return b;
    }

    public static Button Dress(Button b, Look look)
    {
        string skin = look switch { Look.Main => "main", Look.Dark => "button", _ => "quiet" };
        foreach (string state in (string[])["normal", "hover", "pressed"])
            b.AddThemeStyleboxOverride(state, Skin(state == "normal" ? skin : $"{skin}_{state}", 16, 12));
        Color ink = look == Look.Quiet ? Palette.Ink : Palette.Paper;
        foreach (string state in (string[])["font_color", "font_hover_color", "font_pressed_color"]) b.AddThemeColorOverride(state, ink);
        // 焦點除了外框，字色也跟著變，手把操作時一眼就找得到
        b.AddThemeColorOverride("font_focus_color", look switch { Look.Main => Colors.White, Look.Dark => new("f0c860"), _ => Palette.Cinnabar });
        return b;
    }

    /// <summary>讓整塊牌子都能按：蓋一個透明按鈕在上面，指到時微微變深。</summary>
    public static Button Cover(PanelContainer plate, Action pressed)
    {
        var b = new Button();
        foreach (string state in (string[])["normal", "hover", "pressed"]) b.AddThemeStyleboxOverride(state, Box(state == "normal" ? Colors.Transparent : new Color(Palette.Ink, .1f), 0));
        // 左右多留一點，框線才不會壓到最外側的字
        StyleBoxTexture frame = FocusFrame();
        (frame.ExpandMarginLeft, frame.ExpandMarginRight) = (14, 14);
        b.AddThemeStyleboxOverride("focus", frame);
        b.Pressed += pressed;
        b.Pressed += () => Audio.Instance?.Play(Audio.Sound.Click);
        plate.AddChild(b);
        return b;
    }

    /// <summary>設定類的小按鈕。</summary>
    public static Button Small(string text, Action pressed)
    {
        Button b = Dress(Button(text, pressed), Look.Quiet);
        b.AddThemeFontSizeOverride("font_size", 24);
        return b;
    }

    /// <summary>一排分頁按鈕與它們的內容。每頁一樣大，切換時版面才不會跳動。</summary>
    public static (HBoxContainer Heads, TabContainer Pages) Tabs(params (string Name, Control Page)[] pages)
    {
        var stack = new TabContainer { TabsVisible = false, UseHiddenTabsForMinSize = true };
        stack.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        var group = new ButtonGroup();
        var heads = new List<Control>();
        foreach (var (name, page) in pages)
        {
            int at = heads.Count;
            stack.AddChild(page);
            Button head = Small(name, () => stack.CurrentTab = at);
            (head.ToggleMode, head.ButtonGroup, head.ButtonPressed, head.CustomMinimumSize) = (true, group, at == 0, new(160, 0));
            heads.Add(head);
        }
        return (Row([.. heads]), stack);
    }

    /// <summary>文字按鈕。沒有底板，才不會壓到標題的筆畫。</summary>
    public static Button Link(string text, Action pressed)
    {
        Button b = Small(text, pressed);
        b.CustomMinimumSize = default;
        foreach (string state in (string[])["normal", "hover", "pressed"])
        {
            b.AddThemeStyleboxOverride(state, RowBox(state != "normal", 6, 0));
            b.AddThemeColorOverride(state == "normal" ? "font_color" : $"font_{state}_color", Palette.Cinnabar);
        }
        b.AddThemeColorOverride("font_outline_color", Palette.Paper);
        b.AddThemeConstantOverride("outline_size", 8);
        return b;
    }

    public static string CountText(int players, bool teamed) => teamed ? $"分隊：{players / 2}對{players / 2}" : $"人數：{players} 人";
    public static string LengthText(int seconds) => seconds % 60 == 0 ? $"時間：{seconds / 60} 分鐘" : $"時間：{seconds} 秒";

    /// <summary>每按一次換下一段音量的按鈕。</summary>
    public static Button VolumeButton(string label, Func<float> get, Action<float> set)
    {
        Button b = null!;
        string Text() => get() == 0 ? $"{label}　關" : $"{label}　{get() * 100:0}%";
        b = Small("", () =>
        {
            float[] steps = [0, .2f, .4f, .6f, .8f, 1];
            set(get() >= .99f ? 0 : steps.First(s => s > get() + .01f));
            b.Text = Text();
        });
        b.Text = Text();
        return b;
    }

    /// <summary>開關震動，打開時震一下讓人知道多強。</summary>
    public static Button RumbleButton(string label, Settings settings)
    {
        string Text() => $"{label}：{(settings.Rumble ? "開" : "關")}";
        Button b = null!;
        b = Small("", () =>
        {
            PlayerInput.RumbleOn = settings.Rumble = !settings.Rumble;
            settings.Save();
            b.Text = Text();
            PlayerInput.Rumble(.6f, .2f);
        });
        b.Text = Text();
        return b;
    }

    public static Button[] SoundButtons(Settings settings) => [
        VolumeButton("音效", () => settings.SoundVolume, v => { settings.SoundVolume = v; settings.Save(); }),
        VolumeButton("音樂", () => settings.MusicVolume, v => { settings.MusicVolume = v; settings.Save(); })];

    public static Button[] ScreenButtons(Settings settings)
    {
        string ShakeText() => $"畫面震動：{(settings.Shake ? "開" : "關")}";
        Button shake = null!;
        shake = Small(ShakeText(), () => { MatchView.ShakeOn = settings.Shake = !settings.Shake; settings.Save(); shake.Text = ShakeText(); });
        // 手機一定是全螢幕
        return Handheld.Is ? [shake] : [Small("全螢幕", () => ToggleFullscreen(settings)), shake];
    }

    /// <param name="host">自訂按鍵要疊在誰上面。</param>
    public static Button[] ControlButtons(Node host, Settings settings)
    {
        // 手機接了手把才有按鍵可以改，那時用不到螢幕上的操作鈕
        Button keys = Handheld.Is && Input.GetConnectedJoypads().Count == 0
            ? Small("操作鈕", () => host.AddChild(new PadsMenu(settings)))
            : Small("自訂按鍵", () => host.AddChild(new ControlsMenu(settings)));
        return Handheld.Is ? [RumbleButton("手機震動", settings), keys] : [keys];
    }

    /// <summary>切換並記住，下次開遊戲沿用。</summary>
    public static void ToggleFullscreen(Settings settings)
    {
        // 以視窗的實際狀態為準，系統也可能自己改過
        settings.Fullscreen = DisplayServer.WindowGetMode() != DisplayServer.WindowMode.Fullscreen;
        ApplyFullscreen(settings);
        settings.Save();
    }

    public static void ApplyFullscreen(Settings settings) =>
        DisplayServer.WindowSetMode(settings.Fullscreen ? DisplayServer.WindowMode.Fullscreen : DisplayServer.WindowMode.Windowed);

    /// <summary>鋪滿畫面的選單，回傳紙牌裡的直排容器。</summary>
    /// <param name="opacity">小於 1 時不畫山水，改成壓暗底下的對局。</param>
    public static VBoxContainer Screen(Panel panel, float opacity = 1)
    {
        Backdrop(panel, opacity);
        var center = new CenterContainer();
        center.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        panel.AddChild(center);
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 16);
        center.AddChild(Plate(box, "plate", 26));
        return box;
    }

    /// <summary>輕輕跳兩下，讓人注意到。跳完才會再跳，不會越跳越高。</summary>
    public static void Hop(Control c)
    {
        const string busy = "hopping";
        if (c.HasMeta(busy)) return;
        c.SetMeta(busy, true);
        float rest = c.Position.Y;
        Tween hop = c.CreateTween();
        foreach (float height in (float[])[10, 5])
        {
            hop.TweenProperty(c, "position:y", rest - height, .1f).SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.Out);
            hop.TweenProperty(c, "position:y", rest, .1f).SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.In);
        }
        hop.TweenCallback(Callable.From(() => c.RemoveMeta(busy)));
    }

    /// <summary>
    /// 疊在另一頁上的頁面開啟時呼叫：底下那頁看不到，方向鍵也不能選到。
    /// 回傳關閉時要做的事，焦點會回到原本的按鈕。
    /// </summary>
    public static Action Cover(Control page)
    {
        Control? before = page.GetViewport().GuiGetFocusOwner();
        var below = page.GetParentOrNull<Control>();
        // 底下那頁自己也可能疊在別頁上，關閉後要回到原本的狀態
        var was = below?.FocusBehaviorRecursive ?? default;
        if (below != null) below.FocusBehaviorRecursive = Control.FocusBehaviorRecursiveEnum.Disabled;
        page.FocusBehaviorRecursive = Control.FocusBehaviorRecursiveEnum.Enabled;
        return () =>
        {
            page.QueueFree();
            if (below != null) below.FocusBehaviorRecursive = was;
            if (before == null) return;
            // 這一頁要到這一幀結束才真的拿掉，裡面的按鈕不能接焦點
            bool Usable(Control c) => GodotObject.IsInstanceValid(c) && c.IsInsideTree() && c.IsVisibleInTree() && !c.IsQueuedForDeletion() && c != page && !page.IsAncestorOf(c);
            if (Usable(before)) before.GrabFocus();
            // 底下那頁在這段時間換過內容，原本的按鈕已經不在或藏起來了；沒有焦點的話鍵盤與手把就動不了。
            // 不挑輸入欄，手機會因此彈出鍵盤
            else below?.FindChildren("*", "Button", true, false).OfType<Button>().FirstOrDefault(b => Usable(b) && !b.Disabled && b.FocusMode == Control.FocusModeEnum.All)?.GrabFocus();
        };
    }

    /// <summary>讓面板鋪滿畫面並畫上底圖。</summary>
    public static void Backdrop(Panel panel, float opacity = 1)
    {
        panel.AddThemeStyleboxOverride("panel", Box(opacity < 1 ? new Color(Palette.Ink, .6f) : Palette.Paper, 0));
        panel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        if (opacity >= 1) panel.AddChild(new InkBackdrop());
    }

    /// <summary>捲動條：淺色的軌、深色的把手。引擎預設的配色在紙上正好相反，看起來像已經捲到底。</summary>
    public static void DressScrollBars()
    {
        Theme theme = ThemeDB.GetDefaultTheme();
        foreach (var (part, fill) in ((string, Color)[])[("scroll", new(Palette.Ink, .15f)), ("scroll_focus", new(Palette.Ink, .15f)),
            ("grabber", Palette.InkSoft), ("grabber_highlight", Palette.Cinnabar), ("grabber_pressed", Palette.Cinnabar)])
        {
            StyleBoxFlat box = Box(fill, 0);
            // 寬度由內距撐開，左右各一半
            box.SetContentMarginAll(4);
            theme.SetStylebox(part, "VScrollBar", box);
        }
    }

    /// <summary>改用鍵盤或手把時收起滑鼠指標，不要停在場上擋視線；一動滑鼠就回來。</summary>
    public static void MindPointer(InputEvent e)
    {
        if (e is InputEventMouseMotion or InputEventMouseButton) Input.MouseMode = Input.MouseModeEnum.Visible;
        else if (e is InputEventKey { Pressed: true } or InputEventJoypadButton { Pressed: true } or InputEventJoypadMotion { AxisValue: > .5f or < -.5f }) Input.MouseMode = Input.MouseModeEnum.Hidden;
    }

    /// <summary>同一排的按鈕左右相連。只靠位置判斷的話，按右常會跳到上面那一排。</summary>
    private static void Chain(HBoxContainer row)
    {
        Button[] all = [.. row.GetChildren().OfType<Button>()];
        foreach (var (left, right) in all.Zip(all.Skip(1))) (left.FocusNeighborRight, right.FocusNeighborLeft) = (left.GetPathTo(right), right.GetPathTo(left));
    }

    public static HBoxContainer Row(params Control[] items)
    {
        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        row.AddThemeConstantOverride("separation", 16);
        foreach (Control item in items) row.AddChild(item);
        row.Ready += () => Chain(row);
        return row;
    }

    public static LineEdit Field(string text, int maxLength, Action<string> changed)
    {
        var field = new LineEdit { Text = text, MaxLength = maxLength, CustomMinimumSize = new(240, 0) };
        field.AddThemeFontSizeOverride("font_size", 24);
        field.AddThemeColorOverride("font_color", Palette.Ink);
        field.AddThemeColorOverride("font_placeholder_color", new Color(Palette.InkSoft, .6f));
        field.AddThemeColorOverride("caret_color", Palette.Cinnabar);
        field.AddThemeStyleboxOverride("normal", Skin("inset", 14, 10));
        field.AddThemeStyleboxOverride("focus", FocusFrame());
        field.TextChanged += t => changed(t);
        return field;
    }
}

/// <summary>選單底圖：水墨山水與緩緩飄落的爆竹紙屑。</summary>
public partial class InkBackdrop : Control
{
    private const int Scraps = 26;
    private readonly Texture2D _scene = GD.Load<Texture2D>("res://assets/backgrounds/ink_mountains.png");
    private float _time;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    public override void _Process(double delta)
    {
        _time += (float)delta;
        QueueRedraw();
    }

    public override void _Draw()
    {
        // 等比放大到鋪滿，貼齊底部，寬螢幕只裁掉天空
        Vector2 size = _scene.GetSize() * Mathf.Max(Size.X / _scene.GetWidth(), Size.Y / _scene.GetHeight());
        DrawTextureRect(_scene, new Rect2((Size.X - size.X) / 2, Size.Y - size.Y, size), false);
        for (int i = 0; i < Scraps; i++)
        {
            // 每片的位置只由編號與時間決定，不必保存狀態
            float seed = Mathf.PosMod(i * .618f, 1), speed = 26 + seed * 34;
            float y = Mathf.PosMod(_time * speed + i * 97, Size.Y + 20) - 10;
            float x = Mathf.PosMod(seed * Size.X + _time * 9 + Mathf.Sin(_time * 1.3f + i) * 18, Size.X);
            float width = 2 + 6 * Mathf.Abs(Mathf.Cos(_time * (1.5f + seed) + i));
            DrawRect(new Rect2(new Vector2(x, y).Snapped(Vector2.One * 2), new Vector2(width, 6).Snapped(Vector2.One * 2)),
                new Color(i % 5 == 0 ? Palette.Gold : Palette.Cinnabar, .7f));
        }
    }
}
