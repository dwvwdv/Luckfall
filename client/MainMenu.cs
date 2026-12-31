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
    private Button? _update, _invite;
    /// <summary>剪貼簿裡朋友的邀請、好友代碼或場地，整段原文。</summary>
    private string _clip = "", _clipAbout = "";
    private Button _match = null!;
    private string _matchmaking = "線上配對";
    private int _waiting = -1;
    /// <summary>上次從這裡進了哪一頁，返回時選取框停在原處。</summary>
    private static int _last;

    public event Action? SoloRequested, OnlineRequested, MatchmakingRequested;
    /// <summary>要去朋友的房間：房號與伺服器網址。</summary>
    public event Action<string, string>? InviteAccepted;
    /// <summary>要用朋友畫的場地打一場單機。</summary>
    public event Action<ArenaMap>? ArenaAccepted;
    /// <summary>要加朋友為好友：代碼與伺服器網址。</summary>
    public event Action<string, string>? FriendAccepted;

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

        var me = new MyPlate(settings);
        me.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomLeft, LayoutPresetMode.Minsize, 20);
        me.OffsetLeft = me.OffsetRight = notch + Scroll + 40;
        me.GrowVertical = GrowDirection.Begin;
        AddChild(me);

        var left = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        left.AddThemeConstantOverride("separation", 14);
        left.SetAnchorsAndOffsetsPreset(LayoutPreset.LeftWide);
        (left.OffsetLeft, left.OffsetRight) = (notch + 12, notch + Scroll - 12);
        AddChild(left);
        left.AddChild(Ui.Picture(Ui.Image("title")));
        Festival? feast = Festival.On(DateOnly.FromDateTime(DateTime.Now));
        left.AddChild(_slogan = Slogan(feast?.Greeting ?? "沒有死亡，只有誰的運氣更好"));
        if (feast != null) _slogan.LabelSettings.FontColor = Palette.Cinnabar;
        const string goal = "時間到時，氣運最多的人贏";
        left.AddChild(_about = Slogan(goal));
        _about.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        Button solo = Entry(Ui.Dress(Ui.Button("單機對戰", () => Go(SoloRequested)), Ui.Look.Main), new Trail() is { Passed: > 0 } trail ? $"闖關走到第 {trail.Passed + 1} 關，還有 {trail.Incense} 炷香" : Handheld.Is ? "選好職業與場地，和電腦打一場" : "和電腦打，或最多四人用同一台玩");
        left.AddChild(solo);
        // 遊戲閃退或不小心離開，再打開時不必自己想起來要去哪一頁
        const string back = "（沒打完）", away = "剛才的對局由電腦代打，現在還能回去";
        ResumeFile? unfinished = ResumeFile.Load();
        if (unfinished is { Direct: false }) _matchmaking += back;
        Button match = _match = Entry(Ui.Button(_matchmaking, () => Go(MatchmakingRequested)), unfinished is { Direct: false } ? away : "自動找對手，或用房號約朋友");
        Button online = Entry(Ui.Button(unfinished is { Direct: true } ? $"連線對戰{back}" : "連線對戰", () => Go(OnlineRequested)), unfinished is { Direct: true } ? away : "自己開房，或加入朋友的房間");
        if (unfinished != null) _last = unfinished.Direct ? 2 : 1;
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
        me.Press.FocusEntered += () => _about.Text = "換顏色與跟班";
        me.Press.MouseEntered += () => _about.Text = "換顏色與跟班";
        pages[_last].GrabFocus();
        LookAtClip();
        LookAgain();
        if (settings.Seen == Updater.Version) return;
        if (News.Latest is { } latest && latest.Since(settings.Seen)) AddChild(new NewsMenu(latest));
        settings.Seen = Updater.Version;
        settings.Save();
    }

    public override void _Notification(int what)
    {
        // 切出去複製了邀請再切回來
        if (what != NotificationWMWindowFocusIn || !IsNodeReady()) return;
        LookAtClip();
        LookAgain();
    }

    /// <summary>安卓只讓正在前面的程式讀剪貼簿，剛打開或剛切回來的瞬間可能還讀不到，稍後再看一次。</summary>
    private void LookAgain()
    {
        if (Handheld.Is) GetTree().CreateTimer(.8).Timeout += LookAtClip;
    }

    /// <summary>複製了朋友傳來的東西再打開遊戲，按一下就到他的房間、加他好友或玩他畫的場地，不必知道要貼在哪裡。</summary>
    private void LookAtClip()
    {
        if (!IsInsideTree() || InviteClip.Look(any: true) is not { } text || text == _clip) return;
        if (Understand(text) is not var (words, about, accept)) return;
        (_clip, _clipAbout) = (text, about);
        _invite?.QueueFree();
        _invite = Offer(words, about, () =>
        {
            settings.Save();
            InviteClip.Finish(_clip);
            accept();
        });
        Ui.Dress(_invite, Ui.Look.Main);
        Arrange();
    }

    /// <summary>按鈕上的字、標題下的說明，以及按下去要做的事。</summary>
    private (string Words, string About, Action Accept)? Understand(string text)
    {
        bool linked = InviteClip.Linked;
        // 按下去會換到邀請裡寫的伺服器，要讓人看得出是哪一台，別人做的假邀請才騙不了人
        if (FriendCode.Parse(text) is var (code, home) && AccountFile.Clean(home) is { } there)
            return ($"加好友 {code}", $"{(linked ? "你點了朋友的連結" : "剪貼簿裡有朋友的代碼")}，在 {AccountFile.Show(there)}", () => FriendAccepted?.Invoke(code, there));
        if (RoomInvite.Parse(text) is var (room, server) && AccountFile.Clean(server) is { } url)
            return ($"加入房號 {room}", $"{(linked ? "你點了朋友的邀請" : "剪貼簿裡有朋友的邀請")}，在 {AccountFile.Show(url)}", () => InviteAccepted?.Invoke(room, url));
        // 還沒畫完的場地不能玩；要改的人會去編輯器貼上
        if (ArenaGift.Parse(text) is { } draft && ArenaCheck.Run(draft).Count == 0)
            return ($"玩場地「{draft.Shown}」", "剪貼簿裡有朋友畫的場地", () => ArenaAccepted?.Invoke(draft.Build()));
        return null;
    }

    /// <summary>有人在等的時候直接寫在按鈕上，不必進去看才知道現在打得成。</summary>
    private int _frames;

    public override void _Process(double delta)
    {
        // 安卓的自動測試看到這一行才開始點；剛開機的模擬器有時一格要十幾秒，固定等幾秒不可靠
        if (Handheld.Is && ++_frames == 10) GD.Print("MENU_SHOWN");
        if (_waiting == FriendWatch.Waiting) return;
        _waiting = FriendWatch.Waiting;
        _match.Text = _waiting > 0 ? $"線上配對（{_waiting} 人在等）" : _matchmaking;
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
        _update = Offer(text, why == "" ? "下載後會自動重新開啟" : why, pressed);
        Arrange();
        if (why != "" && _invite == null) _about.Text = why;
    }

    public void ClearUpdate()
    {
        _update?.QueueFree();
        _update = null;
        Arrange();
    }

    /// <summary>標題底下的按鈕，選到時說明是什麼。</summary>
    private Button Offer(string text, string about, Action pressed)
    {
        Button b = Entry(Ui.Small(text, pressed), about);
        _slogan.AddSibling(b);
        return b;
    }

    /// <summary>標題底下多了按鈕就拿掉標語、排緊一點，才放得進 720。</summary>
    private void Arrange()
    {
        bool more = _update != null || _invite != null;
        _slogan.Visible = !more;
        // 兩個都有時連說明也放不下
        _about.Visible = _update == null || _invite == null;
        ((VBoxContainer)_slogan.GetParent()).AddThemeConstantOverride("separation", more ? 8 : 14);
        if (_invite != null) _about.Text = _clipAbout;
    }

    private void Go(Action? action)
    {
        settings.Save();
        // 看到了卻去做別的事，回來時不再提；去「線上配對」還是會先填好
        if (_clip != "" && action != MatchmakingRequested) InviteClip.Finish(_clip);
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

/// <summary>設定，疊在主頁或暫停選單上。</summary>
public partial class OptionsMenu(Settings settings) : Panel
{
    private Action _close = null!;

    public OptionsMenu() : this(new()) { }

    public override void _Ready()
    {
        _close = Ui.Cover(this);
        VBoxContainer box = Ui.Screen(this, .6f);
        box.AddChild(Ui.Centered("設定", 48, Palette.Cinnabar));
        Button[] sounds = Ui.SoundButtons(settings);
        var rows = new GridContainer { Columns = 2, SizeFlagsHorizontal = SizeFlags.ShrinkCenter };
        rows.AddThemeConstantOverride("h_separation", 28);
        rows.AddThemeConstantOverride("v_separation", 14);
        box.AddChild(rows);
        Group("聲音", sounds);
        Group("畫面", [.. Ui.ScreenButtons(settings), .. Handheld.Is ? (Button[])[PowerButton()] : []]);
        Group("操作", [.. Ui.ControlButtons(this, settings), Ui.Small("喊話", () => AddChild(new ShoutMenu(settings)))]);
        Group("說明", [Ui.Small("玩法說明", () => AddChild(new RulesMenu())), Ui.Small("授權", () => AddChild(new LicenseMenu()))]);
        box.AddChild(Ui.Row(Ui.Button("完成", () => _close())));
        sounds[0].GrabFocus();

        void Group(string name, Button[] buttons)
        {
            Label title = Ui.Text(name, 36, Palette.Ink);
            title.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            rows.AddChild(title);
            foreach (Button button in buttons) button.CustomMinimumSize = new(200, 0);
            HBoxContainer line = Ui.Row(buttons);
            line.Alignment = BoxContainer.AlignmentMode.Begin;
            rows.AddChild(line);
        }
    }

    private Button PowerButton()
    {
        string Text() => $"省電：{(settings.Saver ? "開" : "關")}";
        Button power = null!;
        power = Ui.Small(Text(), () =>
        {
            Handheld.SavePower(settings.Saver = !settings.Saver);
            settings.Save();
            power.Text = Text();
        });
        return power;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!PlayerInput.IsBack(e)) return;
        GetViewport().SetInputAsHandled();
        _close();
    }
}
