using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

public static class PlayerInput
{
    public const string Menu = "lf_menu", Fullscreen = "lf_fullscreen";

    /// <summary>規則裡向上加爆竹就是拋出，這裡用一個鍵送出兩個。</summary>
    public const Buttons Throw = Buttons.Up | Buttons.Bomb;

    /// <summary>玩家可以改的動作；順序就是設定檔裡的順序。</summary>
    public static readonly (string Label, string Name, Buttons Button)[] Actions =
    [
        ("向左", "lf_left", Buttons.Left), ("向右", "lf_right", Buttons.Right),
        ("向下", "lf_down", Buttons.Down), ("跳躍", "lf_jump", Buttons.Jump),
        ("放爆竹", "lf_bomb", Buttons.Bomb), ("拋爆竹", "lf_throw", Throw), ("技能", "lf_skill", Buttons.Skill),
    ];

    /// <summary>前面依序是 <see cref="Actions"/>，後面依序是喊話。</summary>
    public static readonly KeyMap Keys = new(ToInts<Key>(
        [Key.A, Key.Left], [Key.D, Key.Right], [Key.S, Key.Down], [Key.Space, Key.K], [Key.J, Key.X], [Key.U, Key.V], [Key.L, Key.C],
        [Key.Key1], [Key.Key2], [Key.Key3], [Key.Key4]));
    public static readonly KeyMap Pad = new(ToInts<JoyButton>(
        [JoyButton.DpadLeft], [JoyButton.DpadRight], [JoyButton.DpadDown], [JoyButton.A], [JoyButton.X], [JoyButton.Y], [JoyButton.B]));

    /// <summary>四個喊話鍵各喊 <see cref="Shouts.Lines"/> 的哪一句。</summary>
    public static int[] Phrases { get; set; } = Shouts.Pick([]);

    /// <summary>四個喊話鍵。鍵盤可以改，手把固定用右類比的上、右、下、左。</summary>
    private static readonly (string Name, JoyAxis Axis, float Side)[] ShoutSticks =
        [("lf_shout1", JoyAxis.RightY, -1), ("lf_shout2", JoyAxis.RightX, 1), ("lf_shout3", JoyAxis.RightY, 1), ("lf_shout4", JoyAxis.RightX, -1)];

    /// <summary>正在打字聊天，鍵盤不操作角色。</summary>
    public static bool Typing { get; set; }

    /// <summary>最近一次操作來自手把。提示文字據此切換。</summary>
    public static bool UsingPad { get; private set; }
    /// <summary>最近一次操作來自觸控，對局中要顯示操作鈕。</summary>
    public static bool UsingTouch { get; private set; } = Handheld.Is;
    private static int _device;
    /// <summary>玩家開了手把震動。</summary>
    public static bool RumbleOn { get; set; }

    /// <summary>震動最近在用的手把；改用鍵盤時不震。</summary>
    /// <param name="strength">0–1。</param>
    public static void Rumble(float strength, float seconds)
    {
        // 手機的馬達就在手裡，同樣的長度會覺得太久
        if (UsingTouch && RumbleOn) Input.VibrateHandheld((int)(seconds * 300), strength);
        if (UsingPad && RumbleOn) Input.StartJoyVibration(_device, strength, strength * strength, seconds);
    }

    /// <summary>多人同機時震動指定的那支，不管最近是誰在按。</summary>
    public static void Rumble(int pad, float strength, float seconds)
    {
        if (pad >= 0 && RumbleOn) Input.StartJoyVibration(pad, strength, strength * strength, seconds);
    }

    private static int[][] ToInts<T>(params T[][] keys) where T : struct, Enum => [.. keys.Select(k => k.Select(x => Convert.ToInt32(x)).ToArray())];

    // 這幾個鍵固定給選單、全螢幕、系統與聊天
    public static bool AllowedKey(int key) => key > 0 && (Key)key is not (Key.Escape or Key.F11 or Key.Meta or Key.Enter or Key.KpEnter);
    public static bool AllowedPad(int button) => button is >= 0 and < (int)JoyButton.SdlMax && (JoyButton)button is not (JoyButton.Start or JoyButton.Guide);

    public static void Observe(InputEvent e)
    {
        if (e is InputEventJoypadButton or InputEventJoypadMotion { AxisValue: > .5f or < -.5f }) (UsingPad, UsingTouch, _device) = (true, false, e.Device);
        else if (e is InputEventScreenTouch) (UsingPad, UsingTouch) = (false, true);
        // 點螢幕時 Godot 會再送一次假的滑鼠
        else if (e is InputEventKey key && !FromScreen(key) || e is InputEventMouseButton { Device: not (int)InputEvent.DeviceIdEmulation }) (UsingPad, UsingTouch) = (false, false);
    }

    /// <summary>手把沒電或斷線。回傳剛才是不是正在用它；手機會把螢幕上的操作鈕叫回來。</summary>
    public static bool Lost(int pad)
    {
        if (!UsingPad || pad != _device) return false;
        (UsingPad, UsingTouch) = (false, Handheld.Is);
        return true;
    }

