using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>多人同機時每個人的狀態牌，分在時鐘兩邊。</summary>
/// <param name="small">三個人以上時排得下的大小：不放半身像與名次。</param>
public partial class CouchPlate(int id, int seat, Profession job, bool small) : PanelContainer
{
    private readonly Label _luck = Ui.Text("", 36, Palette.Cinnabar), _place = Ui.Text("", 24, Palette.InkSoft), _skill = Ui.Text("", 24, Palette.Jade);
    private readonly TextureRect _icon = Ui.SkillIcon(job), _trick = Ui.Picture(Art.Icon(Trick.None), 2);
    private readonly AtlasTexture _portrait = Art.Portrait(job, id);
    private float _time = 1;
    private bool _dazed;
    private int _landed;

    public CouchPlate() : this(0, 0, default, false) { }

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        AddThemeStyleboxOverride("panel", Ui.Skin("plate", 9));
        _luck.CustomMinimumSize = new(54, 0);
        _place.CustomMinimumSize = new(90, 0);
        _skill.CustomMinimumSize = new(small ? 54 : 126, 0);
        _place.Visible = !small;
        _place.SizeFlagsVertical = SizeFlags.ShrinkEnd;
        var lines = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        lines.AddThemeConstantOverride("separation", 4);
        foreach (HBoxContainer row in (HBoxContainer[])[Ui.Row(Ui.Text($"{seat + 1}P", 36, Palette.Players[id]), _luck, _place), Ui.Row(_icon, _skill, _trick)])
        {
            (row.Alignment, row.MouseFilter) = (BoxContainer.AlignmentMode.Begin, MouseFilterEnum.Ignore);
            row.AddThemeConstantOverride("separation", 8);
            lines.AddChild(row);
        }
        if (small)
        {
            AddChild(lines);
            return;
        }
        HBoxContainer all = Ui.Row(Ui.Plate(Ui.Picture(_portrait, 2), "inset", 8), lines);
        all.MouseFilter = MouseFilterEnum.Ignore;
        all.AddThemeConstantOverride("separation", 8);
        AddChild(all);
    }

    public void Refresh(MatchSnapshot s, int left)
    {
        PlayerView p = s.Players[id];
        _dazed = p.Stunned;
        // 炸到人就歡呼一次
        if (p.HitsLanded > _landed) _time = 0;
        _landed = p.HitsLanded;
        _luck.Text = $"{p.Luck}";
        _place.Text = $"第 {s.Ranking().First(r => r.PlayerId == id).Rank} 名";
        bool broke = p.Profession == Profession.ShadowPuppeteer && p.Luck < Professions.DecoyCost;
        bool ready = left == 0 && !broke;
        string name = small ? "" : $"{p.Profession.Info().Skill} ";
        // 三、四人的小狀態牌技能欄只有 54px，改用兩個字避免撐寬
        _skill.Text = broke ? (small ? "缺運" : "氣運不足") : left == 0 ? $"{name}可用" : $"{name}{(left - 1) / MatchConfig.TickRate + 1} 秒";
        _skill.LabelSettings.FontColor = ready ? Palette.Jade : Palette.InkSoft;
        _icon.Modulate = ready ? Colors.White : new(.5f, .48f, .5f);
        ((AtlasTexture)_trick.Texture).Region = Art.Icon(p.Trick).Region;
        _trick.Modulate = p.Trick == Trick.None ? Colors.Transparent : Colors.White;
    }

    public override void _Process(double delta) => Art.AnimatePortrait(_portrait, _time += (float)delta, _dazed);
}
