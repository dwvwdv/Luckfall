using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>玩法說明：規則、福袋、職業與機關都在一頁。蓋在設定或暫停畫面上，關閉後焦點回到原本的按鈕。</summary>
public partial class RulesMenu : Panel
{
    private Action _close = null!;

    public override void _Ready()
    {
        _close = Ui.Cover(this);
        VBoxContainer box = Ui.Screen(this);
        box.AddThemeConstantOverride("separation", 8);
        box.AddChild(Ui.Centered("玩法說明", 48, Palette.Cinnabar));

        VBoxContainer rules = Column("規則",
            Item(Art.Icon(Art.Item.Coin), "每人 100 氣運開局，結束時最多的人贏"),
            Item(Art.Icon(Art.Item.Firecracker), "被炸到會掉出三成氣運，誰撿到就是誰的", "也會炸到自己，還會引爆旁邊的爆竹"),
            Item(Art.Icon(Art.Item.Ingot), "每隔一陣子降下元寶，位置會先標出來"));
        VBoxContainer bags = Column("福袋",
            Item(Art.Icon(Trick.None), "撿起福袋，下一顆爆竹會不一樣"),
            Item(Art.Icon(Trick.Big), "大爆竹：炸得特別遠"),
            Item(Art.Icon(Trick.Rocket), "沖天炮：放下往前射，拋出往上射"),
            Item(Art.Icon(Trick.Scatter), "連珠炮：一次撒出三顆"));
        var jobs = new GridContainer { Columns = 2, SizeFlagsHorizontal = SizeFlags.ShrinkCenter, SizeFlagsVertical = SizeFlags.ShrinkCenter };
        jobs.AddThemeConstantOverride("h_separation", 32);
        jobs.AddThemeConstantOverride("v_separation", 12);
        foreach (Profession p in Enum.GetValues<Profession>())
        {
            ProfessionInfo job = p.Info();
            // 說明在「；」換行，和選職業的地方一樣
            string[] parts = [.. $"{job.Name}・{job.Skill}：{job.Summary}".Split('；').SelectMany(Fold)];
            jobs.AddChild(Item(Ui.SkillTexture(p), parts[0], parts[1..]));
        }
        VBoxContainer places = Column("機關",
            Words("大鼓、布棚、染缸會把人彈高"),
            Words("氣流裡按住跳躍，一路乘風上樓"),
            Words("滾動的地面與橫風會帶著人和爆竹走"),
            Words("冰面煞不住，雲台每隔幾秒會散開"),
            Words("水裡走得慢但跳得高，洞口通往對面"),
            Words("屏風與木牆擋得住爆炸"));
        VBoxContainer talk = Column("說話",
            Words(PlayerInput.UsingTouch ? "點上方的「喊」挑一句，連線時還能打字" : PlayerInput.UsingPad ? "推右類比喊一句，朋友都看得到" : $"按 {PlayerInput.ShoutKeyNames()} 喊一句，連線時按 Enter 打字"),
            Words("想換句子到「設定」的「喊話」"));
        var left = new VBoxContainer();
        var right = new VBoxContainer();
        foreach (VBoxContainer side in (VBoxContainer[])[left, right]) side.AddThemeConstantOverride("separation", 10);
        left.AddChild(rules);
        left.AddChild(bags);
        right.AddChild(places);
        right.AddChild(talk);
        HBoxContainer body = Ui.Row(left, right);
        body.AddThemeConstantOverride("separation", 32);
        // 職業多，自己一頁
        var (heads, pages) = Ui.Tabs(("規則與機關", body), ("職業", jobs));
        box.AddChild(heads);
        box.AddChild(pages);
        Button done = Ui.Button("完成", () => _close());
        box.AddChild(Ui.Row(done, Ui.Button("看示範", () => AddChild(new DemoMenu()))));
        done.GrabFocus();
    }

    private static VBoxContainer Column(string title, params Control[] items)
    {
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 2);
        column.AddChild(Ui.Text(title, 36, Palette.Cinnabar));
        foreach (Control item in items) column.AddChild(item);
        return column;
    }

    /// <summary>兩欄並排放得下的一行，太長就在最後一個逗號後面換行；算的是全形字，英數算半個。</summary>
    private const float LineWidth = 22;

    private static IEnumerable<string> Fold(string line)
    {
        int cut = line.TrimEnd('，').LastIndexOf('，') + 1;
        return line.Sum(c => c < 128 ? .5f : 1) <= LineWidth || cut == 0 ? [line] : [.. Fold(line[..cut]), line[cut..]];
    }

    private static Label Words(string text) => Ui.Text(text, 24, Palette.Ink);

    /// <summary>左邊圖示，右邊一行到兩行字。</summary>
    private static HBoxContainer Item(Texture2D icon, string text, params string[] more)
    {
        TextureRect picture = Ui.Picture(icon, icon.GetWidth() < 24 ? 2 : 1);
        HBoxContainer row = Ui.Row(picture, Words(string.Join('\n', [text, .. more])));
        row.Alignment = BoxContainer.AlignmentMode.Begin;
        row.AddThemeConstantOverride("separation", 12);
        return row;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!PlayerInput.IsBack(e)) return;
        GetViewport().SetInputAsHandled();
        _close();
    }
}