    /// <summary>手機上的返回鍵與螢幕鍵盤也會送出按鍵，那不是接了實體鍵盤。</summary>
    private static bool FromScreen(InputEventKey key) => Handheld.Is && (key.PhysicalKeycode is Key.None or Key.Escape or Key.Back || DisplayServer.VirtualKeyboardGetHeight() > 0);

    /// <summary>螢幕上那顆按鈕寫的字。</summary>
    public static string TouchName(Buttons button) => button switch
    {
        Buttons.Left => "圓盤←", Buttons.Right => "圓盤→", Buttons.Down => "圓盤↓",
        Buttons.Jump => "跳", Buttons.Bomb => "放", Throw => "拋", _ => "技",
    };

    public static string ShoutAction(int slot) => ShoutSticks[slot].Name;
    public static string ShoutKeyName(int slot) => UsingPad ? $"右類比{"↑→↓←"[slot]}" : KeyName((Key)Keys[Actions.Length + slot][0]);

    /// <summary>目前裝置上某個動作的鍵名。</summary>
    public static string NameOf(Buttons button) => UsingTouch ? TouchName(button) : NameOf(button, UsingPad);

    public static string NameOf(Buttons button, bool pad)
    {
        int i = Array.FindIndex(Actions, a => a.Button == button);
        return pad ? PadName((JoyButton)Pad[i][0]) : KeyName((Key)Keys[i][0]);
    }

    public static string KeyName(Key key)
    {
        // 對應到玩家實際鍵盤配置上印的字，安卓查不到
        Key shown = DisplayServer.GetName() is "headless" or "Android" ? key : DisplayServer.KeyboardGetLabelFromPhysical(key);
        if (shown == Key.None) shown = key;
        return shown switch
        {
            Key.Space => "空白鍵", Key.Left => "←", Key.Right => "→", Key.Up => "↑", Key.Down => "↓",
            _ => OS.GetKeycodeString(shown),
        };
    }

    public static string PadName(JoyButton button) => button switch
    {
        JoyButton.DpadLeft => "十字←", JoyButton.DpadRight => "十字→", JoyButton.DpadUp => "十字↑", JoyButton.DpadDown => "十字↓",
        JoyButton.LeftShoulder => "LB", JoyButton.RightShoulder => "RB", JoyButton.LeftStick => "L3", JoyButton.RightStick => "R3",
        JoyButton.Back => "Back", _ => button.ToString(),
    };

    /// <summary>四個喊話鍵連在一起時寫成「1-4」，否則逐一列出。</summary>
    public static string ShoutKeyNames()
    {
        int[] keys = [.. ShoutSticks.Select((_, i) => Keys[Actions.Length + i][0])];
        string Name(int i) => KeyName((Key)keys[i]);
        return keys.Select((k, i) => k - i).Distinct().Count() == 1 ? $"{Name(0)}-{Name(keys.Length - 1)}" : string.Join('/', keys.Select((_, i) => Name(i)));
    }

    /// <summary>接受好友邀請的鍵。玩家把它改給別的動作時就讓給那個動作，只能用滑鼠按。</summary>
    private static bool JoinFree(bool pad) => pad ? Pad.ActionFor((int)JoyButton.Back) < 0 : Keys.ActionFor((int)Key.F2) < 0;

    public static string? JoinKeyName => UsingTouch || !JoinFree(UsingPad) ? null : UsingPad ? PadName(JoyButton.Back) : "F2";

