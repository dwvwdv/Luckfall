using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>一張自己的名片：模樣、名字、稱號與生涯成績，存成圖片傳給朋友。</summary>
public static class NameCard
{
    /// <summary>在看不見的畫面裡排好再拍，不受視窗大小影響。</summary>
    public static async Task<Image> Take(Node host, Settings settings)
    {
        var view = new SubViewport { TransparentBg = true, Size = new(760, 420), CanvasItemDefaultTextureFilter = Viewport.DefaultCanvasItemTextureFilter.Nearest, RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        PanelContainer card = Ui.Plate(Face(settings), "plate", 30);
        view.AddChild(card);
        host.AddChild(view);
        // 第一格排版，第二格照內容的大小畫
        for (int i = 0; i < 3; i++)
        {
            await view.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            if (!GodotObject.IsInstanceValid(view)) return new();
            view.Size = (Vector2I)card.Size.Ceil();
        }
        Image shot = view.GetTexture().GetImage();
        view.QueueFree();
        return shot;
    }

    private static Control Face(Settings settings)
    {
        var words = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        words.AddThemeConstantOverride("separation", 8);
        words.AddChild(Ui.Text(settings.PlayerName, 48, Palette.Cinnabar));
        if (settings.Title != "")
        {
            HBoxContainer title = Ui.Row(Ui.Text(settings.Title, 36, Palette.Ink));
            if (Flourish.Of(settings.Title) != null) { title.AddChild(Flourish.Picture(settings.Title)); title.MoveChild(title.GetChild(-1), 0); }
            title.Alignment = BoxContainer.AlignmentMode.Begin;
            words.AddChild(title);
        }
        words.AddChild(Ui.Text($"打過 {Career.Count("matches")} 局　奪運 {Career.Count("wins")} 次", 24, Palette.Ink));
        words.AddChild(Ui.Text($"炸中 {Career.Count("hits")}　被炸 {Career.Count("taken")}　撿到 {Career.Count("picked")} 氣運", 24, Palette.Ink));
        int titles = TitleBook.Count(), feats = SoloRecords.Feats().Count;
        string more = string.Join("　", new[] { titles > 0 ? $"稱號 {titles} 種" : "", feats > 0 ? $"絕活 {feats} 招" : "", Career.Favorite() is { } job ? $"最常用{job.Info().Name}" : "" }.Where(t => t != ""));
        if (more != "") words.AddChild(Ui.Text(more, 24, Palette.Ink));
        words.AddChild(Ui.Text($"奪運 Luckfall　{DateTime.Now:yyyy/M/d}", 24, Palette.InkSoft));
        HBoxContainer row = Ui.Row(Ui.Plate(new Figure(settings, 6), "inset", 12), words, Ui.Picture(Art.Standing(settings.Profession, (Career.Suits(settings) >> (int)settings.Profession & 1) != 0), 3));
        row.AddThemeConstantOverride("separation", 28);
        return row;
    }
}
