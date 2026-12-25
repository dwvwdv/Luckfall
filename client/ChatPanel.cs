using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>連線時的打字聊天：按 Enter 打字，再按一次送出，Esc 取消。大廳與對局共用同一份，換畫面時紀錄還在。</summary>
/// <param name="blocked">現在有別的選單在用 Enter。</param>
/// <param name="dock">貼齊哪一塊的底邊；沒有則放在對局左上角的狀態牌下面，不蓋住地面上的人。</param>
public partial class ChatPanel(NetSession session, Func<bool> blocked, Func<Rect2?> dock) : CanvasLayer
{
    private const int KeptLines = 40, RecentLines = 5, OpenLines = 9;
    /// <summary>新訊息沒在打字時停留的秒數，最後一段淡出。</summary>
    private const float Stay = 9, Fade = 1;
    private const int PanelWidth = 400, BelowStatus = 182;
    private readonly List<(RichTextLabel Label, float Since)> _lines = [];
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

    public ChatPanel() : this(new(), () => false, () => null) { }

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

        _field = Ui.Field("", Chat.MaxLength, _ => { });
        _field.PlaceholderText = "說點什麼，Enter 送出";
        _field.TextSubmitted += Submit;
        // 用滑鼠點到別的地方就當作不說了
        _field.FocusExited += () => Close(false);
        _entry = new PanelContainer { Visible = false };
        _entry.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        _entry.AddChild(_field);
        _root.AddChild(_entry);
    }

    public override void _ExitTree() => PlayerInput.Typing = false;

    public override void _Input(InputEvent e)
    {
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
        _field.Edit();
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
        _entry.Visible = false;
        _field.Clear();
        _field.ReleaseFocus();
        PlayerInput.Typing = false;
        if (restore && IsInstanceValid(_before) && _before!.IsVisibleInTree()) _before.GrabFocus();
        _before = null;
    }

    private void Notice(string text) => Add(text, Palette.Gold);

    private RichTextLabel Add(string text, Color color)
    {
        var label = new RichTextLabel { FitContent = true, ScrollActive = false, BbcodeEnabled = false, MouseFilter = Control.MouseFilterEnum.Ignore, CustomMinimumSize = new(PanelWidth - 24, 0) };
        label.AddThemeFontSizeOverride("normal_font_size", 24);
        label.AddThemeConstantOverride("line_separation", 0);
        label.PushColor(color);
        label.AddText(text);
        label.Pop();
        _lines.Add((label, _time));
        _box.AddChild(label);
        if (_lines.Count > KeptLines) { _lines[0].Label.QueueFree(); _lines.RemoveAt(0); }
        return label;
    }

    public override void _Process(double delta)
    {
        _time += (float)delta;
        _limit.Advance(delta);
        foreach (ChatLine line in session.Client.TakeChat())
        {
            RichTextLabel label = Add($"{line.Name}：", Palette.Players[line.Seat % Palette.Players.Length].Lightened(.35f));
            label.PushColor(Palette.Paper);
            label.AddText(line.Text);
            label.Pop();
            Heard?.Invoke(line);
        }
        bool any = false;
        for (int i = 0; i < _lines.Count; i++)
        {
            var (label, since) = _lines[i];
            float left = since + Stay - _time;
            int fromEnd = _lines.Count - i;
            label.Visible = Typing ? fromEnd <= OpenLines : fromEnd <= RecentLines && left > 0;
            label.Modulate = new(1, 1, 1, Typing ? 1 : Mathf.Clamp(left / Fade, 0, 1));
            any |= label.Visible;
        }
        _log.Visible = any;
        Rect2? area = dock();
        Vector2 size = new(area?.Size.X ?? PanelWidth, _root.GetCombinedMinimumSize().Y);
        _root.Size = size;
        _root.Position = area is { } a ? new(a.Position.X, a.End.Y - size.Y) : new(16, BelowStatus);
        // 疊在選單的字上面要不透明才看得清楚；對局中透一點，才看得到後面的人
        _ink.BgColor = new(Palette.Ink, area == null ? .78f : 1);
    }
}
