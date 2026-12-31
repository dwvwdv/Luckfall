using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>看一張場地的絕活怎麼使：電腦在背景對打，把真的使出來的那幾秒播給你看。每段播兩次，再換下一段。</summary>
public partial class FeatMenu(ArenaMap map) : Panel
{
    private const int Showings = 2;
    /// <summary>下一段找了這麼久還沒好，「換一段」才改寫成在找；多半不到半秒就找到，免得字一直閃。</summary>
    private const double PatienceSeconds = .6;
    /// <summary>找下一段出錯或沒找到時，隔這麼久再找一次。</summary>
    private const double RetrySeconds = 1;
    private const string SkipText = "換一段", SeekingText = "尋找下一段……";
    private readonly SubViewport _port = new() { HandleInputLocally = false, GuiDisableInput = true, TransparentBg = true };
    private readonly Label _who = Ui.Centered("正在找人使給你看……", 24, Palette.Ink);
    private readonly CancellationTokenSource _stop = new();
    private Action _close = null!;
    private Button _again = null!, _skip = null!;
    private Task<Highlight?> _next = null!;
    private Highlight? _now;
    private Replay? _replay;
    private int _shown;
    private double _waited, _retryIn;

    public FeatMenu() : this(Maps.Courtyard) { }

    /// <summary>今日場地每天分開記，其餘照場地名字。</summary>
    private string Place => map.Look == map ? map.Name : SoloRecords.Today;

    public override void _Ready()
    {
        _close = Ui.Cover(this);
        VBoxContainer box = Ui.Screen(this);
        box.AddThemeConstantOverride("separation", 10);
        box.AddChild(Ui.Centered($"{(map.Look == map ? map.Name : $"今日場地「{map.Name}」")}的絕活", 36, Palette.Cinnabar));
        box.AddChild(Ui.Centered($"{Feat.How(map)}，一局使出 {Feat.Mastery(map)} 次就練熟", 24, Palette.Ink));
        // 條件最長的場地再接上進度就放不進一行，所以進度一律另起一行
        box.AddChild(Ui.Centered(Progress(SoloRecords.FeatTimes(Place), Feat.Mastery(map)), 20, Palette.InkSoft));
        var frame = new SubViewportContainer { Stretch = true, MouseFilter = MouseFilterEnum.Ignore, CustomMinimumSize = new(800, 400) };
        frame.AddChild(_port);
        box.AddChild(frame);
        box.AddChild(_who);
        Button done = Ui.Button("完成", () => _close());
        _again = Ui.Button("重播這段", Again);
        _skip = Ui.Button(SkipText, Skip);
        (_again.Disabled, _skip.Disabled) = (true, true);
        box.AddChild(Ui.Row(_again, _skip, done));
        // 字換成在找時不能把按鈕列撐寬
        float seeking = _skip.GetThemeFont("font").GetStringSize(SeekingText, fontSize: 36).X + _skip.GetThemeStylebox("normal").GetMinimumSize().X;
        _skip.CustomMinimumSize = new(Math.Max(_skip.CustomMinimumSize.X, seeking), 0);
        Find();
        done.GrabFocus();
    }

    /// <summary>學會了沒、單局最多使出幾次。</summary>
    public static string Progress(int known, int enough) =>
        known <= 0 ? "你還沒學會" : known < enough ? $"你單局最多使出 {known}／{enough} 次" : $"你已練熟（單局最多使出 {known} 次）";

    /// <summary>幾個執行緒各打各的，誰先碰到就用誰的；留一個給畫面。</summary>
    private void Find()
    {
        int hands = Math.Clamp(System.Environment.ProcessorCount - 1, 1, 4);
        _next = Search(hands, _stop.Token);
        _waited = 0;
    }

    private async Task<Highlight?> Search(int hands, CancellationToken stop)
    {
        using var found = CancellationTokenSource.CreateLinkedTokenSource(stop);
        CancellationToken enough = found.Token;
        Task<Highlight?>[] all = [.. Enumerable.Range(0, hands).Select(_ =>
        {
            ulong seed = (ulong)Random.Shared.NextInt64();
            return Task.Run(() => FeatFilm.Shoot(map, seed, enough), enough);
        })];
        Task<Highlight?> first = await Task.WhenAny(all).ConfigureAwait(false);
        found.Cancel();
        return await first.ConfigureAwait(false);
    }

    /// <summary>找好的下一段；還在找、出錯或沒找到都是 null。</summary>
    private Highlight? Found => _next is { IsCompletedSuccessfully: true, Result: { } found } ? found : null;

    public override void _Process(double delta)
    {
        if (_replay != null && _now != null) _who.Text = _replay.At >= FeatFilm.Before ? "就是這一下！" : $"看{_now.Clip[0].State.Players[_now.PlayerId].Name}怎麼做";
        // 出錯或沒找到時不會再有結果，隔一下重找
        if (_next.IsFaulted || _next.IsCanceled || _next is { IsCompletedSuccessfully: true, Result: null })
        {
            if ((_retryIn -= delta) <= 0) { _retryIn = RetrySeconds; Find(); }
        }
        else if (!_next.IsCompleted) _waited += delta;
        bool playing = _replay is { Over: false };
        // 每段播完兩次才換；按過重播的那次也要播完
        if (Found != null && (_now == null || !playing && _shown >= Showings)) Next();
        // 下一段還沒找到就先重播這一段
        else if (_now != null && !playing) Show(_now);
        ShowButtons();
    }

    private void ShowButtons()
    {
        _again.Disabled = _now == null;
        // 停用時焦點留在原處，方向鍵照樣移得到別的按鈕，不必每換一段就把焦點搶走
        _skip.Disabled = _now == null || Found == null;
        _skip.Text = _skip.Disabled && _now != null && _waited >= PatienceSeconds ? SeekingText : SkipText;
    }

    private void Again()
    {
        if (_now == null) return;
        _shown = Showings - 1;
        Show(_now);
    }

    private void Skip()
    {
        if (Found != null) Next();
        ShowButtons();
    }

    private void Next()
    {
        _shown = 0;
        Show(_now = Found!);
        Find();
    }

    private void Show(Highlight clip)
    {
        _shown++;
        _replay?.QueueFree();
        _port.AddChild(_replay = new(map, clip, null, () => { }) { Small = true });
        _who.LabelSettings.FontColor = Palette.Players[clip.PlayerId].Darkened(.35f);
    }

    public override void _ExitTree() => _stop.Cancel();

    public override void _UnhandledInput(InputEvent e)
    {
        if (!PlayerInput.IsBack(e)) return;
        GetViewport().SetInputAsHandled();
        _close();
    }
}
