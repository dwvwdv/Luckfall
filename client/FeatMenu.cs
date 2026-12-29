using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>看一張場地的絕活怎麼使：電腦在背景對打，把真的使出來的那幾秒播給你看。每段播兩次，再換下一段。</summary>
public partial class FeatMenu(ArenaMap map) : Panel
{
    private const int Showings = 2;
    private readonly SubViewport _port = new() { HandleInputLocally = false, GuiDisableInput = true, TransparentBg = true };
    private readonly Label _who = Ui.Centered("正在找人使給你看……", 24, Palette.Ink);
    private readonly CancellationTokenSource _stop = new();
    private Action _close = null!;
    private Task<Highlight?> _next = null!;
    private Highlight? _now;
    private Replay? _replay;
    private int _shown;

    public FeatMenu() : this(Maps.Courtyard) { }

    public override void _Ready()
    {
        _close = Ui.Cover(this);
        VBoxContainer box = Ui.Screen(this);
        box.AddThemeConstantOverride("separation", 10);
        box.AddChild(Ui.Centered($"{(map.Look == map ? map.Name : $"今日場地「{map.Name}」")}的絕活", 36, Palette.Cinnabar));
        box.AddChild(Ui.Centered($"{Feat.How(map)}，一局使出 {Feat.Mastery(map)} 次就練熟", 24, Palette.Ink));
        var frame = new SubViewportContainer { Stretch = true, MouseFilter = MouseFilterEnum.Ignore, CustomMinimumSize = new(800, 420) };
        frame.AddChild(_port);
        box.AddChild(frame);
        box.AddChild(_who);
        Button done = Ui.Button("完成", () => _close());
        box.AddChild(Ui.Row(Ui.Button("換一段", () => _shown = Showings), done));
        Find();
        done.GrabFocus();
    }

    /// <summary>幾個執行緒各打各的，誰先碰到就用誰的；留一個給畫面。</summary>
    private void Find()
    {
        int hands = Math.Clamp(System.Environment.ProcessorCount - 1, 1, 4);
        _next = Search(hands, _stop.Token);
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

    public override void _Process(double delta)
    {
        if (_replay != null && _now != null) _who.Text = _replay.At >= FeatFilm.Before ? "就是這一下！" : $"看{_now.Clip[0].State.Players[_now.PlayerId].Name}怎麼做";
        if (_replay is { Over: false } && _shown < Showings) return;
        if (_shown < Showings && _now != null || !_next.IsCompletedSuccessfully)
        {
            // 下一段還沒找到就先重播這一段
            if (_now != null && _replay!.Over) Show(_now);
            return;
        }
        if (_next.Result is not { } found) return;
        _shown = 0;
        Show(_now = found);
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
