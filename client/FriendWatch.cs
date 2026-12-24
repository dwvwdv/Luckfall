using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>
/// 停在主選單或打單機時，在背後讓好友看得到你在線上，有人邀請就跳出紙牌。
/// 只用已經存在的線上帳號，沒用過線上配對的人不會因此建立帳號。
/// </summary>
/// <param name="available">現在能不能接受邀請。已經在房間裡，或「線上配對」頁自己會顯示邀請時為 false。</param>
/// <param name="playing">正在打單機；紙牌會擋到畫面，所以只偶爾出現。</param>
public partial class FriendWatch(Func<bool> available, Func<bool> playing) : CanvasLayer
{
    /// <summary>後端 20 秒沒消息就當作離線。</summary>
    private const double PollSeconds = 8, RetrySeconds = 60;
    /// <summary>單機中每隔一段時間提醒一次，邀請還有效就會再出現。</summary>
    private const double ShowSeconds = 15, RepeatSeconds = 60;
    /// <summary>對局中排在八人氣運榜的底下。</summary>
    private const int BelowBoard = 340;
    private readonly CancellationTokenSource _closed = new();
    private readonly Label _text = Ui.Text("", 24, Palette.Paper);
    private readonly BoxContainer _box = new();
    private PanelContainer _card = null!;
    private Button _join = null!;
    private HBoxContainer _choices = null!;
    private BackendClient? _backend;
    private (string Url, string Device) _account;
    private Friend? _host;
    /// <summary>按過「略過」的邀請，同一個人叫去同一間房就不再提醒，直到那個邀請失效。</summary>
    private readonly HashSet<(string Id, string Room)> _skipped = [];
    private string _problem = "";
    private double _untilPoll, _shown;
    private bool _active, _polling, _joining;

    public event Action<BackendClient, Handoff>? Joined;

    public FriendWatch() : this(() => false, () => false) { }

    public override void _Ready()
    {
        // 蓋過對局畫面，但在換畫面的墨幕底下
        Layer = 50;
        _join = Ui.Dress(Ui.Button("加入", Join), Ui.Look.Main);
        _join.AddThemeFontSizeOverride("font_size", 24);
        // 不搶選單的焦點，鍵盤和手把用專用的鍵
        _join.FocusMode = Control.FocusModeEnum.None;
        _join.CustomMinimumSize = new(150, 0);
        Button skip = Ui.Dress(Ui.Button("略過", Skip), Ui.Look.Quiet);
        skip.AddThemeFontSizeOverride("font_size", 24);
        skip.FocusMode = Control.FocusModeEnum.None;
        skip.CustomMinimumSize = new(90, 0);
        _choices = Ui.Row(_join, skip);
        _text.HorizontalAlignment = HorizontalAlignment.Center;
        _box.AddThemeConstantOverride("separation", 12);
        _box.AddChild(_text);
        _box.AddChild(_choices);
        // 深色底才不會和選單的紙牌混在一起
        _card = Ui.Plate(_box, "plate_dark", 14);
        _card.Visible = false;
        AddChild(_card);
    }

    public override void _ExitTree() => _closed.Cancel();

    public override void _Process(double delta)
    {
        bool active = available();
        if (active != _active)
        {
            _active = active;
            // 剛離開「線上配對」時帳號可能換過，重新讀
            (_host, _problem, _untilPoll) = (null, "", 0);
        }
        _shown += delta;
        _card.Visible = _active && (_problem != "" ? _shown < ShowSeconds : _host != null && (!playing() || _shown % RepeatSeconds < ShowSeconds));
        if (_card.Visible) Fill();
        if (!_active || _polling || _joining || (_untilPoll -= delta) > 0) return;
        _untilPoll = PollSeconds;
        Poll();
    }

    private void Fill()
    {
        // 選單中貼著上緣；對局中折成窄的直排靠右，不蓋住站在場邊的自己，中間也留給畫面與大字
        bool side = playing();
        _text.Text = _problem != "" ? _problem : _joining ? "進房中……" : $"{_host!.Name} 邀請你{(side ? "\n" : "")}到房號 {_host.Room}";
        _choices.Visible = _problem == "" && !_joining;
        _join.Text = PlayerInput.JoinKeyName is { } key ? $"加入（{key}）" : "加入";
        _box.Vertical = side;
        Vector2 size = _card.GetCombinedMinimumSize();
        _card.Size = size;
        _card.Position = side ? new(_card.GetViewportRect().Size.X - size.X - 12, BelowBoard) : new((_card.GetViewportRect().Size.X - size.X) / 2, 8);
    }

    private async void Poll()
    {
        _polling = true;
        try
        {
            if (!await SignedIn()) { _untilPoll = double.MaxValue; return; }
            Friend[] hosts = [.. (await _backend!.Friends(cancel: _closed.Token)).Friends.Where(f => f.Room != "")];
            if (!_active || _joining) return;
            _skipped.IntersectWith(hosts.Select(f => (f.Id, f.Room)));
            Friend? host = hosts.FirstOrDefault(f => !_skipped.Contains((f.Id, f.Room)));
            if (host != null && (host.Id, host.Room) != (_host?.Id, _host?.Room)) (_shown, _problem) = (0, "");
            _host = host;
        }
        // 在背後做的事，失敗不打擾玩家，晚點再試
        catch (Exception e) when (e is BackendException or OperationCanceledException) { (_backend, _untilPoll) = (null, RetrySeconds); }
        finally { _polling = false; }
    }

    /// <returns>false 表示沒有可用的線上帳號，不必再試。</returns>
    private async Task<bool> SignedIn()
    {
        AccountFile file = AccountFile.Load();
        if (file.Unconfigured) return false;
        if (_backend != null && _account == (file.Url, file.DeviceId)) return true;
        var backend = new BackendClient(file.Url);
        // 版本不同進不了房，就不要讓好友以為邀得到
        if (!await backend.Resume(file.DeviceId, _closed.Token) || backend.Profile!.Outdated) return false;
        (_backend, _account) = (backend, (file.Url, file.DeviceId));
        return true;
    }

    private async void Join()
    {
        if (_joining || _host is not { } host || _backend is not { } backend) return;
        _joining = true;
        try
        {
            Handoff found = await backend.AcceptInvite(host.Id, _closed.Token);
            // 等回覆時玩家可能自己進了別的房間
            if (_active) Joined?.Invoke(backend, found);
        }
        catch (OperationCanceledException) { }
        catch (BackendException e) { (_problem, _shown) = (e.Message, 0); }
        finally { (_joining, _host) = (false, null); }
    }

    private void Skip()
    {
        if (_joining || _host is not { } host) return;
        _skipped.Add((host.Id, host.Room));
        _host = null;
        // 還有別人的邀請就馬上接著顯示
        _untilPoll = 0;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!_card.Visible || !_choices.Visible || !PlayerInput.IsJoin(e)) return;
        GetViewport().SetInputAsHandled();
        Join();
    }
}
