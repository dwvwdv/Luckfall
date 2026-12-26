using System.Text;
using Godot;

namespace Luckfall.Client;

/// <summary>
/// 字型、引擎與程式庫的授權全文。電腦版的壓縮檔另外附了字型的授權檔，手機版只有一個安裝檔，只能在這裡看。
/// 授權檔不是引擎認得的資源，要寫在匯出設定的 include_filter 才會包進去。
/// </summary>
public partial class LicenseMenu : Panel
{
    private static readonly (string Name, Func<string> Text)[] Parts =
    [
        ("字型", () => string.Join("\n\n\n", new[] { "OFL.txt", "LICENSES/ark-pixel/OFL.txt", "LICENSES/cubic-11/OFL.txt", "LICENSES/galmuri/LICENSE.txt" }.Select(f => Read($"fonts/{f}")))),
        ("Godot", EngineText),
        (".NET", () => Read("licenses/dotnet.txt")),
        ("Nakama", () => Read("licenses/nakama.txt")),
    ];

    private readonly VBoxContainer _text = new();
    private readonly ScrollContainer _scroll = new() { CustomMinimumSize = new(1080, 480), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
    private readonly Button[] _tabs = new Button[Parts.Length];
    private Action _close = null!;
    private float _scrolled;

    public override void _Ready()
    {
        _close = Ui.Cover(this);
        VBoxContainer box = Ui.Screen(this);
        box.AddChild(Ui.Centered("授權", 48, Palette.Cinnabar));
        _text.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _text.AddThemeConstantOverride("separation", 0);
        _scroll.AddChild(_text);
        box.AddChild(_scroll);
        for (int i = 0; i < Parts.Length; i++)
        {
            int part = i;
            _tabs[i] = Ui.Small(Parts[i].Name, () => Show(part));
        }
        box.AddChild(Ui.Row([.. _tabs, Ui.Button("完成", () => _close())]));
        Show(0);
        _tabs[0].GrabFocus();
    }

    private void Show(int part)
    {
        foreach (Node old in _text.GetChildren()) old.QueueFree();
        // 全文有幾千行，分段放才不必每格都畫整份
        foreach (string[] lines in Parts[part].Text().Split('\n').Chunk(40))
        {
            Label label = Ui.Text(string.Join('\n', lines), 24, Palette.Ink);
            label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _text.AddChild(label);
        }
        _scroll.ScrollVertical = 0;
        _scrolled = 0;
    }

    /// <summary>按鈕排成一排，上下鍵空著，拿來捲動。</summary>
    public override void _Process(double delta)
    {
        float move = Input.GetAxis("ui_up", "ui_down");
        if (move == 0)
        {
            _scrolled = _scroll.ScrollVertical;
            return;
        }
        _scrolled = Mathf.Max(0, _scrolled + move * 900 * (float)delta);
        _scroll.ScrollVertical = (int)_scrolled;
        _scrolled = Mathf.Min(_scrolled, _scroll.ScrollVertical + 1);
    }

    private static string Read(string file) => Godot.FileAccess.GetFileAsString($"res://assets/{file}").Trim();

    /// <summary>引擎自己與它用到的程式庫，內容由引擎提供，換版本時不必跟著改。</summary>
    private static string EngineText()
    {
        var text = new StringBuilder(Engine.GetLicenseText()).Append("\n\n");
        foreach (var component in Engine.GetCopyrightInfo())
        {
            text.Append('\n').Append(component["name"].AsString()).Append('\n');
            foreach (var part in component["parts"].AsGodotArray<Godot.Collections.Dictionary>())
            {
                foreach (string owner in part["copyright"].AsStringArray()) text.Append("  © ").Append(owner).Append('\n');
                text.Append("  License: ").Append(part["license"].AsString()).Append('\n');
            }
        }
        foreach (var (name, license) in Engine.GetLicenseInfo()) text.Append("\n\n").Append(name.AsString()).Append("\n\n").Append(license.AsString());
        return text.ToString();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!PlayerInput.IsBack(e)) return;
        GetViewport().SetInputAsHandled();
        _close();
    }
}
