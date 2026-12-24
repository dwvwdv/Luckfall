using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>第一次單機遊玩時的操作提示：做到一步才換下一步，不暫停也不擋操作。全部做完後不再出現。</summary>
public partial class Coach(Settings settings, Profession profession, int localId) : PanelContainer
{
    private const int MinTicks = 45, FarewellTicks = 120;
    private readonly (Func<string> Text, Func<Buttons, MatchSnapshot, bool> Done)[] _steps =
    [
        (() => PlayerInput.UsingPad ? "推左類比走動" : $"按 {Key(Buttons.Left)} / {Key(Buttons.Right)} 走動", (b, _) => (b & (Buttons.Left | Buttons.Right)) != 0),
        (() => $"按 {Key(Buttons.Jump)} 跳上平台，按久一點跳更高", (b, _) => b.HasFlag(Buttons.Jump)),
        (() => $"按 {Key(Buttons.Bomb)} 放下爆竹，然後跑開，別炸到自己", (b, _) => b.HasFlag(Buttons.Bomb)),
        (() => PlayerInput.UsingPad ? $"左類比推上再按 {Key(Buttons.Bomb)}，把爆竹拋出去" : $"按住 {Key(Buttons.Up)} 再按 {Key(Buttons.Bomb)}，把爆竹拋出去", (b, _) => b.HasFlag(Buttons.Up | Buttons.Bomb)),
        (() => $"按 {Key(Buttons.Skill)} 使用職業技能「{profession.Info().Skill}」", (b, _) => b.HasFlag(Buttons.Skill)),
        (() => "被炸的人會掉出氣運，走過去撿起來", (_, s) => s.Players[localId].Collected > 0),
    ];
    private Label _text = null!;
    private int _step, _shown;
    private bool _done;

    public Coach() : this(new(), Profession.Commoner, 0) { }

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        AddThemeStyleboxOverride("panel", Ui.Box(new Color(Palette.Ink, .88f), 12, Palette.Gold));
        AddChild(_text = Ui.Text("", 24, Palette.Paper));
        // 放在時鐘下方；角色多半在畫面中下，放底部會擋住自己
        SetAnchorsAndOffsetsPreset(LayoutPreset.CenterTop, LayoutPresetMode.Minsize, 108);
        GrowHorizontal = GrowDirection.Both;
        Visible = false;
        Show(0);
    }

    /// <summary>每個 tick 呼叫一次。</summary>
    public void Advance(Buttons input, MatchSnapshot now)
    {
        if (now.Phase != MatchPhase.Playing) return;
        _shown++;
        Visible |= _shown > MatchConfig.TickRate; // 先讓開場的「奪運！」消失
        if (_step == _steps.Length)
        {
            if (_shown > FarewellTicks) QueueFree();
            return;
        }
        Prompt(); // 中途換成手把或鍵盤時跟著改
        _done |= _steps[_step].Done(input, now);
        // 太快換下一句會來不及讀
        if (_done && _shown >= MinTicks) Show(_step + 1);
    }

    private static string Key(Buttons button) => PlayerInput.NameOf(button);

    private void Prompt() =>
        _text.Text = $"{_step + 1}/{_steps.Length}　{_steps[_step].Text()}";

    private void Show(int step)
    {
        (_step, _shown, _done) = (step, 0, false);
        if (step < _steps.Length) { Prompt(); return; }
        _text.Text = "都會了！時間到時氣運最多的人贏，頭上有金冠的就是榜首";
        settings.TutorialDone = true;
        settings.Save();
    }
}
