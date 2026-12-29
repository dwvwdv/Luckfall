using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>結算前重播這一局的最佳一炸：鏡頭拉近爆炸與炸人的那位，炸中的那一刻放慢。按任何鍵略過。</summary>
public partial class Replay(ArenaMap map, Highlight best, Audio? audio, Action done) : Node2D
{
    private const float Speed = .9f, Slow = .3f, SkipDelay = .4f;
    /// <summary>炸中前後各慢動作幾格。</summary>
    private const int Lead = 4, Trail = 9;
    /// <summary>上下黑邊的高度，字寫在下面那條。</summary>
    public const int TopBar = 64, BottomBar = 112;
    private int _hitFrom, _hitTo;
    private MatchView _view = null!;
    private int _next = 1;
    private float _time, _elapsed;
    /// <summary>拍成動圖用：畫面小，鏡頭拉遠一些，也不留上下黑邊。</summary>
    public bool Small { private get; init; }
    /// <summary>見 <see cref="MatchView.Signed"/>。</summary>
    public (int Id, string Name)? Signed { private get; init; }
    /// <summary>見 <see cref="MatchView.TitleOf"/>。</summary>
    public Func<int, string> TitleOf { private get; init; } = _ => "";
    /// <summary>這個人帶著的跟班，沒帶是 0。</summary>
    public Func<int, int> PalOf { private get; init; } = _ => 0;
    /// <summary>見 <see cref="MatchView.Sight"/>。</summary>
    public float Sight { private get; init; }
    public bool Over { get; private set; }
    /// <summary>播到片段的第幾格了。</summary>
    public int At => _next;

    public Replay() : this(Maps.All[0], new(), null, () => { }) { }

    public override void _Ready()
    {
        // 連炸時從第一次慢到最後一次
        bool Hits(int i) => best.Clip[i].Events.Any(e => e.Kind == EventKind.PlayerHit && e.OtherId == best.PlayerId);
        int[] hits = [.. Enumerable.Range(0, best.Clip.Count).Where(Hits)];
        if (hits.Length > 0) (_hitFrom, _hitTo) = (hits[0] - Lead, hits[^1] + Trail);
        _view = new() { Sight = Sight, Watch = new(best.Center.X, best.Center.Y), Closest = Small ? 2 : 3, TopBar = Small ? 0 : TopBar, BottomBar = Small ? Film.Bar : BottomBar, Signed = Signed, TitleOf = TitleOf, PalOf = PalOf };
        AddChild(_view);
        _view.Setup(map, best.Clip[0].State, best.PlayerId, audio);
    }

    public override void _Process(double delta)
    {
        float dt = (float)Math.Min(delta, .1);
        _elapsed += dt;
        Step(dt);
    }

    /// <summary>往前播這麼多秒。</summary>
    public void Step(float delta)
    {
        if (Over) return;
        float step = delta * (_next >= _hitFrom && _next < _hitTo ? Slow : Speed);
        for (_time += step; _time >= MatchConfig.Dt; _time -= MatchConfig.Dt)
        {
            if (_next >= best.Clip.Count) { Finish(); return; }
            var (state, events) = best.Clip[_next++];
            // 冷卻是本機玩家的，不是鏡頭跟著的那位
            state.SkillCooldown = 0;
            _view.Advance(state, events);
        }
        _view.Render(_time / MatchConfig.Dt, step);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (Over || PlayerInput.Typing || e.IsEcho() || !e.IsPressed() || e is not (InputEventKey or InputEventJoypadButton or InputEventMouseButton)) return;
        GetViewport().SetInputAsHandled();
        // 剛結束時可能還在連按跳躍或爆竹，稍等一下才接受略過，但按鍵照樣吃掉以免漏到後面
        if (_elapsed < SkipDelay) return;
        Finish();
    }

    private void Finish()
    {
        Over = true;
        done();
    }
}
