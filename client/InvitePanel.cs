using Godot;

namespace Luckfall.Client;

/// <summary>在大廳裡邀請好友到目前這間房。蓋在大廳上，關閉後焦點回到原本的按鈕。</summary>
public partial class InvitePanel(BackendClient backend, string room, string host, int port) : Panel
{
    private readonly CancellationTokenSource _closed = new();
    private readonly HashSet<string> _invited = [];
    private readonly VBoxContainer _rows = new() { SizeFlagsHorizontal = SizeFlags.ExpandFill };
    private Friend[]? _shown;
    private Label _status = null!;
    private Button _back = null!;
    private Control? _returnTo;
    private double _untilPoll;
    private bool _busy, _polling;

    public InvitePanel() : this(null!, "", "", 0) { }

    public override void _Ready()
    {
        _returnTo = GetViewport().GuiGetFocusOwner();
        VBoxContainer box = Ui.Screen(this);
        box.AddThemeConstantOverride("separation", 12);
        box.AddChild(Ui.Centered("邀請好友", 48, Palette.Cinnabar));
        box.AddChild(_status = Ui.Centered("讀取中……", 24, Palette.InkSoft));
        _rows.AddThemeConstantOverride("separation", 2);
        var scroll = new ScrollContainer { CustomMinimumSize = new(700, 330), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
        scroll.AddChild(_rows);
        box.AddChild(Ui.Plate(scroll, "inset", 8));
        box.AddChild(Ui.Row(_back = Ui.Button("返回", Close)));
        _back.GrabFocus();
    }

    public override void _ExitTree() => _closed.Cancel();

    public override void _Process(double delta)
    {
        if (_polling || (_untilPoll -= delta) > 0) return;
        _untilPoll = 5;
        Poll();
    }

    /// <summary>不占用 <see cref="_busy"/>，否則剛好在更新時按下邀請會沒反應。</summary>
    private async void Poll()
    {
        _polling = true;
        await Try(async () => Fill((await backend.Friends(inRoom: true, _closed.Token)).Friends));
        _polling = false;
    }

    private void Fill(Friend[] all)
    {
        Friend[] friends = [.. BackendMenu.Sorted(all).Where(f => f.State == "friend")];
        // 沒有變化就不重畫，才不會打斷正在操作的人
        if (_shown != null && friends.SequenceEqual(_shown)) return;
        if (_shown == null) Say($"按「邀請」，好友在「線上配對」按「加入」就會到房號 {room}");
        _shown = friends;
        string? focused = GetViewport().GuiGetFocusOwner() is { } f && _rows.IsAncestorOf(f) ? f.Name : null;
        foreach (Node child in _rows.GetChildren()) { _rows.RemoveChild(child); child.QueueFree(); }
        if (friends.Length == 0) _rows.AddChild(Ui.Centered("還沒有好友。離開房間後可以在「好友」加", 24, Palette.InkSoft));
        foreach (Friend friend in friends) _rows.AddChild(Row(friend));
        if (focused != null) ((_rows.FindChild(focused, true, false) as Control) ?? _back).GrabFocus();
    }

    private PanelContainer Row(Friend f)
    {
        var (text, color) = BackendMenu.Whereabouts(f);
        Button invite = BackendMenu.Small(_invited.Contains(f.Id) ? "再邀一次" : "邀請", () => { });
        invite.Name = "invite" + f.Id;
        invite.Pressed += () => Do(async () =>
        {
            await backend.InviteFriend(f.Id, room, host, port, _closed.Token);
            _invited.Add(f.Id);
            if (IsInstanceValid(invite)) invite.Text = "再邀一次";
            Say($"已邀請 {f.Name}，三分鐘內有效");
        });
        // 不在選單的人看不到邀請；留著按鈕的位置，名單才不會跳動
        invite.Visible = f.Place == "menu";
        return BackendMenu.Line(false, BackendMenu.Cell(f.Name, 226), BackendMenu.Cell(text, 200, color), new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new(0, 56) }, invite);
    }

    private async void Do(Func<Task> action)
    {
        if (_busy) return;
        _busy = true;
        await Try(action);
        _busy = false;
    }

    private async Task Try(Func<Task> action)
    {
        try { await action(); }
        catch (OperationCanceledException) { }
        catch (BackendException e) { if (!_closed.IsCancellationRequested) Say(e.Message, true); }
    }

    private void Say(string text, bool warn = false)
    {
        _status.Text = text;
        _status.LabelSettings.FontColor = warn ? Palette.Cinnabar : Palette.InkSoft;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!e.IsActionPressed(PlayerInput.Menu)) return;
        GetViewport().SetInputAsHandled();
        Close();
    }

    private void Close()
    {
        QueueFree();
        if (IsInstanceValid(_returnTo)) _returnTo!.GrabFocus();
    }
}
