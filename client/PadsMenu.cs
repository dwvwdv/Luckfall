using Godot;

namespace Luckfall.Client;

/// <summary>調整螢幕操作鈕：直接拖到順手的位置，也能換大小與左右手。放手就存好，回到對局就是這個樣子。</summary>
public partial class PadsMenu(Settings settings) : Panel
{
    private Action _close = null!;

    public PadsMenu() : this(new()) { }

    public override void _Ready()
    {
        _close = Ui.Cover(this);
        Ui.Backdrop(this);

        var pad = new TouchPad(settings.Profession, false, false, bare: true) { Arranging = true };
        pad.Arranged += Save;
        AddChild(pad);
        // 和對局裡一樣讓開瀏海，看到的位置才是真的
        var (left, right) = Handheld.SafeSides(GetViewport());
        (pad.OffsetLeft, pad.OffsetRight) = (left, -right);

        string Size() => $"大小：{TouchPad.SizeName}";
        string Hand() => $"慣用手：{(settings.Lefty ? "左" : "右")}";
        Button size = null!, hand = null!;
        size = Ui.Small(Size(), () => { TouchPad.NextSize(); size.Text = Size(); Save(); });
        hand = Ui.Small(Hand(), () => { TouchPad.Lefty = settings.Lefty = !settings.Lefty; hand.Text = Hand(); Save(); });
        Button done = Ui.Small("完成", () => _close());
        foreach (Button b in (Button[])[size, hand]) b.CustomMinimumSize = new(150, 0);
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 10);
        box.AddChild(Ui.Centered("拖動圓盤或圓鈕，放到順手的位置", 24, Palette.Ink));
        box.AddChild(Ui.Row(size, hand, Ui.Small("回到原位", () => { TouchPad.Place([]); Save(); }), done));
        PanelContainer plate = Ui.Plate(box, "plate", 18);
        plate.SetAnchorsAndOffsetsPreset(LayoutPreset.CenterTop, LayoutPresetMode.Minsize, 12);
        AddChild(plate);
        done.GrabFocus();

        void Save()
        {
            (settings.PadSize, settings.PadMoves) = (TouchPad.SizeIndex, TouchPad.Moves);
            settings.Save();
            pad.QueueRedraw();
        }
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!PlayerInput.IsBack(e)) return;
        GetViewport().SetInputAsHandled();
        _close();
    }
}
