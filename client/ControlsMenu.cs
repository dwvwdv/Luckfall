using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>自訂按鍵。蓋在主選單或暫停畫面上，關閉後焦點回到原本的按鈕。</summary>
public partial class ControlsMenu(Settings settings) : Panel
{
    private readonly List<(Button Button, int Action, bool Pad)> _cells = [];
    private Label _hint = null!;
    private Action _close = null!;
    private (Button Button, int Action, bool Pad)? _waiting;

    public ControlsMenu() : this(new()) { }

    public override void _Ready()
    {
        _close = Ui.Cover(this);
        VBoxContainer box = Ui.Screen(this);
        box.AddThemeConstantOverride("separation", 10);
        box.AddChild(Ui.Centered("自訂按鍵", 48, Palette.Cinnabar));
        var grid = new GridContainer { Columns = 3, SizeFlagsHorizontal = SizeFlags.ShrinkCenter };
        grid.AddThemeConstantOverride("h_separation", 24);
        grid.AddThemeConstantOverride("v_separation", 8);
        foreach (string h in (string[])["動作", "鍵盤", "手把"]) grid.AddChild(Ui.Text(h, 24, Palette.InkSoft));
        for (int i = 0; i < PlayerInput.Actions.Length; i++)
        {
            grid.AddChild(Ui.Text(PlayerInput.Actions[i].Label, 24, Palette.Ink));
            grid.AddChild(Cell(i, false));
            grid.AddChild(Cell(i, true));
        }
        box.AddChild(grid);
        var shouts = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        shouts.AddThemeConstantOverride("separation", 12);
        for (int i = 0; i < Shouts.Lines.Count; i++)
        {
            shouts.AddChild(Ui.Text($"{Shouts.Lines[i]} {"↑→↓←"[i]}", 24, Palette.Ink));
            Button cell = Cell(PlayerInput.Actions.Length + i, false);
            cell.CustomMinimumSize = new(96, 0);
            shouts.AddChild(cell);
        }
        box.AddChild(shouts);
        box.AddChild(_hint = Ui.Centered("", 24, Palette.InkSoft));
        // 說明長短不同，寬度固定住，選一格時整張紙牌才不會跳動
        _hint.CustomMinimumSize = new(940, 0);
        Button rumble = null!;
        string RumbleText() => $"手把震動：{(settings.Rumble ? "開" : "關")}";
        rumble = Ui.Button("", () =>
        {
            PlayerInput.RumbleOn = settings.Rumble = !settings.Rumble;
            settings.Save();
            rumble.Text = RumbleText();
            PlayerInput.Rumble(.6f, .2f);
        });
        rumble.Text = RumbleText();
        box.AddChild(Ui.Row(
            rumble,
            Ui.Button("恢復預設", () => { PlayerInput.Keys.Reset(); PlayerInput.Pad.Reset(); PlayerInput.Save(settings); Refresh("已全部恢復預設"); }),
            Ui.Button("完成", Close)));
        Refresh();
        _cells[0].Button.GrabFocus();
    }

    private Button Cell(int action, bool pad)
    {
        Button b = null!;
        b = Ui.Small("", () =>
        {
            _waiting = (b, action, pad);
            b.Text = "……";
            _hint.Text = pad ? "按下手把上的新按鈕，Esc 或 Start 取消" : "按下新的按鍵，Esc 或 Start 取消";
        });
        // 十列要放得進畫面，上下留白比一般按鈕少
        foreach (string state in (string[])["normal", "hover", "pressed"]) b.AddThemeStyleboxOverride(state, Ui.Skin(state == "normal" ? "quiet" : $"quiet_{state}", 16, 6));
        _cells.Add((b, action, pad));
        return b;
    }

    private void Refresh(string? result = null)
    {
        _waiting = null;
        _hint.Text = result ?? "選一格後按下新的鍵；和別的動作重複時會自動對調。左類比固定移動，右類比固定喊話";
        foreach (var (button, action, pad) in _cells)
            button.Text = Text(action, pad);
    }

    public override void _Input(InputEvent e)
    {
        if (_waiting is not { } w)
        {
            if (!e.IsActionPressed(PlayerInput.Menu)) return;
            GetViewport().SetInputAsHandled();
            Close();
            return;
        }
        // 等待期間所有輸入都不往下傳，否則空白鍵會同時按到按鈕
        if (e is InputEventMouseMotion) return;
        GetViewport().SetInputAsHandled();
        if (e.IsActionPressed(PlayerInput.Menu) || e is InputEventMouseButton { Pressed: true }) { Refresh(); return; }
        int taken = -1;
        switch (e)
        {
            case InputEventKey { Pressed: true, PhysicalKeycode: Key.Enter or Key.KpEnter }:
                _hint.Text = "Enter 固定用來聊天，請按別的鍵";
                return;
            case InputEventKey { Pressed: true, Echo: false } key when !w.Pad && PlayerInput.AllowedKey((int)key.PhysicalKeycode):
                taken = PlayerInput.Keys.Rebind(w.Action, (int)key.PhysicalKeycode);
                break;
            case InputEventJoypadButton { Pressed: true } joy when w.Pad && PlayerInput.AllowedPad((int)joy.ButtonIndex):
                taken = PlayerInput.Pad.Rebind(w.Action, (int)joy.ButtonIndex);
                break;
            default: return;
        }
        PlayerInput.Save(settings);
        Refresh(taken < 0 ? null : $"這個鍵原本是「{NameOf(taken)}」，已經改給新的動作，「{NameOf(taken)}」現在是 {Text(taken, w.Pad)}");
    }

    private static string NameOf(int action) => action < PlayerInput.Actions.Length ? PlayerInput.Actions[action].Label : Shouts.Lines[action - PlayerInput.Actions.Length];

    private static string Text(int action, bool pad) => string.Join(" / ", pad
        ? PlayerInput.Pad[action].Select(k => PlayerInput.PadName((JoyButton)k))
        : PlayerInput.Keys[action].Select(k => PlayerInput.KeyName((Key)k)));

    private void Close() => _close();
}
