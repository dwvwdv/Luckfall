using Godot;

namespace Luckfall.Client;

/// <summary>把結算的紙牌存成圖片，方便傳給朋友看；有最佳一炸就再存一張動圖。</summary>
/// <param name="card">紙牌的內容。</param>
/// <param name="buttons">底下的按鈕列，最後一個是「存成圖片」；拍的時候換成場地、遊戲名稱與日期。</param>
public sealed class Keepsake(Control card, HBoxContainer buttons)
{
    private readonly Button _press = buttons.GetChild<Button>(-1);
    /// <summary>另外要從圖片裡拿掉的東西，朋友看了用不到。</summary>
    public Control[] Hide { private get; init; } = [];
    /// <summary>名次全部揭曉了沒；太早按就等一下再拍。</summary>
    public Func<bool> Ready { private get; init; } = () => true;
    /// <summary>在哪裡、用什麼設定打的，寫在圖片底下，朋友才知道是不是同一種局。</summary>
    public string Place { private get; init; } = "";
    /// <summary>自己的名字。畫面上叫「你」的地方，拍照時換成朋友看得懂的說法。</summary>
    public string Name { private get; init; } = "";
    /// <summary>開始在背景拍最佳一炸，拍完交出動圖；這局沒有就是 null。</summary>
    public Func<Action<Gif>, Node>? Film { private get; init; }
    private string? _saved;
    /// <summary>手機沒有資料夾可開，圖片會直接出現在相簿。</summary>
    private static string Stored => Handheld.Is ? "已存到相簿" : "開啟資料夾";
    private bool _busy;

    /// <summary>第一次按下存圖，之後再按就打開存放的資料夾。</summary>
    public async void Save()
    {
        if (_saved != null && Handheld.Is) return;
        if (_saved != null) { OS.ShellShowInFileManager(_saved); return; }
        if (_busy) return;
        _busy = true;
        while (!Ready())
        {
            await _press.ToSignal(_press.GetTree(), SceneTree.SignalName.ProcessFrame);
            if (!GodotObject.IsInstanceValid(_press) || !_press.IsInsideTree()) return;
        }
        Control paper = card;
        while (paper is not PanelContainer) paper = paper.GetParent<Control>();
        List<(Label Line, string Text)> mine = Retell(paper);
        // 名字比「你」長，等紙牌重新排好才知道按鈕在哪裡
        await paper.ToSignal(paper.GetTree(), SceneTree.SignalName.ProcessFrame);
        if (!GodotObject.IsInstanceValid(paper) || !paper.IsInsideTree()) return;
        Label mark = Ui.Centered($"{Place}\n奪運 Luckfall　{DateTime.Now:yyyy/M/d}", 24, Palette.InkSoft);
        mark.VerticalAlignment = VerticalAlignment.Center;
        // 紙牌的上一層會自動排版，加在再上一層才能自己擺位置
        paper.GetParent().GetParent().AddChild(mark);
        (mark.GlobalPosition, mark.Size) = (buttons.GlobalPosition, buttons.Size);
        buttons.Modulate = Colors.Transparent;
        foreach (Control c in Hide) c.Modulate = Colors.Transparent;
        Viewport view = paper.GetViewport();
        await view.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        // 等畫面的時候可能已經離開結算
        if (!GodotObject.IsInstanceValid(paper) || !paper.IsInsideTree()) return;
        Image shot = view.GetTexture().GetImage();
        mark.QueueFree();
        buttons.Modulate = Colors.White;
        foreach (Control c in Hide) c.Modulate = Colors.White;
        // 視窗大小不一定是 1280x720，換算成實際的像素
        Rect2 area = view.GetFinalTransform() * paper.GetGlobalRect();
        var all = new Rect2I(Vector2I.Zero, shot.GetSize());
        shot = shot.GetRegion(new Rect2I((Vector2I)area.Position.Round(), (Vector2I)area.Size.Round()).Intersection(all));
        foreach (var (line, text) in mine) line.Text = text;
        _saved = Write(shot);
        _press.Text = _saved == null ? "存不進去" : Film == null ? Stored : "動圖製作中";
        _busy = false;
        if (_saved != null && Film != null) paper.AddChild(Film(Develop));
    }

    /// <summary>名次表寫名字，底下的「炸你」「你在」寫「炸我」「我在」；傳出原本的字，拍完放回去。</summary>
    private List<(Label, string)> Retell(Control paper)
    {
        List<(Label, string)> changed = [];
        foreach (Label line in paper.FindChildren("*", nameof(Label), true, false).OfType<Label>())
        {
            string text = line.Text, told = text == "你" && Name != "" ? Name
                : text.StartsWith("你炸 ") ? "我" + text[1..]
                : text.Replace(" 炸你 ", " 炸我 ").Replace("你在", "我在");
            if (told == text) continue;
            changed.Add((line, text));
            line.Text = told;
        }
        return changed;
    }

    /// <summary>壓縮要一兩秒，放到背景做；這段時間離開也會存完。</summary>
    private async void Develop(Gif gif)
    {
        string path = Path.ChangeExtension(_saved!, ".gif");
        bool kept = await Task.Run(() =>
        {
            try
            {
                using var file = File.Create(path);
                gif.Write(file);
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        });
        if (GodotObject.IsInstanceValid(_press)) _press.Text = kept ? Stored : "動圖存不進去";
    }

    /// <returns>存好的完整路徑；圖片資料夾寫不進去就改存遊戲自己的資料夾，都不行則為 null。手機的那個資料夾別的程式打不開，所以不用。</returns>
    private static string? Write(Image shot)
    {
        foreach (string home in (string[])[OS.GetSystemDir(OS.SystemDir.Pictures), .. Handheld.Is ? (string[])[] : [OS.GetUserDataDir()]])
        {
            if (home == "") continue;
            string folder = home.PathJoin("奪運");
            if (DirAccess.MakeDirRecursiveAbsolute(folder) != Error.Ok) continue;
            string path = folder.PathJoin($"奪運_{DateTime.Now:yyyy-MM-dd_HHmmss}.png");
            if (shot.SavePng(path) == Error.Ok) return path;
        }
        return null;
    }
}
