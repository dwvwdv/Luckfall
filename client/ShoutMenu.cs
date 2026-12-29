using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>挑四句放在喊話鍵上。上排是四個位置，下面是所有句子；先選位置再選句子。</summary>
public partial class ShoutMenu(Settings settings) : Panel
{
    private readonly List<Button> _slots = [], _lines = [];
    private int _slot;
    private readonly Figure _figure = new(settings, 2);
    private Action _close = null!;

    public ShoutMenu() : this(new()) { }

    public override void _Ready()
    {
        _close = Ui.Cover(this);
        VBoxContainer box = Ui.Screen(this);
        box.AddChild(Ui.Centered("喊話", 48, Palette.Cinnabar));
        box.AddChild(Ui.Centered("先選上面的位置，再挑一句放進去；連線時在大廳與結算也能喊", 24, Palette.InkSoft));
        for (int i = 0; i < Shouts.Slots; i++)
        {
            int slot = i;
            _slots.Add(Cell(() => { _slot = slot; Refresh(); }));
        }
        box.AddChild(Ui.Row([.. _slots]));
        box.AddChild(Ui.Row(Ui.Plate(_figure, "inset", 6), Ui.Text("可以選的句子，有些會帶動作", 24, Palette.InkSoft)));
        var grid = new GridContainer { Columns = Shouts.Slots, SizeFlagsHorizontal = SizeFlags.ShrinkCenter };
        grid.AddThemeConstantOverride("h_separation", 16);
        grid.AddThemeConstantOverride("v_separation", 10);
        for (int i = 0; i < Shouts.Lines.Count; i++)
        {
            int line = i;
            Button b = Cell(() => Pick(line));
            b.Text = Shouts.Lines[i];
            // 指到或選到就先做給你看
            b.MouseEntered += () => _figure.Shout(line);
            b.FocusEntered += () => _figure.Shout(line);
            _lines.Add(b);
            grid.AddChild(b);
        }
        box.AddChild(grid);
        box.AddChild(Ui.Row(
            Ui.Button("恢復預設", () => { settings.Phrases = Shouts.Pick([]); Keep(); }),
            Ui.Button("完成", () => _close())));
        Refresh();
        _slots[0].GrabFocus();
    }

    private static Button Cell(Action pressed)
    {
        Button b = Ui.Small("", pressed);
        b.CustomMinimumSize = new(210, 0);
        return b;
    }

    private void Pick(int line)
    {
        settings.Phrases = Shouts.Put(settings.Phrases, _slot, line);
        Audio.Instance?.Shout(line);
        _figure.Shout(line);
        Keep();
    }

    private void Keep()
    {
        PlayerInput.Phrases = settings.Phrases;
        settings.Save();
        Refresh();
    }

    private void Refresh()
    {
        for (int i = 0; i < _slots.Count; i++)
        {
            // 手機沒有按鍵，不寫鍵名
            _slots[i].Text = (Handheld.Is ? "" : $"{PlayerInput.ShoutKeyName(i)}　") + Shouts.Lines[settings.Phrases[i]];
            Mark(_slots[i], i == _slot, "quiet_pressed");
        }
        for (int i = 0; i < _lines.Count; i++) Mark(_lines[i], settings.Phrases.Contains(i), "quiet_hover");
    }

    /// <summary>選到的位置與已經放上去的句子換底色，一眼看得出來。</summary>
    private static void Mark(Button b, bool on, string skin) => b.AddThemeStyleboxOverride("normal", Ui.Skin(on ? skin : "quiet", 16, 12));

    public override void _UnhandledInput(InputEvent e)
    {
        if (!PlayerInput.IsBack(e)) return;
        GetViewport().SetInputAsHandled();
        _close();
    }
}
