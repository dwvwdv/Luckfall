using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>結算前重播這一局的最佳一炸：鏡頭對著爆炸與炸人的那位，放慢一點。按任何鍵略過。</summary>
public partial class Replay(ArenaMap map, Highlight best, Audio? audio, Action done) : Node2D
{
    private const float Speed = .75f;
    private MatchView _view = null!;
    private int _next = 1;
    private float _time;
    private bool _over;

    public Replay() : this(Maps.All[0], new(), null, () => { }) { }

    public override void _Ready()
    {
        _view = new() { Watch = new(best.Center.X, best.Center.Y) };
        AddChild(_view);
        _view.Setup(map, best.Clip[0].State, best.PlayerId, audio);
    }

    public override void _Process(double delta)
    {
        if (_over) return;
        float step = (float)Math.Min(delta, .1) * Speed;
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
        if (_over || PlayerInput.Typing || e.IsEcho() || !e.IsPressed() || e is not (InputEventKey or InputEventJoypadButton or InputEventMouseButton)) return;
        GetViewport().SetInputAsHandled();
        Finish();
    }

    private void Finish()
    {
        _over = true;
        done();
    }
}
