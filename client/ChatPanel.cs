using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>連線時的打字聊天：按 Enter 打字，再按一次送出，Esc 取消。大廳與對局共用同一份，換畫面時紀錄還在。打字時可以把某個人的話關掉，離開房間前都有效。</summary>
/// <param name="blocked">現在有別的選單在用 Enter。</param>
/// <param name="quiet">喊話鍵現在歸別人管，像是大廳裡正在練習。</param>
/// <param name="dock">貼齊哪一塊的底邊，太高時改從頂邊往下長；沒有則放在對局左上角的狀態牌下面，不蓋住地面上的人。</param>
public partial class ChatPanel(NetSession session, Func<bool> blocked, Func<bool> quiet, Func<Rect2?> dock) : CanvasLayer
{
    private const int KeptLines = 40, RecentLines = 5, OpenLines = 9;
    /// <summary>新訊息沒在打字時停留的秒數，最後一段淡出。</summary>
    private const float Stay = 9, Fade = 1;
    private const int PanelWidth = 400, BelowStatus = 182;
    /// <summary>最多列出最近說過話的幾個人。</summary>
    private const int Speakers = 4;
    private readonly List<(RichTextLabel Label, float Since, string Name)> _lines = [];
    /// <summary>說過話的其他人，最近的在前。</summary>
    private readonly List<string> _speakers = [];
    private readonly HashSet<string> _muted = [];
    private readonly HFlowContainer _people = new() { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
    private readonly ChatLimit _limit = new(ChatLimit.ClientSeconds);
    private readonly VBoxContainer _box = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly VBoxContainer _root = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private LineEdit _field = null!;
    private PanelContainer _entry = null!, _log = null!;
    private readonly StyleBoxFlat _ink = Ui.Box(Palette.Ink, 0);
    private Control? _before;
    private float _time;

    /// <summary>剛收到的話，供畫面在說話的人頭上冒出氣泡。</summary>
    public event Action<ChatLine>? Heard;

    public ChatPanel() : this(new(), () => false, () => false, () => null) { }

    public bool Typing => _entry.Visible;

    public override void _Ready()
    {
        // 蓋在對局介面、大廳與結算上面
        Layer = 5;
        _root.AddThemeConstantOverride("separation", 6);
        AddChild(_root);

        _box.AddThemeConstantOverride("separation", 2);
        _log = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
        StyleBoxFlat ink = _ink;
        (ink.ContentMarginLeft, ink.ContentMarginRight, ink.ContentMarginTop, ink.ContentMarginBottom) = (12, 12, 6, 8);
        _log.AddThemeStyleboxOverride("panel", ink);
        _log.AddChild(_box);
        _root.AddChild(_log);

        _root.AddChild(_people);

        _field = Ui.Field("", Chat.MaxLength, _ => { });
        _field.PlaceholderText = Handheld.Is ? "說點什麼" : "說點什麼，Enter 送出";
        _field.TextSubmitted += Submit;
        _field.FocusExited += () => Close(false);
        _entry = new PanelContainer { Visible = false };
        _entry.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        _entry.AddChild(_field);
        _root.AddChild(_entry);
    }

    public override void _ExitTree() => PlayerInput.Typing = false;

    public override void _Input(InputEvent e)
    {
        // 點到別的地方就當作不說了；對局裡沒有別的東西會搶走焦點，要自己看
        if (Typing && e is InputEventScreenTouch { Pressed: true } touch && !_entry.GetGlobalRect().HasPoint(touch.Position) && !(_people.Visible && _people.GetGlobalRect().HasPoint(touch.Position))) { Close(true); return; }
        if (e is not InputEventKey { Pressed: true, Echo: false } key) return;
        if (Typing)
        {
            if (key.Keycode != Key.Escape) return;
            Close(true);
        }
        // 別的輸入框正在用時不搶；送出由輸入框自己判斷，選字中的 Enter 才不會被當成送出
        else if (key.Keycode is not (Key.Enter or Key.KpEnter) || key.AltPressed || blocked() || GetViewport().GuiGetFocusOwner() is LineEdit || !Open()) return;
        GetViewport().SetInputAsHandled();
    }

    /// <returns>還沒連上時為 false。</returns>
    public bool Open()
    {
        if (Typing || session.Client.State is not (NetState.Lobby or NetState.Playing)) return false;
        _before = GetViewport().GuiGetFocusOwner();
        _entry.Visible = PlayerInput.Typing = true;
        ListPeople();
        _field.Edit();
        return true;
    }

    /// <summary>大廳與結算沒有人可以冒泡泡，觀戰的人又不在場上，喊話就當成聊天送出。</summary>
    /// <returns>有沒有送出；說得太快時跟打字一樣說一聲，不然按了沒反應會以為壞了。</returns>
    public bool Shout(int line)
    {
        if (session.Client.State is not (NetState.Lobby or NetState.Playing)) return false;
        if (!_limit.TryUse()) { Notice("說得太快了，等一下再喊"); return false; }
        session.Client.Chat(Shouts.Lines[line]);
        return true;
    }

    private void Submit(string text)
    {
        text = Chat.Clean(text);
        if (text != "")
        {
            // 太快時留著打好的字，等一下再按就好
            if (!_limit.TryUse()) { Notice("說得太快了，等一下再送"); _field.CallDeferred(LineEdit.MethodName.Edit); return; }
            session.Client.Chat(text);
        }
        Close(true);
    }

    private void Close(bool restore)
    {
        if (!Typing) return;
        _entry.Visible = _people.Visible = false;
        _field.Clear();
        _field.ReleaseFocus();
        PlayerInput.Typing = false;
        if (restore && IsInstanceValid(_before) && _before!.IsVisibleInTree()) _before.GrabFocus();
        _before = null;
    }

    private void ListPeople()
    {
        foreach (Node child in _people.GetChildren()) { _people.RemoveChild(child); child.QueueFree(); }
        // 關掉的人排在後面也要列出來，才能再打開
        foreach (string name in _speakers.Take(Speakers).Union(_muted))
        {
            Button b = Ui.Small($"{(_muted.Contains(name) ? "再看" : "不看")} {name}", () => Mute(name));
            b.CustomMinimumSize = Vector2.Zero;
            // 按了還能繼續打字
            b.FocusMode = Control.FocusModeEnum.None;
            _people.AddChild(b);
        }
        // 手機打字慢，大廳與結算又沒有「喊」的按鈕，觀戰也是
        if (Handheld.Is && (dock() != null || session.Client.Watching))
        {
            foreach (int line in PlayerInput.Phrases)
            {
                Button b = Ui.Small(Shouts.Lines[line], () => { if (Shout(line)) Close(true); });
                b.CustomMinimumSize = Vector2.Zero;
                b.FocusMode = Control.FocusModeEnum.None;
                _people.AddChild(b);
            }
        }
        _people.Visible = _people.GetChildCount() > 0;
    }

    private void Mute(string name)
    {
        if (_muted.Remove(name)) Notice($"會再看到 {name} 說的話");
        else
        {
            _muted.Add(name);
            foreach (var line in _lines.Where(l => l.Name == name)) line.Label.QueueFree();
            _lines.RemoveAll(l => l.Name == name);
            Notice($"不再顯示 {name} 說的話");
        }
        ListPeople();
    }

    /// <summary>觀戰時跟著的是別人，不算自己。</summary>
    private bool Mine(int seat) => session.Client is var c && (c.State == NetState.Lobby ? c.Lobby?.LocalSeat == seat : !c.Watching && c.LocalId == seat);

    private void Notice(string text) => Add(text, Palette.Gold);

    private RichTextLabel Add(string text, Color color, string name = "")
    {
        var label = new RichTextLabel { FitContent = true, ScrollActive = false, BbcodeEnabled = false, MouseFilter = Control.MouseFilterEnum.Ignore, CustomMinimumSize = new(PanelWidth - 24, 0) };
        label.AddThemeFontSizeOverride("normal_font_size", 24);
        label.AddThemeConstantOverride("line_separation", 0);
        label.PushColor(color);
        label.AddText(text);
        label.Pop();
        _lines.Add((label, _time, name));
        _box.AddChild(label);
        if (_lines.Count > KeptLines) { _lines[0].Label.QueueFree(); _lines.RemoveAt(0); }
        return label;
    }

    public override void _Process(double delta)
    {
        _time += (float)delta;
        _limit.Advance(delta);
        Rect2? area = dock();
        if (area != null && !blocked() && !quiet() && GetViewport().GuiGetFocusOwner() is not LineEdit && PlayerInput.Shouted() is { } said) Shout(said);
        foreach (ChatLine line in session.Client.TakeChat())
        {
            if (line.Seat == ChatLine.Server) { Notice(line.Text); continue; }
            if (_muted.Contains(line.Name)) continue;
            if (!Mine(line.Seat) && _speakers.FirstOrDefault() != line.Name)
            {
                _speakers.Remove(line.Name);
                _speakers.Insert(0, line.Name);
                if (Typing) ListPeople();
            }
            // 觀戰的人不在場上，用玩家的顏色會被當成別人
            bool aside = area == null && session.Client.Current?.Players.Any(p => p.Name == line.Name) == false;
            RichTextLabel label = Add($"{line.Name}{(aside ? "（觀戰）" : "")}：", aside ? Palette.PaperShade : Palette.Players[line.Seat % Palette.Players.Count].Lightened(.35f), line.Name);
            label.PushColor(Palette.Paper);
            label.AddText(line.Text);
            label.Pop();
            Heard?.Invoke(line);
            // 場上的人喊話有自己的聲音，只補大廳、結算與觀戰的人喊的
            if ((area != null || aside) && Shouts.Of(line.Text) is { } known) Audio.Instance?.Shout(known);
        }
        bool any = false;
        // 地方窄的時候字要提早換行，不然會把整塊撐回原來的寬度
        var wide = new Vector2(Mathf.Min(PanelWidth, area?.Size.X ?? PanelWidth) - 24, 0);
        for (int i = 0; i < _lines.Count; i++)
        {
            var (label, since, _) = _lines[i];
            if (label.CustomMinimumSize != wide) label.CustomMinimumSize = wide;
            float left = since + Stay - _time;
            int fromEnd = _lines.Count - i;
            label.Visible = Typing ? fromEnd <= OpenLines : fromEnd <= RecentLines && left > 0;
            label.Modulate = new(1, 1, 1, Typing ? 1 : Mathf.Clamp(left / Fade, 0, 1));
            any |= label.Visible;
        }
        _log.Visible = any;
        Vector2 size = new(area?.Size.X ?? PanelWidth, _root.GetCombinedMinimumSize().Y);
        _root.Size = size;
        _root.Position = area is { } a ? new(a.Position.X, Mathf.Max(a.Position.Y, a.End.Y - size.Y)) : new(16 + Handheld.SafeSides(GetViewport()).Left, BelowStatus);
        // 疊在選單的字上面要不透明才看得清楚；對局中透一點，才看得到後面的人
        _ink.BgColor = new(Palette.Ink, area == null ? .78f : 1);
    }
}