    public static bool IsJoin(InputEvent e) => e switch
    {
        InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.F2 } => JoinFree(false),
        InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.Back } => JoinFree(true),
        _ => false,
    };

    /// <summary>選單裡的返回：選單鍵或手把的 B。對局中 B 是動作鍵，要先確定選單開著。</summary>
    public static bool IsBack(InputEvent e) => e.IsActionPressed(Menu) || e is InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.B };

    /// <param name="chat">這一局能打字聊天。</param>
    public static string HelpText(bool chat)
    {
        string jump = NameOf(Buttons.Jump), bomb = NameOf(Buttons.Bomb), toss = NameOf(Throw), skill = NameOf(Buttons.Skill);
        if (UsingTouch) return $"{(TouchPad.Lefty ? "右" : "左")}邊圓盤走動，按「跳」跳躍；圓盤往下推再按「跳」，會穿下平台";
        return UsingPad
            ? $"左類比 移動　{jump} 跳　下+{jump} 下平台　{bomb} 放爆竹　{toss} 拋出　{skill} 技能　右類比 喊話　Start 選單"
            : $"{NameOf(Buttons.Left)}/{NameOf(Buttons.Right)} 移動　{jump} 跳　{NameOf(Buttons.Down)}+{jump} 下平台　{bomb} 放爆竹　{toss} 拋出　{skill} 技能　{ShoutKeyNames()} 喊話　{(chat ? "Enter 聊天　" : "")}Esc 選單";
    }

    /// <summary>觀戰時能按的鍵。</summary>
    public static string WatchText() => UsingTouch ? "左下箭頭 換人看　右下 遠近" : UsingPad
        ? $"左類比 換人看　{NameOf(Buttons.Jump)} 遠近　右類比 喊話　Start 選單"
        : $"{NameOf(Buttons.Left)}/{NameOf(Buttons.Right)} 換人看　{NameOf(Buttons.Jump)} 遠近　{ShoutKeyNames()} 喊話　Enter 聊天　Esc 選單";

    public static void Register(Settings settings)
    {
        RumbleOn = settings.Rumble;
        Phrases = settings.Phrases;
        TouchPad.SizeIndex = settings.PadSize;
        TouchPad.Lefty = settings.Lefty;
        TouchPad.Place(settings.PadMoves);
        if (settings.OldKeys)
        {
            int toss = Array.FindIndex(Actions, a => a.Button == Throw);
            if (settings.Keys != "") Keys.LoadOld(settings.Keys, AllowedKey, 2, toss);
            if (settings.Pad != "") Pad.LoadOld(settings.Pad, AllowedPad, 2, toss);
            (settings.Keys, settings.Pad, settings.OldKeys) = (Keys.Save(), Pad.Save(), false);
        }
        else
        {
            Keys.Load(settings.Keys, AllowedKey);
            Pad.Load(settings.Pad, AllowedPad);
        }
        // Godot 內建的確認動作只有鍵盤，手把在選單按不了按鈕
        InputMap.ActionAddEvent("ui_accept", new InputEventJoypadButton { ButtonIndex = JoyButton.A });
        Add(Menu);
        InputMap.ActionAddEvent(Menu, new InputEventKey { PhysicalKeycode = Key.Escape });
        InputMap.ActionAddEvent(Menu, new InputEventJoypadButton { ButtonIndex = JoyButton.Start });
        Add(Fullscreen);
        InputMap.ActionAddEvent(Fullscreen, new InputEventKey { PhysicalKeycode = Key.F11 });
        foreach (var (_, name, _) in Actions) Add(name, .4f);
        foreach (var (name, _, _) in ShoutSticks) Add(name, .7f);
        Apply();

        // 選單檢查會模擬手機把遊戲關掉再開，同一個程式裡會登記第二次
        static void Add(StringName name, float? deadzone = null)
        {
            if (InputMap.HasAction(name)) InputMap.EraseAction(name);
            if (deadzone is { } d) InputMap.AddAction(name, d);
            else InputMap.AddAction(name);
        }
    }

    /// <summary>改完對應表後呼叫，讓新的鍵生效並存進設定。</summary>
    public static void Save(Settings settings)
    {
        (settings.Keys, settings.Pad) = (Keys.Save(), Pad.Save());
        settings.Save();
        Apply();
    }

    private static void Apply()
    {
        for (int i = 0; i < Actions.Length; i++)
        {
            var (_, name, button) = Actions[i];
            InputMap.ActionEraseEvents(name);
            foreach (int k in Keys[i]) InputMap.ActionAddEvent(name, new InputEventKey { PhysicalKeycode = (Key)k });
            foreach (int b in Pad[i]) InputMap.ActionAddEvent(name, new InputEventJoypadButton { ButtonIndex = (JoyButton)b });
            // 左類比固定用來移動，不開放更改
            (JoyAxis, float)? stick = button switch
            {
                Buttons.Left => (JoyAxis.LeftX, -1), Buttons.Right => (JoyAxis.LeftX, 1),
                Buttons.Down => (JoyAxis.LeftY, 1), _ => null,
            };
            if (stick is { } s)
                InputMap.ActionAddEvent(name, new InputEventJoypadMotion { Axis = s.Item1, AxisValue = s.Item2 });
        }
        for (int i = 0; i < ShoutSticks.Length; i++)
        {
            var (name, axis, side) = ShoutSticks[i];
            InputMap.ActionEraseEvents(name);
            foreach (int k in Keys[Actions.Length + i]) InputMap.ActionAddEvent(name, new InputEventKey { PhysicalKeycode = (Key)k });
            InputMap.ActionAddEvent(name, new InputEventJoypadMotion { Axis = axis, AxisValue = side });
        }
    }

    /// <summary>這一幀要喊的話；沒有則為 null。</summary>
    public static int? Shouted()
    {
        if (Typing) return null;
        int i = Array.FindIndex(ShoutSticks, k => Input.IsActionJustPressed(k.Name));
        return i < 0 ? null : Phrases[i];
    }

    /// <summary>目前按住的鍵。</summary>
    public static Buttons Held() => Collect(name => Input.IsActionPressed(name));

    /// <summary>這一幀按下的鍵，包含同一幀內就放開的。</summary>
    public static Buttons Tapped() => Collect(name => Input.IsActionJustPressed(name));

    /// <summary>這一幀新按下放或拋。另一個還按著時，要先讓爆竹鍵放開一格才算再按一次。</summary>
    public static bool BombTapped() => !Typing && Actions.Any(a => a.Button.HasFlag(Buttons.Bomb) && Input.IsActionJustPressed(a.Name));

    private static Buttons Collect(Func<string, bool> active)
    {
        Buttons result = Buttons.None;
        if (Typing) return result;
        foreach (var (_, name, button) in Actions)
            if (active(name)) result |= button;
        return result;
    }
}
