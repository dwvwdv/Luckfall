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
        (Menu, Buttons.None, [Key.Escape], [JoyButton.Start]),
        (Fullscreen, Buttons.None, [Key.F11], []),
    ];

    public const string Menu = "lf_menu", Fullscreen = "lf_fullscreen";

    /// <summary>最近一次操作來自手把。提示文字據此切換。</summary>
    public static bool UsingPad { get; private set; }

    public static void Observe(InputEvent e)
    {
        if (e is InputEventJoypadButton or InputEventJoypadMotion { AxisValue: > .5f or < -.5f }) UsingPad = true;
        else if (e is InputEventKey or InputEventMouseButton) UsingPad = false;
    }

    public static string HelpText => UsingPad
        ? "左類比 移動　A 跳　下+A 下平台　X 放爆竹　上+X 拋出　B 技能　Start 選單"
        : "A/D 移動　空白鍵 跳　S+空白鍵 下平台　J 放爆竹　W+J 拋出　L 技能　Esc 選單";

    public static void Register()
    {
        // Godot 內建的確認動作只有鍵盤，手把在選單按不了按鈕
        InputMap.ActionAddEvent("ui_accept", new InputEventJoypadButton { ButtonIndex = JoyButton.A });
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
