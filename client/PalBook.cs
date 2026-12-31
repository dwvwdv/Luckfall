using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>跟班要怎麼得到、得到了哪些，以及挑選的頁面。條件都從已經在記的成績算，不另外存進度。</summary>
public partial class PalBook(Settings settings, Action? changed = null) : Panel
{
    private const string Path = "user://pals.cfg", Section = "met";
    private const int Columns = 4;

    public const int FirstStamps = 3, MoreStamps = 10;

    /// <summary>順序同 <see cref="Pals.Names"/> 去掉第一個。</summary>
    private static readonly (string How, int Need, Func<int> Now)[] Ways =
    [
        ("打完 3 局", 3, () => Career.Count("matches")),
        ("撿到 1000 氣運", 1000, () => Career.Count("picked")),
        ("奪運 3 次", 3, () => Career.Count("wins")),
        ("炸中 100 次", 100, () => Career.Count("hits")),
        ("闖關過 3 關", 3, () => new Trail().Best),
        ("被炸 100 次", 100, () => Career.Count("taken")),
        ("會 5 張場地的絕活", 5, () => SoloRecords.Feats().Count),
        ("收集 10 個稱號", 10, TitleBook.Count),
        ("差事蓋 3 個章", FirstStamps, () => Career.Count(Errands.Stamps)),
        ("差事蓋 10 個章", MoreStamps, () => Career.Count(Errands.Stamps)),
        ("用更夫打完 10 局", 10, () => Career.PlayedAs(Profession.NightWatchman)),
        ("用蠱師打完 10 局", 10, () => Career.PlayedAs(Profession.GuWitch)),
        ("用木匠打完 10 局", 10, () => Career.PlayedAs(Profession.Carpenter)),
        ("打完 50 局", 50, () => Career.Count("matches")),
        ("撿到 10000 氣運", 10000, () => Career.Count("picked")),
        ("奪運 20 次", 20, () => Career.Count("wins")),
    ];

    private readonly List<(int Pal, Label Mark)> _marks = [];
    private readonly List<PanelContainer> _chips = [];
    private readonly Figure _me = new(settings, 2);
    private Button _keep = null!, _suit = null!;
    private readonly int _wins = Career.WonAs(settings.Profession);
    /// <summary>存好的名片；換了裝扮就要重存。</summary>
    private string? _kept;
    private Action _close = null!;

    public PalBook() : this(new()) { }

    private static bool Has(int pal) => Ways[pal - 1] is var way && way.Now() >= way.Need;

    /// <summary>再集幾個章會有誰跟來，都跟來了就是 null。</summary>
    public static string? NextByStamps(int stamps) =>
        stamps < FirstStamps ? $"再 {FirstStamps - stamps} 個章，「小風車」就跟著你" : stamps < MoreStamps ? $"再 {MoreStamps - stamps} 個章，「月兔」就跟著你" : null;

    /// <summary>上次問過之後才得到的，問完就記下來。</summary>
    public static int[] Fresh()
    {
        var file = new ConfigFile();
        file.Load(Path);
        int[] news = [.. Enumerable.Range(1, Ways.Length).Where(i => !file.HasSectionKey(Section, Pals.Names[i]) && Has(i))];
        if (news.Length == 0) return [];
        foreach (int i in news) file.SetValue(Section, Pals.Names[i], true);
        file.Store(Path);
        return news;
    }

    public override void _Ready()
    {
        _close = Ui.Cover(this);
        VBoxContainer box = Ui.Screen(this);
        box.AddChild(Ui.Centered("裝扮", 48, Palette.Cinnabar));
        box.AddChild(Ui.Centered("連線時朋友也看得到；選了同一個顏色，先進房的先拿", 24, Palette.InkSoft));
        var grid = new GridContainer { Columns = Columns, SizeFlagsHorizontal = SizeFlags.ShrinkCenter };
        grid.AddThemeConstantOverride("h_separation", 10);
        grid.AddThemeConstantOverride("v_separation", 12);
        for (int i = 1; i <= Ways.Length; i++) grid.AddChild(Card(i));
        box.AddChild(grid);
        Button done = Ui.Button("完成", () => _close());
        var dyes = new HBoxContainer();
        dyes.AddThemeConstantOverride("separation", 4);
        for (int i = 1; i <= Palette.Dyes.Count; i++) dyes.AddChild(Swatch(i));
        _keep = Ui.Small("", Keep);
        _suit = Ui.Small("", Suit);
        box.AddChild(Ui.Row(_me, _suit, dyes, _keep, done));
        // 色票比兩旁的按鈕矮，引擎找左右鄰居時會整排跳過
        Button first = Pick(_chips[0]), last = Pick(_chips[^1]);
        _suit.FocusNeighborRight = _suit.GetPathTo(first);
        _keep.FocusNeighborLeft = _keep.GetPathTo(last);
        // 從色票往回也要回到旁邊的按鈕
        first.FocusNeighborLeft = first.GetPathTo(_suit);
        last.FocusNeighborRight = last.GetPathTo(_keep);
        Refresh();
        done.GrabFocus();

        static Button Pick(Node plate) => plate.FindChildren("*", "Button", true, false).OfType<Button>().First();
    }

