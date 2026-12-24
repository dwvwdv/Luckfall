using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

public static class PlayerInput
{
    private static readonly (string Name, Buttons Button, Key[] Keys, JoyButton[] Pad)[] Bindings =
    [
        ("lf_left", Buttons.Left, [Key.A, Key.Left], [JoyButton.DpadLeft]),
        ("lf_right", Buttons.Right, [Key.D, Key.Right], [JoyButton.DpadRight]),
        ("lf_up", Buttons.Up, [Key.W, Key.Up], [JoyButton.DpadUp]),
        ("lf_down", Buttons.Down, [Key.S, Key.Down], [JoyButton.DpadDown]),
        ("lf_jump", Buttons.Jump, [Key.Space, Key.K], [JoyButton.A]),
        ("lf_bomb", Buttons.Bomb, [Key.J, Key.X], [JoyButton.X]),
        ("lf_skill", Buttons.Skill, [Key.L, Key.C], [JoyButton.B]),
    ];

    public static void Register()
    {
        foreach (var (name, button, keys, pad) in Bindings)
        {
            if (InputMap.HasAction(name)) continue;
            InputMap.AddAction(name, .4f);
            foreach (Key k in keys) InputMap.ActionAddEvent(name, new InputEventKey { PhysicalKeycode = k });
            foreach (JoyButton b in pad) InputMap.ActionAddEvent(name, new InputEventJoypadButton { ButtonIndex = b });
            (JoyAxis, float)? stick = button switch
            {
                Buttons.Left => (JoyAxis.LeftX, -1), Buttons.Right => (JoyAxis.LeftX, 1),
                Buttons.Up => (JoyAxis.LeftY, -1), Buttons.Down => (JoyAxis.LeftY, 1), _ => null,
            };
            if (stick is { } s)
                InputMap.ActionAddEvent(name, new InputEventJoypadMotion { Axis = s.Item1, AxisValue = s.Item2 });
        }
    }

    /// <summary>目前按住的鍵。</summary>
    public static Buttons Held() => Collect(name => Input.IsActionPressed(name));

    /// <summary>這一幀按下的鍵，包含同一幀內就放開的。</summary>
    public static Buttons Tapped() => Collect(name => Input.IsActionJustPressed(name));

    private static Buttons Collect(Func<string, bool> active)
    {
        Buttons result = Buttons.None;
        foreach (var (name, button, _, _) in Bindings)
            if (active(name)) result |= button;
        return result;
    }
}
