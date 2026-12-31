using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>選特別玩法：每一種的說明都攤開來，不必一直按到想要的那個。</summary>
public sealed partial class TwistMenu(Twist now, Action<Twist> pick) : Panel
{
    private const int Columns = 3, Wide = 372;
    private Action? _close;
    /// <summary>用手把 Back 打開的，再按一次 Back 也能關上（多人同機頁）。</summary>
    public bool BackCloses { get; init; }

    public TwistMenu() : this(Twist.None, _ => { }) { }

    public override void _Ready()
    {
        ZIndex = 20;
        _close = Ui.Cover(this);
        VBoxContainer box = Ui.Screen(this, .6f);
        box.AddChild(Ui.Centered("選玩法", 48, Palette.Cinnabar));
        box.AddChild(Ui.Centered("特別玩法不列入戰績，也不留最高紀錄", 24, Palette.InkSoft));
        var grid = new GridContainer { Columns = Columns };
        grid.AddThemeConstantOverride("h_separation", 16);
        grid.AddThemeConstantOverride("v_separation", 10);
        box.AddChild(grid);
        // 「每局不同」是輪流打其他幾種，放最後
        foreach (Twist twist in Enum.GetValues<Twist>().OrderBy(t => t == Twist.Rotate))
        {
            var (name, how) = Twists.All[(int)twist];
            Button button = Ui.Small(name, () => { Close(); pick(twist); });
            button.CustomMinimumSize = new(Wide, 0);
            if (twist == now)
                foreach (string state in (string[])["font_color", "font_hover_color", "font_focus_color"]) button.AddThemeColorOverride(state, Palette.Cinnabar);
            Label words = Ui.Centered(how == "" ? "沒有特別的規則" : how, 24, Palette.InkSoft);
            words.CustomMinimumSize = new(Wide, 40);
            var cell = new VBoxContainer();
            cell.AddThemeConstantOverride("separation", 4);
            cell.AddChild(button);
            cell.AddChild(words);
            grid.AddChild(cell);
            if (twist == now) button.GrabFocus();
        }
        Button back = Ui.Small("返回", Close);
        (back.CustomMinimumSize, back.SizeFlagsHorizontal) = (new(200, 0), SizeFlags.ShrinkCenter);
        box.AddChild(back);
    }

    public event Action? Closed;

    public void Close()
    {
        if (_close == null) return;
        Action close = _close;
        _close = null;
        close();
        Closed?.Invoke();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        bool again = BackCloses && e is InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.Back } back && !back.IsEcho() && PlayerInput.Pad.ActionFor((int)JoyButton.Back) < 0;
        if (!again && !PlayerInput.IsBack(e)) return;
        GetViewport().SetInputAsHandled();
        Close();
    }
}
