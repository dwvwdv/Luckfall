using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>主頁：左邊是展開的紙卷與主要行動，右邊是電腦正在打的一場對局。</summary>
public partial class MainMenu(Settings settings) : Panel
{
    /// <summary>紙卷寬度。</summary>
    private const int Scroll = 472;
    private const int ButtonWidth = 368;
    private Label _slogan = null!, _about = null!;
    private Button? _update;
    private Button _match = null!;
    private int _waiting = -1;
    /// <summary>上次從這裡進了哪一頁，返回時選取框停在原處。</summary>
    private static int _last;

    public event Action? SoloRequested, OnlineRequested, MatchmakingRequested;

    public MainMenu() : this(new()) { }

    public override void _Ready()
    {
        AddThemeStyleboxOverride("panel", Ui.Box(Palette.Ink, 0));
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        // 瀏海在左邊時整張紙卷往右長，字才不會被蓋住
        float notch = Handheld.SafeSides(GetViewport()).Left;
        // 對局從紙卷毛邊底下開始，毛邊之間才不會露底
        var stage = new Showcase();
        stage.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        stage.OffsetLeft = notch + Scroll - 24;
        AddChild(stage);
        var paper = new PaperScroll { ClipContents = false };
        paper.SetAnchorsAndOffsetsPreset(LayoutPreset.LeftWide);
        paper.OffsetRight = notch + Scroll;
        AddChild(paper);

        PanelContainer errands = Errands.Card();
        errands.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomRight, LayoutPresetMode.Minsize, 20);
        (errands.GrowHorizontal, errands.GrowVertical) = (GrowDirection.Begin, GrowDirection.Begin);
        AddChild(errands);

        var left = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        left.AddThemeConstantOverride("separation", 14);
        left.SetAnchorsAndOffsetsPreset(LayoutPreset.LeftWide);
        (left.OffsetLeft, left.OffsetRight) = (notch + 12, notch + Scroll - 12);
        AddChild(left);
        left.AddChild(Ui.Picture(Ui.Image("title")));
        left.AddChild(_slogan = Slogan("沒有死亡，只有誰的運氣更好"));
        const string goal = "時間到時，氣運最多的人贏";
        left.AddChild(_about = Slogan(goal));
        _about.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        Button solo = Entry(Ui.Dress(Ui.Button("單機對戰", () => Go(SoloRequested)), Ui.Look.Main), new Trail() is { Passed: > 0 } trail ? $"闖關走到第 {trail.Passed + 1} 關，還有 {trail.Incense} 炷香" : Handheld.Is ? "選好職業與場地，和電腦打一場" : "和電腦打，或最多四人用同一台玩");
        left.AddChild(solo);
        Button match = _match = Entry(Ui.Button("線上配對", () => Go(MatchmakingRequested)), "自動找對手，或用房號約朋友");
        Button online = Entry(Ui.Button("連線對戰", () => Go(OnlineRequested)), "自己開房，或加入朋友的房間");
        left.AddChild(match);
        left.AddChild(online);
        Button[] pages = [solo, match, online];
        foreach (Button page in pages) page.Pressed += () => _last = System.Array.IndexOf(pages, page);
        HBoxContainer more = Ui.Row(
            Entry(Ui.Small("設定", () => AddChild(new OptionsMenu(settings))), Handheld.Is ? "音量與震動" : "音量、全螢幕與自訂按鍵"),
            Entry(Ui.Small("玩法", () => AddChild(new RulesMenu())), "規則，還有職業與機關的示範"),
            Entry(Ui.Small("稱號簿", () => AddChild(new TitleBook(settings))), "生涯成績，與得過哪些稱號"),
            Entry(Ui.Small("離開", () => GetTree().Quit()), goal));
        more.AddThemeConstantOverride("separation", 8);
        // 四個排成和上面的按鈕一樣寬，字多的那個寬一點
        foreach (Button b in more.GetChildren().Cast<Button>()) b.CustomMinimumSize = new((ButtonWidth - 24 - 24) / 4 + (b.Text.Length > 2 ? 24 : 0), 0);
        left.AddChild(more);

