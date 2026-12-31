using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>今日差事的進度與集到的章。進度過了今天就重來；章記在 <see cref="Career"/>，換裝置也算得到。</summary>
public static partial class Errands
{
    private const string Path = "user://errands.cfg", Today = "today";
    /// <summary>章在生涯成績裡的名字。</summary>
    public const string Stamps = "stamps";

    /// <summary>打完一局記一次，回傳要在結算說的話，沒有剛做完的就是空字串。</summary>
    public static string Add(Outing outing)
    {
        // 只看一次今天是幾號，剛好跨過午夜也不會記到兩天
        DateOnly day = DateOnly.FromDateTime(DateTime.Now);
        Errand[] list = Errand.On(day);
        int[] before = Load(day), after = [.. before.Select((n, i) => Math.Min(list[i].Need, n + list[i].Gain(outing)))];
        var file = new ConfigFile();
        file.SetValue(Today, "day", day.DayNumber);
        file.SetValue(Today, "done", after);
        file.SetValue(Today, "texts", list.Select(e => e.Text).ToArray());
        file.Store(Path);
        bool Done(int[] at, int i) => at[i] >= list[i].Need;
        string[] fresh = [.. Enumerable.Range(0, list.Length).Where(i => Done(after, i) && !Done(before, i)).Select(i => list[i].Text)];
        if (fresh.Length == 0) return "";
        int left = Enumerable.Range(0, list.Length).Count(i => !Done(after, i));
        if (left > 0) return fresh.Length > 1 ? $"差事完成 {fresh.Length} 件" : $"差事完成：{fresh[0]}";
        Career.Bump(Stamps);
        return $"今日差事全部完成，蓋第 {Career.Count(Stamps)} 個章";
    }

    /// <summary>今天的差事還差哪個職業沒用，做完了就是 null。</summary>
    public static Profession? Wanted() => Undone().Select(e => e.Job).FirstOrDefault(j => j != null);

    /// <summary>今天要去哪張場地使出絕活，不必或使過了就是 null。</summary>
    public static ArenaMap? WantedPlace() => Undone().Select(e => e.Place).FirstOrDefault(p => p != null);

    private static IEnumerable<Errand> Undone()
    {
        DateOnly day = DateOnly.FromDateTime(DateTime.Now);
        int[] done = Load(day);
        return Errand.On(day).Where((e, i) => done[i] < e.Need);
    }

    private static int[] Load(DateOnly day)
    {
        var file = new ConfigFile();
        bool today = file.Load(Path) == Error.Ok && file.GetValue(Today, "day", 0).AsInt32() == day.DayNumber;
        int[] done = today ? file.GetValue(Today, "done", System.Array.Empty<int>()).AsInt32Array() : [];
        if (done.Length != Errand.PerDay) return new int[Errand.PerDay];
        // 同一天換了版本，那一格的差事可能換了（例如過節才有的），舊的進度不能算到新的差事上；舊存檔沒有記差事，照舊沿用
        string[] texts = file.GetValue(Today, "texts", System.Array.Empty<string>()).AsStringArray();
        if (texts.Length != Errand.PerDay) return done;
        Errand[] list = Errand.On(day);
        return [.. done.Select((n, i) => texts[i] == list[i].Text ? n : 0)];
    }

    /// <summary>主頁右下角的牌子：三件差事各做到哪，還有集了幾個章。</summary>
    public static PanelContainer Card()
    {
        DateOnly day = DateOnly.FromDateTime(DateTime.Now);
        Errand[] list = Errand.On(day);
        int[] done = Load(day);
        var words = new VBoxContainer();
        words.AddThemeConstantOverride("separation", 0);
        int stamps = Career.Count(Stamps);
        words.AddChild(Line("今日差事", stamps == 0 ? "三件都做完蓋一個章" : $"{stamps} 個章", new("f0c860"), new("f0c860")));
        for (int i = 0; i < list.Length; i++)
        {
            bool ok = done[i] >= list[i].Need;
            Color ink = ok ? new("8fd0a0") : Palette.Paper;
            words.AddChild(Line(list[i].Text, ok ? "完成" : $"{done[i]} / {list[i].Need}", ink, ink));
        }
        // 都換到了就只寫總數，不再擺空格
        if (PalBook.NextByStamps(stamps) is { } next)
        {
            words.AddChild(new StampRow(stamps));
            words.AddChild(Ui.Text(next, 24, Palette.PaperShade));
        }
        PanelContainer plate = Ui.Plate(words, "button", 14);
        plate.MouseFilter = Control.MouseFilterEnum.Ignore;
        return plate;
    }

    private static HBoxContainer Line(string left, string right, Color a, Color b)
    {
        var line = new HBoxContainer();
        line.AddThemeConstantOverride("separation", 32);
        Label name = Ui.Text(left, 24, a);
        name.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        line.AddChild(name);
        line.AddChild(Ui.Text(right, 24, b));
        return line;
    }

    /// <summary>集章格：蓋過的是紅印，換得到跟班的那兩格框成金色。</summary>
    private partial class StampRow(int stamps) : Control
    {
        private const int Box = 22, Gap = 6;

        public StampRow() : this(0) { }

        public override void _Ready() => (MouseFilter, CustomMinimumSize) = (MouseFilterEnum.Ignore, new(PalBook.MoreStamps * (Box + Gap), Box + 12));

        public override void _Draw()
        {
            for (int i = 0; i < PalBook.MoreStamps; i++)
            {
                var box = new Rect2(i * (Box + Gap), 6, Box, Box);
                bool prize = i + 1 is PalBook.FirstStamps or PalBook.MoreStamps;
                DrawRect(box, prize ? Palette.Gold : Palette.InkSoft);
                DrawRect(box.Grow(-2), i < stamps ? Palette.Cinnabar : Palette.Ink);
                if (i >= stamps) continue;
                // 印面刻一枚方孔錢，像素對齊兩倍大
                DrawRect(box.Grow(-6), Palette.Paper);
                DrawRect(box.Grow(-9), Palette.Cinnabar);
            }
        }
    }
}