    /// <summary>練成了就換穿，還沒練成只在這一頁試穿。</summary>
    private void Suit()
    {
        if (_wins < Titles.MasteryWins)
        {
            _me.Trying = !_me.Trying;
            Refresh();
            return;
        }
        settings.Suit = !settings.Suit;
        settings.Save();
        Refresh();
        changed?.Invoke();
    }

    /// <summary>再按一次就不指定。</summary>
    private Control Swatch(int dye)
    {
        var chip = new ColorRect { Color = Palette.Dyes[dye - 1], CustomMinimumSize = new(28, 36), MouseFilter = MouseFilterEnum.Ignore };
        PanelContainer plate = Ui.Plate(chip, "inset", 10);
        Ui.Cover(plate, () =>
        {
            settings.Dye = settings.Dye == dye ? 0 : dye;
            settings.Save();
            Refresh();
            changed?.Invoke();
        });
        _chips.Add(plate);
        return plate;
    }

    private Control Card(int pal)
    {
        (string how, int need, Func<int> now) = Ways[pal - 1];
        bool has = Has(pal);
        TextureRect picture = PalView.Picture(pal, 4);
        // 還沒得到的只看得到影子
        if (!has) picture.Modulate = new(Palette.Ink, .35f);
        Label name = Ui.Text(Pals.Names[pal], 24, has ? Palette.Ink : Palette.InkSoft), mark = Ui.Text(has ? "" : $"{Math.Min(now(), need)} / {need}", 24, has ? Palette.Jade : Palette.InkSoft);
        name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var top = new HBoxContainer();
        top.AddChild(name);
        top.AddChild(mark);
        var words = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        words.AddThemeConstantOverride("separation", 4);
        words.AddChild(top);
        words.AddChild(Ui.Text(how, 24, Palette.InkSoft));
        var both = new HBoxContainer();
        both.AddThemeConstantOverride("separation", 12);
        both.AddChild(picture);
        both.AddChild(words);
        PanelContainer card = Ui.Plate(both, "inset", 14);
        card.CustomMinimumSize = new(292, 0);
        if (!has) return card;
        _marks.Add((pal, mark));
        Ui.Cover(card, () =>
        {
            settings.Pal = settings.Pal == pal ? 0 : pal;
            settings.Save();
            Refresh();
            changed?.Invoke();
        });
        return card;
    }

    private void Refresh()
    {
        foreach (var (pal, mark) in _marks) mark.Text = settings.Pal == pal ? "帶著" : "帶上";
        for (int i = 0; i < _chips.Count; i++) _chips[i].SelfModulate = settings.Dye == i + 1 ? Palette.Gold * 1.6f : Colors.White;
        _suit.Text = _wins < Titles.MasteryWins ? $"名家裝 {_wins}/{Titles.MasteryWins} 勝" : settings.Suit ? "換回便服" : "穿名家裝";
        _me.Cheer();
        (_kept, _keep.Text) = (null, "存成名片");
        _changes++;
    }

    /// <summary>換過幾次裝扮；拍名片途中又換了，拍到的就不是現在的樣子。</summary>
    private int _changes;

    private async void Keep()
    {
        if (_kept != null)
        {
            if (Handheld.Is) Handheld.GiveFiles([_kept]); else OS.ShellShowInFileManager(_kept);
            return;
        }
        _keep.Disabled = true;
        int before = _changes;
        Image shot = await NameCard.Take(this, settings);
        if (!IsInstanceValid(this) || !IsInsideTree()) return;
        _keep.Disabled = false;
        // 拍的時候又換了顏色或跟班，這張不算，按鈕照舊是「存成名片」
        if (_changes != before) return;
        _kept = Keepsake.Write(shot);
        if (_kept != null) Handheld.ShowInAlbum(_kept);
        _keep.Text = _kept == null ? "存不進去" : Handheld.Is ? "傳給朋友" : "開啟資料夾";
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!PlayerInput.IsBack(e)) return;
        GetViewport().SetInputAsHandled();
        _close();
    }
}
