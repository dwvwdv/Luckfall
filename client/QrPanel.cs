using Godot;

namespace Luckfall.Client;

/// <summary>整頁秀出 QR 碼，給旁邊的人用手機掃。</summary>
public partial class QrPanel(bool[,] code, string title, string[] lines) : Panel
{
    private const int CellPixels = 8, Margin = 4;
    private Action _close = null!;

    public QrPanel() : this(new bool[0, 0], "", []) { }

    public override void _Ready()
    {
        _close = Ui.Cover(this);
        VBoxContainer box = Ui.Screen(this);
        box.AddChild(Ui.Centered(title, 48, Palette.Cinnabar));
        int size = code.GetLength(0) + Margin * 2;
        Image image = Image.CreateEmpty(size, size, false, Image.Format.L8);
        image.Fill(Colors.White);
        for (int y = 0; y < code.GetLength(0); y++)
            for (int x = 0; x < code.GetLength(1); x++)
                if (code[y, x]) image.SetPixel(x + Margin, y + Margin, Colors.Black);
        box.AddChild(new TextureRect
        {
            Texture = ImageTexture.CreateFromImage(image), TextureFilter = TextureFilterEnum.Nearest,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, CustomMinimumSize = Vector2.One * size * CellPixels, SizeFlagsHorizontal = SizeFlags.ShrinkCenter,
        });
        foreach (string line in lines) box.AddChild(Ui.Centered(line, 24, Palette.InkSoft));
        Button back = Ui.Button("返回", _close);
        box.AddChild(Ui.Row(back));
        back.GrabFocus();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!PlayerInput.IsBack(e)) return;
        GetViewport().SetInputAsHandled();
        _close();
    }
}
