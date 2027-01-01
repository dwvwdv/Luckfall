using Godot;

namespace Luckfall.Client;

/// <summary>把結算的紙牌存成圖片，方便傳給朋友看；有最佳一炸就再存一張動圖。</summary>
/// <param name="card">紙牌的內容。</param>
/// <param name="buttons">底下的按鈕列；拍的時候換成場地、遊戲名稱與日期。</param>
/// <param name="press">「存成圖片」那顆按鈕，存好後會改上面的字。</param>
public sealed class Keepsake(Control card, HBoxContainer buttons, Button press)
{
    private readonly Button _press = press;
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
    /// <summary>存好的動圖，傳給朋友時和圖片一起給。</summary>
    private string? _moving;
    /// <summary>手機沒有資料夾可開，圖片會直接出現在相簿，再按就傳給朋友。舊的安卓不讓遊戲寫相簿，那時只能分享。</summary>
    private string Stored => !Handheld.Is ? "開啟資料夾" : OS.GetSystemDir(OS.SystemDir.Pictures) is { Length: > 0 } album && _saved!.StartsWith(album) ? "已存，分享" : "分享圖片";
    private bool _busy, _developing;
    /// <summary>正在拍；這時蓋上別的頁面會被拍進去。</summary>
    public bool Busy => _busy;

    /// <summary>第一次按下存圖，之後再按就打開存放的資料夾，手機則是傳給朋友。</summary>
    public async void Save()
    {
        // 動圖還在做：這時分享出去只有圖片，朋友收不到動圖
        if (_developing && Handheld.Is) return;
        if (_saved != null && Handheld.Is) { Handheld.GiveFiles(_moving == null ? [_saved] : [_saved, _moving]); return; }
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
        foreach (LuckChart chart in Charts(paper)) chart.Told = null;
        _saved = Write(shot);
        if (_saved != null) Handheld.ShowInAlbum(_saved);
        _press.Text = _saved == null ? "存不進去" : Film == null ? Stored : "動圖製作中";
        _busy = false;
        if (_saved == null || Film == null) return;
        _developing = true;
        paper.AddChild(Film(Develop));
    }

    /// <summary>名次表寫名字，底下的「炸你」「你在」寫「炸我」「我在」；傳出原本的字，拍完放回去。</summary>
    private List<(Label, string)> Retell(Control paper)
    {
        List<(Label, string)> changed = [];
        foreach (Label line in paper.FindChildren("*", nameof(Label), true, false).OfType<Label>())
        {
            string text = line.Text, told = text == "你" && Name != "" ? Name
                : text.StartsWith("你炸 ") ? "我" + text[1..]
                // 只改這局的最高紀錄那行；名字或場地名裡剛好有「你在」的不能動
                : text.StartsWith("　你在") ? "　我在" + text[3..]
                : text.Replace(" 炸你 ", " 炸我 ");
            if (told == text) continue;
            changed.Add((line, text));
            line.Text = told;
        }
        // 翻到走勢圖時，線旁寫的「你」也換成名字
        if (Name != "") foreach (LuckChart chart in Charts(paper)) chart.Told = Name;
        return changed;
    }

    private static IEnumerable<LuckChart> Charts(Control paper) => paper.FindChildren("*", "", true, false).OfType<LuckChart>();

    /// <summary>壓縮要一兩秒，放到背景做；這段時間離開也會存完。</summary>
    private async void Develop(Gif gif)
    {
        string path = Path.ChangeExtension(_saved!, ".gif");
        bool kept = await Task.Run(() =>
        {
            try
            {
                using (var file = File.Create(path)) gif.Write(file);
                return true;
            }
            // 記憶體不夠之類的也要讓按鈕回來，不然一直寫「動圖製作中」；寫了一半的檔案不留
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or OutOfMemoryException or ArgumentException)
            {
                try { File.Delete(path); } catch (Exception gone) when (gone is IOException or UnauthorizedAccessException) { }
                return false;
            }
        });
        if (kept) Handheld.ShowInAlbum(_moving = path);
        _developing = false;
        if (GodotObject.IsInstanceValid(_press)) _press.Text = kept ? Stored : "動圖存不進去";
    }

    /// <returns>存好的完整路徑；圖片資料夾寫不進去就改存遊戲自己的資料夾，都不行則為 null。</returns>
    public static string? Write(Image shot)
    {
        foreach (string home in (string[])[OS.GetSystemDir(OS.SystemDir.Pictures), Handheld.Is ? OS.GetSystemDir(OS.SystemDir.Pictures, false) : OS.GetUserDataDir()])
        {
            if (home == "") continue;
            string folder = home.PathJoin("奪運");
            string path = folder.PathJoin($"奪運_{DateTime.Now:yyyy-MM-dd_HHmmss}.png");
            // 引擎自己的存檔在安卓的相簿資料夾會失敗，直接寫檔則可以
            try { Directory.CreateDirectory(folder); File.WriteAllBytes(path, shot.SavePngToBuffer()); return path; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return null;
    }
}
