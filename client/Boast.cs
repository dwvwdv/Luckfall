using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>結算揭曉後，冠軍的立繪在頒獎台上方亮相並說一句得意話。放不下就不出現，不擠到標題和成績表。</summary>
public partial class Boast : HBoxContainer
{
    /// <summary>順序同 <see cref="Profession"/>。</summary>
    private static readonly string[] Words =
    [
        "符貼得準，運自然來。", "好運都流到我這裡了。", "昨晚就算到是我贏。", "沒有法術也能贏！",
        "你們炸的是紙人喔。", "再敲一次，還是我贏。", "踩到的人，謝謝啦。", "台搭得穩，站得就高。",
    ];

    private const int Gap = 8;
    private readonly Control _podium = null!, _title = null!, _table = null!, _paper = null!;

    public Boast() { }

    /// <param name="paper">整張紙牌，立繪不能超出它的上緣。</param>
    public Boast(Profession job, bool suit, Control podium, Control title, Control table, Control paper)
    {
        (_podium, _title, _table, _paper) = (podium, title, table, paper);
        MouseFilter = MouseFilterEnum.Ignore;
        Modulate = Colors.Transparent;
        AddThemeConstantOverride("separation", Gap);
        AtlasTexture bust = Art.Standing(job, suit);
        bust.Region = new(bust.Region.Position, new(96, 62));
        AddChild(Ui.Picture(bust, 2));
        Label words = Ui.Text(Words[(int)job].Replace("，", "，\n"), 24, Palette.Ink);
        PanelContainer bubble = Ui.Plate(words, "inset", 8);
        bubble.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        bubble.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(bubble);
    }

    public override void _Ready() => CreateTween().TweenProperty(this, "modulate", Colors.White, .3f);

    /// <summary>標題揭曉時會換字、視窗也可能改大小，所以跟著它們排。</summary>
    public override void _Process(double delta)
    {
        Rect2 stand = _podium.GetGlobalRect();
        Vector2 size = GetCombinedMinimumSize();
        // 標題的框比字寬，只避開字
        float words = _title.GetGlobalRect().GetCenter().X - _title.GetMinimumSize().X / 2;
        float right = Mathf.Min(words, _table.GetGlobalRect().Position.X) - Gap;
        GlobalPosition = new(Mathf.Min(stand.Position.X, right - size.X), stand.Position.Y - size.Y - 2);
        Rect2 paper = _paper.GetGlobalRect();
        Visible = GlobalPosition.X >= paper.Position.X + Gap && GlobalPosition.Y >= paper.Position.Y + Gap;
    }
}
