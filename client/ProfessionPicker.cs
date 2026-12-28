using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>選職業的牌子，主選單與大廳共用。</summary>
public partial class ProfessionPicker(Settings settings) : VBoxContainer
{
    private readonly List<(Profession Job, Label Name)> _names = [];
    private readonly GridContainer _cards = new() { Columns = 4, SizeFlagsHorizontal = SizeFlags.ShrinkCenter };
    private Label _summary = null!, _skill = null!;
    private TextureRect _icon = null!;
    private Control? _corner;
    /// <summary>今日差事要用的職業，牌上蓋個字。</summary>
    private readonly Profession? _wanted = Errands.Wanted();

    private readonly ButtonGroup _group = new();

    private readonly Dictionary<Profession, AtlasTexture> _portraits = [];
    /// <summary>選定目前職業後過了幾秒；一開始直接待機。</summary>
    private float _chosen = 1;

    private bool _drawn;
    /// <summary>玩法是「抽籤上陣」，這裡選的不算：牌子變淡，說明也跟著改。</summary>
    public bool Drawn
    {
        set
        {
            if (_drawn == value) return;
            _drawn = value;
            _cards.Modulate = new(1, 1, 1, value ? .45f : 1);
            // 頁面還沒排好就設定時，排好後自己會寫
            if (IsNodeReady()) Describe();
        }
    }

    public event Action<Profession>? Picked;
    /// <summary>換了跟班或顏色。</summary>
    public event Action? Dressed;
    public Button Selected => (Button)_group.GetPressedButton();

    public ProfessionPicker() : this(new()) { }

    public override void _Ready()
    {
        AddThemeConstantOverride("separation", 10);
        _cards.AddThemeConstantOverride("h_separation", 8);
        _cards.AddThemeConstantOverride("v_separation", 8);
        foreach (Profession p in Enum.GetValues<Profession>()) _cards.AddChild(Card(p));
        AddChild(_cards);
        _icon = Ui.SkillIcon(settings.Profession);
        _skill = Ui.Text("", 24, Palette.Cinnabar);
        _summary = Ui.Text("", 24, Palette.InkSoft);
        _summary.AutowrapMode = TextServer.AutowrapMode.Arbitrary;
        // 固定兩行高，換職業時版面才不會跳動
        _summary.CustomMinimumSize = new(572, 68);
        var words = new VBoxContainer();
        words.AddThemeConstantOverride("separation", 0);
        HBoxContainer head = Ui.Row(_skill, Ui.Link("▶ 看示範", () => Top().AddChild(new DemoMenu(settings.Profession))),
            Ui.Link("▶ 換裝扮", () => Top().AddChild(new PalBook(settings, () => Dressed?.Invoke()))));
        head.Alignment = BoxContainer.AlignmentMode.Begin;
        words.AddChild(head);
        words.AddChild(_summary);
        _icon.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        AddChild(Ui.Row(_icon, words));
        if (_corner != null)
        {
            // 掛在標籤底下才不受排版管，也不占高度；說明第二行都不長，按鈕貼著第一行下緣
            _summary.AddChild(_corner);
            _corner.SetAnchorsAndOffsetsPreset(LayoutPreset.TopRight);
            (_corner.GrowHorizontal, _corner.OffsetTop) = (GrowDirection.Begin, 31);
        }
        Describe();
    }

    /// <summary>說明第二行的右邊空著，可以放一顆不寬的按鈕。</summary>
    public void AddCorner(Control item) => _corner = item;

    private Button Card(Profession p)
    {
        Button card = Ui.Button("", () => Choose(p));
        card.CustomMinimumSize = new(152, 76);
        (card.ToggleMode, card.ButtonGroup, card.ButtonPressed) = (true, _group, p == settings.Profession);
        card.AddThemeStyleboxOverride("normal", Ui.Skin("card", 8));
        card.AddThemeStyleboxOverride("hover", Ui.Skin("quiet_hover", 8));
        card.AddThemeStyleboxOverride("pressed", Ui.Skin("card_on", 8));
        card.AddThemeStyleboxOverride("hover_pressed", Ui.Skin("card_on", 8));

        AtlasTexture frames = Art.Portrait(p);
        _portraits[p] = frames;
        TextureRect portrait = Ui.Picture(frames, 2);
        portrait.Position = new(4, 6);
        card.AddChild(portrait);
        Label name = Ui.Centered(p.Info().Name, 24, Palette.Ink);
        name.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        // 靠下排，右上角留給章
        (name.OffsetLeft, name.OffsetBottom, name.VerticalAlignment) = (64, -6, VerticalAlignment.Bottom);
        card.AddChild(name);
        _names.Add((p, name));
        // 單寫「差」會被當成這個職業很差
        if (p == _wanted) Seal("今", Palette.Cinnabar);
        else if (Career.Untried(p)) Seal("新", Palette.Jade);
        return card;

        void Seal(string word, Color color)
        {
            var seal = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore };
            seal.AddThemeStyleboxOverride("panel", Ui.Box(color, 2));
            seal.AddChild(Ui.Text(word, 24, Palette.Paper));
            seal.SetAnchorsAndOffsetsPreset(LayoutPreset.TopRight, LayoutPresetMode.Minsize, 4);
            seal.GrowHorizontal = GrowDirection.Begin;
            card.AddChild(seal);
        }
    }

    /// <summary>選中的那張牌會動，其他人站著等。</summary>
    public override void _Process(double delta) => Art.AnimatePortrait(_portraits[settings.Profession], _chosen += (float)delta, job: settings.Profession);

    /// <summary>疊在上面的頁面要掛在整頁上，才蓋得住。</summary>
    private Control Top()
    {
        Control page = this;
        while (page.GetParentOrNull<Control>() is { } above) page = above;
        return page;
    }

    private void Choose(Profession p)
    {
        if (settings.Profession == p) return;
        _portraits[settings.Profession].Region = Art.Portrait(p).Region;
        settings.Profession = p;
        _chosen = 0;
        settings.Save();
        Describe();
        Picked?.Invoke(p);
    }

    private void Describe()
    {
        ProfessionInfo info = settings.Profession.Info();
        foreach (var (job, name) in _names) name.LabelSettings.FontColor = job == settings.Profession ? Palette.Paper : Palette.Ink;
        _icon.Texture = Ui.SkillTexture(settings.Profession);
        if (_drawn)
        {
            (_icon.Texture, _skill.Text, _summary.Text) = (LotCup.Icon, "抽籤上陣", "這局的職業開打時才抽；\n先選好的，換回別種玩法再用");
            return;
        }
        _skill.Text = $"{info.Skill}　冷卻 {info.CooldownTicks / MatchConfig.TickRate} 秒";
        // 照句子斷行，才不會最後剩一兩個字自成一行
        _summary.Text = info.Summary.Replace("；", "；\n");
    }
}
