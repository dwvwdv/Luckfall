using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>在大廳裡邀請好友到目前這間房。蓋在大廳上，關閉後焦點回到原本的按鈕。</summary>
public partial class InvitePanel(BackendClient backend, string room, string host, int port) : Panel
{
    private readonly CancellationTokenSource _closed = new();
    private readonly HashSet<string> _invited = [];
    private readonly VBoxContainer _rows = new() { SizeFlagsHorizontal = SizeFlags.ExpandFill };
    private Friend[]? _shown;
    private Label _status = null!;
    private Button _back = null!, _all = null!;
    private Action _close = null!;
    private double _untilPoll;
    private bool _busy, _polling, _full;

    /// <summary>房間坐滿了沒；這時發邀請，朋友按了加入也只會被擋下。</summary>
    public Func<bool> Full { get; set; } = () => false;

    public InvitePanel() : this(null!, "", "", 0) { }

    public override void _Ready()
    {
        _close = Ui.Cover(this);
        VBoxContainer box = Ui.Screen(this);
        box.AddThemeConstantOverride("separation", 12);
        box.AddChild(Ui.Centered("邀請好友", 48, Palette.Cinnabar));
        box.AddChild(_status = Ui.Centered("讀取中……", 24, Palette.InkSoft));
        _rows.AddThemeConstantOverride("separation", 2);
        var scroll = new ScrollContainer { CustomMinimumSize = new(700, BackendMenu.FriendRow * 5 - 2), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
        scroll.AddChild(_rows);
        box.AddChild(Ui.Plate(scroll, "inset", 8));
        // 不在線上、或還沒加好友的人，用聊天軟體傳一行邀請最快
        _all = Ui.Dress(Ui.Button("全部邀請", InviteAll), Ui.Look.Main);
        _all.Visible = false;
        string server = AccountFile.Show(backend.Url), page = backend.PageUrl;
        // 網址太長時排不出來，就只留複製
        Button scan = Ui.Button(Handheld.Is ? "讓人掃碼" : "手機掃碼", () => { });
        if (QrCode.Make(RoomInvite.Scan(room, server, page)) is { } code)
            scan.Pressed += () => AddChild(new QrPanel(code, $"房號 {room}", [page != "" ? "用手機的相機掃，照著打開的網頁做就能進來" : "用手機的相機掃，把出現的那行字複製起來", "再打開遊戲的「線上配對」，就會問要不要加入"]));
        else scan.Visible = false;
        box.AddChild(Ui.Row(_all, _back = Ui.Button("返回", Close), Ui.Button(Handheld.GiveLabel("複製邀請"), () =>
        {
            string text = RoomInvite.Text(room, server, page);
            InviteClip.Finish(text);
            Handheld.Give(text);
            Say($"已複製。朋友收到後複製那一行，再打開遊戲就能進來（房號 {room}）");
        }), scan));
        _back.GrabFocus();
    }

    public override void _ExitTree() => _closed.Cancel();

    public override void _Process(double delta)
    {
        // 開著這一頁時最後一個位子可能剛被坐走，或又空了出來
        if (_shown != null && _full != Full()) Fill(_shown);
        if (_polling || (_untilPoll -= delta) > 0) return;
        _untilPoll = 5;
        Poll();
    }

    /// <summary>不占用 <see cref="_busy"/>，否則剛好在更新時按下邀請會沒反應。</summary>
    private async void Poll()
    {
        _polling = true;
        await Try(async () =>
        {
            Friend[] friends = (await backend.Friends(inRoom: true, _closed.Token)).Friends;
            // 關掉面板的同時剛好收到回覆，取消就來不及了
            if (!_closed.IsCancellationRequested) Fill(friends);
        });
        _polling = false;
    }

    private void Fill(Friend[] all)
    {
        Friend[] friends = [.. BackendMenu.Sorted(all).Where(f => f.State == "friend")];
        // 沒有變化就不重畫，才不會打斷正在操作的人
        bool full = Full(), turned = full != _full;
        if (_shown != null && !turned && friends.SequenceEqual(_shown)) return;
        _full = full;
        bool anyone = friends.Any(CanInvite);
        // 只在有沒有人可以邀請改變時換說明，才不會蓋掉剛按下的結果
        if (full) Say(FullText, true);
        else if (_shown == null || turned || anyone != _shown.Any(CanInvite))
            Say(anyone ? $"按「邀請」，好友按「加入」就會到房號 {room}" : $"現在沒有能邀請的好友，按「{Handheld.GiveLabel("複製邀請")}」{(Handheld.Is ? "" : "傳給朋友")}也可以");
        _shown = friends;
        bool many = !full && friends.Count(CanInvite) > 1;
        if (!many && _all.HasFocus()) _back.GrabFocus();
        _all.Visible = many;
        string? focused = GetViewport().GuiGetFocusOwner() is { } f && _rows.IsAncestorOf(f) ? f.Name : null;
        foreach (Node child in _rows.GetChildren()) { _rows.RemoveChild(child); child.QueueFree(); }
        if (friends.Length == 0) _rows.AddChild(Ui.Centered("還沒有好友。離開房間後可以在「好友」加", 24, Palette.InkSoft));
        foreach (Friend friend in friends) _rows.AddChild(Row(friend));
        // 房間滿了時邀請鈕都藏起來，不能把焦點放回看不見的鈕上
        if (focused != null) (_rows.FindChild(focused, true, false) is Control { Visible: true } again ? again : _back).GrabFocus();
    }

    private static string FullText => $"房間已經坐滿 {MatchSim.MaxPlayers} 個人，有人離開才能再邀請";

    private void InviteAll() => Do(async () =>
    {
        int sent = 0;
        foreach (Friend f in _shown!.Where(CanInvite).ToArray())
        {
            // 送到一半房間坐滿了，剩下的人進不來，不必再邀
            if (Full()) break;
            // 有人剛好離線或解除好友，不影響其他人
            try { await backend.InviteFriend(f.Id, room, host, port, _closed.Token); }
            catch (BackendException) { continue; }
            sent++;
            _invited.Add(f.Id);
            if (!_closed.IsCancellationRequested && _rows.FindChild("invite" + f.Id, true, false) is Button b) b.Text = "再邀一次";
        }
        if (Full()) Say(FullText, true);
        else if (sent > 0) Say($"已邀請 {sent} 位好友，三分鐘內有效"); else Say("邀請沒有送出，請稍後再試", true);
    });

    /// <summary>離線或在別的房間裡的人看不到邀請；剛說不來的人，等邀請過期再問。</summary>
    internal static bool CanInvite(Friend f) => f.Place == "menu" && f.Reply != "skipped";

    private PanelContainer Row(Friend f)
    {
        var (text, color) = BackendMenu.Whereabouts(f);
        Button invite = BackendMenu.Small(_invited.Contains(f.Id) || f.Reply == "waiting" ? "再邀一次" : "邀請", () => { });
        invite.Name = "invite" + f.Id;
        invite.Pressed += () => Do(async () =>
        {
            await backend.InviteFriend(f.Id, room, host, port, _closed.Token);
            _invited.Add(f.Id);
            if (IsInstanceValid(invite)) invite.Text = "再邀一次";
            // 送出的時候房間剛好坐滿，他按了加入也進不來
            Say(Full() ? FullText : $"已邀請 {f.Name}，三分鐘內有效", Full());
        });
        invite.Visible = !_full && CanInvite(f);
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
        catch (BackendException e) { Say(e.Message, true); }
    }

    private void Say(string text, bool warn = false)
    {
        if (_closed.IsCancellationRequested) return;
        _status.Text = text;
        _status.LabelSettings.FontColor = warn ? Palette.Cinnabar : Palette.InkSoft;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!PlayerInput.IsBack(e)) return;
        GetViewport().SetInputAsHandled();
        Close();
    }

    private void Close() => _close();
}
