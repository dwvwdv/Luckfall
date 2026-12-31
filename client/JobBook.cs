using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>玩法說明的「職業」頁：左邊選職業，右邊看立繪、個性與技能。</summary>
public sealed partial class JobBook : HBoxContainer
{
    private const int Height = 336;
    /// <summary>每個職業一句話，順序同 <see cref="Profession"/>。</summary>
    private static readonly string[] Sayings =
    [
        "黃符一貼，滿場的爆竹都聽他的。", "站在哪裡，哪裡就是風水寶地。", "天機不可洩漏，不過她先看過了。", "沒有法術，只有跑得比別人快的腿。",
        "你追的那一個，多半是紙做的。", "敲過的更還能再敲一次。", "走路看腳下，她種的東西不能踩。", "沒有路就搭一條，路太順就擋起來。",
    ];

    private readonly AtlasTexture _figure = Art.Standing(default);
    private readonly TextureRect _icon = Ui.SkillIcon(default);
    private readonly Label _name = Ui.Text("", 36, Palette.Cinnabar), _saying = Ui.Text("", 24, Palette.InkSoft), _skill = Ui.Text("", 24, Palette.Cinnabar), _summary = Ui.Text("", 24, Palette.Ink);

    private Button _suit = null!;
    private bool _suited;

    /// <summary>正在看的職業。</summary>
    public Profession Job { get; private set; }

    public override void _Ready()
    {
        (Alignment, SizeFlagsVertical) = (AlignmentMode.Center, SizeFlags.ShrinkCenter);
        AddThemeConstantOverride("separation", 28);
        var cards = new GridContainer { Columns = 2, SizeFlagsVertical = SizeFlags.ShrinkCenter };
        cards.AddThemeConstantOverride("h_separation", 8);
        cards.AddThemeConstantOverride("v_separation", 8);
        var group = new ButtonGroup();
        foreach (Profession job in Enum.GetValues<Profession>())
        {
            Button card = Ui.Small(job.Info().Name, () => { });
            (card.ToggleMode, card.ButtonGroup, card.ButtonPressed, card.CustomMinimumSize) = (true, group, job == Job, new(132, 72));
            // 移到哪個就看哪個，不必再按一次
            card.FocusEntered += () => card.ButtonPressed = true;
            card.Toggled += on => { if (on) Show(job); };
            cards.AddChild(card);
        }
        AddChild(cards);
        PanelContainer frame = Ui.Plate(Ui.Picture(_figure, 3), "inset", 12);
        frame.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        AddChild(frame);
        var words = new VBoxContainer { CustomMinimumSize = new(500, Height), Alignment = AlignmentMode.Center };
        words.AddThemeConstantOverride("separation", 12);
        HBoxContainer skill = Ui.Row(_icon, _skill);
        skill.Alignment = AlignmentMode.Begin;
        _suit = Ui.Link("", () => { _suited = !_suited; Show(Job); });
        _suit.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        foreach (Control c in (Control[])[_name, _saying, skill, _summary, _suit]) words.AddChild(c);
        _summary.AutowrapMode = TextServer.AutowrapMode.Arbitrary;
        // 固定兩行高，換職業時字才不會上下跳
        _summary.CustomMinimumSize = new(500, 68);
        AddChild(words);
        Show(Job);
    }

    private void Show(Profession job)
    {
        Job = job;
        ProfessionInfo info = job.Info();
        _figure.Region = Art.Standing(job, _suited).Region;
        int wins = Career.WonAs(job);
        _suit.Text = (_suited ? "▶ 看便服" : "▶ 看名家裝") + (wins < Titles.MasteryWins ? $"　名家裝：奪運 {wins}/{Titles.MasteryWins} 次" : "　名家裝：已練成");
        _icon.Texture = Ui.SkillTexture(job);
        (_name.Text, _saying.Text) = (info.Name, Sayings[(int)job]);
        _skill.Text = $"{info.Skill}　冷卻 {info.CooldownTicks / MatchConfig.TickRate} 秒";
        _summary.Text = info.Summary.Replace("；", "\n");
    }
}
