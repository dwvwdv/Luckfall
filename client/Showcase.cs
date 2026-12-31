using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>主頁右側：電腦自己打的對局，一段時間換一張場地，角落寫著場地名與特色。沒有聲音。</summary>
public partial class Showcase : SubViewportContainer
{
    private const float SceneSeconds = 24, FadeSeconds = .5f;
    private const int Players = 8;
    private readonly SubViewport _port = new() { HandleInputLocally = false, GuiDisableInput = true };
    private readonly ColorRect _shade = new() { Color = Palette.Ink, MouseFilter = MouseFilterEnum.Ignore };
    private readonly Label _name = Ui.Text("", 36, new("f0c860")), _blurb = Ui.Text("", 24, Palette.Paper);
    /// <summary>換場前先在背景準備下一場的秒數。</summary>
    private const float AheadSeconds = 3;
    private LocalMatch _match = null!;
    private MatchView? _view;
    /// <summary>正在準備的下一場，與它的名稱和說明。</summary>
    private Task<LocalMatch>? _next;
    private (string Name, string Blurb) _words;
    private double _accumulator;
    private float _age;
    private PanelContainer _plate = null!;
    /// <summary>主頁正在顯示對局；好友邀請的紙牌要讓開左邊的標題。</summary>
    public static bool OnScreen { get; private set; }
    private int _map = Random.Shared.Next(Maps.All.Count);

    /// <summary>每次開遊戲只介紹一次今日場地，其餘時間輪流播內建的。</summary>
    private static bool _introduced;
    private static bool _greeted;
    /// <summary>
    /// 剛打開遊戲時第一場要準備很久，手機更久。主頁先出來能按，等筆刷掃完再擺上示範，掃到一半才不會卡住。
    /// </summary>
    private static bool _warm;

    public override void _Ready()
    {
        FreshArena.Today();
        (Stretch, MouseFilter) = (true, MouseFilterEnum.Ignore);
        AddChild(_port);
        _shade.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_shade);
        var words = new VBoxContainer();
        words.AddThemeConstantOverride("separation", 0);
        words.AddChild(_name);
        words.AddChild(_blurb);
        _plate = Ui.Plate(words, "button", 14);
        _plate.SetAnchorsAndOffsetsPreset(LayoutPreset.TopRight, LayoutPresetMode.Minsize, 20);
        (_plate.GrowHorizontal, _plate.GrowVertical) = (GrowDirection.Begin, GrowDirection.End);
        AddChild(_plate);
        _plate.Visible = false;
        Prepare();
        if (_warm) Open();
    }

    public override void _EnterTree() => OnScreen = true;
    public override void _ExitTree() => OnScreen = false;

    private void Prepare()
    {
        // 過節時先播應景的那張，今日場地排在它後面
        Festival? feast = _greeted ? null : Festival.On(DateOnly.FromDateTime(DateTime.Now));
        _greeted = true;
        // 節日寫的場地找不到時（例如改了名）照常輪播，主頁不能因此壞掉
        if (feast != null && Maps.All.ToList().FindIndex(m => m.Name == feast.Map) is >= 0 and var at) _map = at;
        ArenaDraft? today = feast == null && !_introduced && FreshArena.Today() is { IsCompletedSuccessfully: true, Result: { } draft } ? draft : null;
        _introduced |= today != null;
        ArenaMap map = today?.Build() ?? Maps.All[_map];
        _words = today != null ? ($"今日場地「{map.Name}」", "每天換一張，在「單機對戰」就能玩") : (map.Name, MapCard.Blurb(_map));
        _next = Task.Run(() => new LocalMatch(map, Players, (Profession)Random.Shared.Next(Professions.All.Count), BotLevel.Normal, (ulong)Random.Shared.NextInt64(), true,
            new() { CountdownTicks = 1 }));
    }

    private void Open()
    {
        // 剛回到主頁時還在準備，就在這裡等；背景那一場出錯的話換下一張，不要每一幀都再丟一次例外
        Task<LocalMatch> next = _next!;
        try { next.Wait(); }
        catch (AggregateException) { }
        if (!next.IsCompletedSuccessfully)
        {
            GD.PushWarning($"示範對局沒準備好，換下一張：{next.Exception?.GetBaseException().Message}");
            _introduced = true;
            _map = (_map + 1) % Maps.All.Count;
            Prepare();
            return;
        }
        _view?.QueueFree();
        (_match, _next, _warm, _plate.Visible) = (next.Result, null, true, true);
        Palette.Assign([.. _match.Current!.Players.Select(p => p.Team)]);
        _view = new() { Showcase = true };
        _port.AddChild(_view);
        _view.Setup(_match.Map, _match.Current!, _match.LocalId, null);
        (_name.Text, _blurb.Text, _age, _accumulator) = (_words.Name, _words.Blurb, 0, 0);
    }

    public override void _Process(double delta)
    {
        // 載入那一幀特別長，不要一次補跑
        float step = Mathf.Min((float)delta, .1f);
        _age += step;
        if (_view == null)
        {
            if (!Curtain.Sweeping && _next!.IsCompleted) Open();
            return;
        }
        if (_next == null && _age > SceneSeconds - AheadSeconds)
        {
            _map = (_map + 1) % Maps.All.Count;
            Prepare();
        }
        if (_age > SceneSeconds && _next!.IsCompleted) Open();
        // 有邀請時場地名稱往下讓，兩張牌才不會疊在一起
        _plate.Position = new(_plate.Position.X, FriendWatch.Bottom + (FriendWatch.Bottom > 0 ? 10 : 20));
        _shade.Color = new(Palette.Ink, Mathf.Clamp(Mathf.Max(1 - _age / FadeSeconds, (_age - SceneSeconds) / FadeSeconds + 1), 0, 1));
        _accumulator += step;
        while (_accumulator >= MatchConfig.Dt)
        {
            _accumulator -= MatchConfig.Dt;
            _match.Step(Buttons.None);
            _view.Advance(_match.Current!, _match.Events);
            _view.Say(_match.Said);
        }
        _view.Render((float)(_accumulator / MatchConfig.Dt), step);
    }
}