        // 版本不同不能連線，要讓朋友對得起來
        Control version = News.Latest is { } news
            ? Ui.Link($"版本 {Updater.Version}　看新東西", () => AddChild(new NewsMenu(news)))
            : Ui.Text($"版本 {Updater.Version}", 24, Palette.InkSoft, Palette.Paper);
        version.Position = new(notch + (News.Latest == null ? 16 : 10), 8);
        AddChild(version);
        pages[_last].GrabFocus();
        if (settings.Seen == Updater.Version) return;
        if (News.Latest is { } latest && latest.Since(settings.Seen)) AddChild(new NewsMenu(latest));
        settings.Seen = Updater.Version;
        settings.Save();
    }

    /// <summary>有人在等的時候直接寫在按鈕上，不必進去看才知道現在打得成。</summary>
    public override void _Process(double delta)
    {
        if (_waiting == FriendWatch.Waiting) return;
        _waiting = FriendWatch.Waiting;
        _match.Text = _waiting > 0 ? $"線上配對（{_waiting} 人在等）" : "線上配對";
    }

    /// <summary>選到或指到時才在標題下說明，不必多占一行。</summary>
    private Button Entry(Button b, string text)
    {
        b.FocusEntered += () => _about.Text = text;
        b.MouseEntered += () => _about.Text = text;
        b.CustomMinimumSize = new(ButtonWidth, 0);
        b.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        return b;
    }

    /// <summary>在標題下放一個更新按鈕，取代那裡的標語。</summary>
    /// <param name="why">為什麼沒有自動更新；空白就不說明。</param>
    public void ShowUpdate(string text, string why, Action pressed)
    {
        ClearUpdate();
        _update = Ui.Small(text, pressed);
        (_update.CustomMinimumSize, _update.SizeFlagsHorizontal) = (new(ButtonWidth, 0), SizeFlags.ShrinkCenter);
        _update.FocusEntered += Explain;
        _update.MouseEntered += Explain;
        _slogan.AddSibling(_update);
        _slogan.Visible = false;
        // 多了按鈕和一行說明，排緊一點才放得進 720
        ((VBoxContainer)_slogan.GetParent()).AddThemeConstantOverride("separation", 8);
        if (why != "") Explain();
        void Explain() => _about.Text = why == "" ? "下載後會自動重新開啟" : why;
    }

    public void ClearUpdate()
    {
        _update?.QueueFree();
        _update = null;
        _slogan.Visible = true;
        ((VBoxContainer)_slogan.GetParent()).AddThemeConstantOverride("separation", 14);
    }

    private void Go(Action? action)
    {
        settings.Save();
        action?.Invoke();
    }

    private static Label Slogan(string text)
    {
        Label label = Ui.Text(text, 24, Palette.Ink, Palette.Paper);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        return label;
    }

    /// <summary>鋪著水墨山水的紙卷，右緣是乾筆刷出來的毛邊。</summary>
    private partial class PaperScroll : Control
    {
        private const int Band = 8, Pixel = 4;
        private readonly Texture2D _scene = GD.Load<Texture2D>("res://assets/backgrounds/ink_mountains.png");

        public override void _Ready() => MouseFilter = MouseFilterEnum.Ignore;

        public override void _Draw()
        {
            // 固定的亂數，重畫時毛邊不會跳動
            var random = new Random(8);
            float shrink = _scene.GetHeight() / Size.Y;
            float swell = 0;
            for (int y = 0; y < Size.Y; y += Band)
            {
                swell = Mathf.Clamp(swell + (float)random.NextDouble() * 2 - 1, -2.5f, 2.5f);
                float edge = Size.X + Mathf.Round(swell + (float)random.NextDouble() * 2) * Pixel;
                var strip = new Rect2(0, y, edge, Band);
                DrawTextureRectRegion(_scene, strip, new Rect2(strip.Position * shrink, strip.Size * shrink));
                DrawRect(new Rect2(edge, y, (2 + random.Next(3)) * Pixel, Band), Palette.Ink);
                if (random.Next(3) == 0) DrawRect(new Rect2(edge + 6 * Pixel, y, (1 + random.Next(4)) * Pixel, Pixel), Palette.Ink);
            }
        }
    }
}

/// <summary>主頁的設定，疊在主頁上。</summary>
public partial class OptionsMenu(Settings settings) : Panel
{
    private Action _close = null!;

    public OptionsMenu() : this(new()) { }

    public override void _Ready()
    {
        _close = Ui.Cover(this);
        VBoxContainer box = Ui.Screen(this, .6f);
        box.AddChild(Ui.Centered("設定", 48, Palette.Cinnabar));
        HBoxContainer options = Ui.OptionsRow(this, settings);
        box.AddChild(options);
        HBoxContainer more = Ui.Row(Ui.Button("完成", () => _close()), Ui.Small("喊話", () => AddChild(new ShoutMenu(settings))), Ui.Small("授權", () => AddChild(new LicenseMenu())));
        if (Handheld.Is)
        {
            string Hand() => $"慣用手：{(settings.Lefty ? "左" : "右")}";
            Button hand = null!;
            hand = Ui.Small(Hand(), () =>
            {
                TouchPad.Lefty = settings.Lefty = !settings.Lefty;
                settings.Save();
                hand.Text = Hand();
            });
            more.AddChild(hand);
            more.MoveChild(hand, 1);
        }
        box.AddChild(more);
        options.GetChild<Button>(0).GrabFocus();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!e.IsActionPressed(PlayerInput.Menu)) return;
        GetViewport().SetInputAsHandled();
        _close();
    }
}
