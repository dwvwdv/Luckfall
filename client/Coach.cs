using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>第一次遊玩時的操作提示，單機與連線都有：做到一步才換下一步，不暫停也不擋操作。全部做完後不再出現。</summary>
public partial class Coach(Settings settings, Profession profession, int localId) : PanelContainer
{
    private const int MinTicks = 45, PraiseTicks = 15, FarewellTicks = 120;
    private readonly (Func<string> Text, Func<Buttons, MatchSnapshot, bool> Done)[] _steps =
    [
        (() => PlayerInput.UsingTouch ? $"推{(TouchPad.Lefty ? "右" : "左")}下的圓盤走動" : PlayerInput.UsingPad ? "推左類比走動" : $"按 {Key(Buttons.Left)} / {Key(Buttons.Right)} 走動", (b, _) => (b & (Buttons.Left | Buttons.Right)) != 0),
        (() => $"按 {Key(Buttons.Jump)} 跳上平台，按久一點跳更高", (b, _) => b.HasFlag(Buttons.Jump)),
        (() => $"按 {Key(Buttons.Bomb)} 放下爆竹，然後跑開，別炸到自己", (b, _) => b.HasFlag(Buttons.Bomb)),
        (() => $"按 {Key(PlayerInput.Throw)} 把爆竹往前拋出去", (b, _) => b.HasFlag(PlayerInput.Throw)),
        (() => $"按 {Key(Buttons.Skill)} 使用職業技能「{profession.Info().Skill}」", (b, _) => b.HasFlag(Buttons.Skill)),
        (() => "被炸的人會掉出氣運，走過去撿起來", (_, s) => s.Players[localId].Collected > 0),
    ];
    private static readonly Color DoneColor = new("7fd8c0");
    private readonly HBoxContainer _text = new() { MouseFilter = MouseFilterEnum.Ignore };
    private string _said = "";
    private bool _done;
    private readonly TextureRect _icon = Ui.Picture(Art.Head(profession), 2);
    private int _step, _shown;
    /// <summary>用手指玩時，現在這一步要按的圓盤或圓鈕；做到了、還沒出現或不必按時是 null。</summary>
    public string? Pointing => !Visible || _done || _step >= Pads.Length ? null : Pads[_step];
    /// <summary>依 <see cref="_steps"/> 的順序；最後一步是撿氣運，沒有鈕要按。</summary>
    private static readonly string[] Pads = [TouchPad.Stick, TouchPad.Jump, TouchPad.Bomb, TouchPad.Throw, TouchPad.Skill];
    /// <summary>這一步最早可以換句的時間；還沒做到時為 null。</summary>
    private int? _nextAt;

    public Coach() : this(new(), Profession.Commoner, 0) { }

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        AddThemeStyleboxOverride("panel", Ui.Skin("plate_dark", 20, 8));
        _text.AddThemeConstantOverride("separation", 0);
        HBoxContainer row = Ui.Row(_icon, _text);
        row.AddThemeConstantOverride("separation", 12);
        row.MouseFilter = MouseFilterEnum.Ignore;
        // 圖示有大有小，固定高度才不會每換一步就跳一下
        row.CustomMinimumSize = new(0, 48);
        AddChild(row);
        // 放在時鐘和左上角面板下方（連線時面板多一行延遲），長句才不會壓到面板；角色多半在畫面中下，放底部會擋住自己
        SetAnchorsAndOffsetsPreset(LayoutPreset.CenterTop, LayoutPresetMode.Minsize, Hud.PlateTop);
        GrowHorizontal = GrowDirection.Both;
        Visible = false;
        Show(Math.Clamp(settings.TutorialStep, 0, _steps.Length - 1));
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
        if (_nextAt == null && _steps[_step].Done(input, now))
        {
            // 做對了先亮一下；太快換下一句也會來不及讀
            _done = true;
            Prompt();
            _nextAt = Math.Max(MinTicks, _shown + PraiseTicks);
        }
        if (_shown >= _nextAt) Show(_step + 1);
    }

    /// <summary>按鍵名稱用 ` 包起來，寫的時候換成金色，和場上的機關提示一致。</summary>
    private static string Key(Buttons button) => $"`{PlayerInput.NameOf(button)}`";

    private void Say(string text)
    {
        if (_said == $"{text}{_done}") return;
        _said = $"{text}{_done}";
        foreach (Node old in _text.GetChildren()) { _text.RemoveChild(old); old.QueueFree(); }
        string[] parts = text.Split('`');
        for (int i = 0; i < parts.Length; i++)
            if (parts[i] != "") _text.AddChild(Ui.Text(parts[i], 24, _done ? DoneColor : i % 2 == 1 ? Palette.Gold : Palette.Paper));
    }

    private void SetIcon(AtlasTexture icon)
    {
        _icon.Texture = icon;
        // 技能圖本來就大，其餘的放大兩倍
        _icon.CustomMinimumSize = icon.Region.Size * (icon.Region.Size.Y > 24 ? 1 : 2);
    }

    private void Prompt() =>
        Say($"{_step + 1}/{_steps.Length}　{_steps[_step].Text()}");

    private void Show(int step)
    {
        (_step, _shown, _nextAt) = (step, 0, null);
        _done = false;
        SetIcon(step switch
        {
            2 or 3 => Art.Icon(Art.Item.Firecracker),
            4 => Ui.SkillTexture(profession),
            5 => Art.Icon(Art.Item.Coin),
            _ => Art.Head(profession),
        });
        if (step < _steps.Length)
        {
            Prompt();
            if (settings.TutorialStep == step) return;
            settings.TutorialStep = step;
            settings.Save();
            return;
        }
        Say("都會了！時間到時氣運最多的人贏，頭上有金冠的就是榜首");
        settings.TutorialDone = true;
        settings.Save();
    }
}
