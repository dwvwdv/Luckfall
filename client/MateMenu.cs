using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>大廳裡 2P 的那一頁：用同一台電腦一起進房的人選職業、換隊。準備跟著 1P。</summary>
public sealed partial class MateMenu(NetSession session, Settings settings) : Panel
{
    private readonly Label _name = Ui.Centered("", 36, Palette.Ink), _skill = Ui.Centered("", 24, Palette.Cinnabar), _about = Ui.Centered("", 24, Palette.InkSoft);
    private readonly Label _keys = Ui.Centered("", 24, Palette.Jade);
    private TextureRect _portrait = null!;
    private Button _side = null!;
    private Action? _close;
    private float _since = 1;

    public MateMenu() : this(new(), new()) { }

    private Profession Job
    {
        get => settings.Guests[0];
        set => settings.Guests[0] = value;
    }

    private LobbySeat? Seat => session.Mate?.Client is { State: NetState.Lobby, Lobby: { } l } ? l.Seats[l.LocalSeat] : null;

    public override void _Ready()
    {
        ZIndex = 20;
        _close = Ui.Cover(this);
        VBoxContainer box = Ui.Screen(this, .6f);
        box.AddChild(Ui.Centered("2P", 48, Palette.Cinnabar));
        _portrait = Ui.Picture(Art.Portrait(Job, 1), 3);
        Button last = Ui.Small("◀", () => Turn(-1)), next = Ui.Small("▶", () => Turn(1));
        foreach (Button b in (Button[])[last, next]) (b.CustomMinimumSize, b.SizeFlagsVertical) = (new(72, 0), SizeFlags.ShrinkCenter);
        HBoxContainer middle = Ui.Row(last, _portrait, next);
        middle.AddThemeConstantOverride("separation", 36);
        box.AddChild(middle);
        // 說明長短不同，固定兩行高，換職業時版面才不會跳動
        (_about.AutowrapMode, _about.CustomMinimumSize) = (TextServer.AutowrapMode.Arbitrary, new(620, 60));
        foreach (Label l in (Label[])[_name, _skill, _about, _keys]) box.AddChild(l);
        _side = Ui.Small("", () => { if (Seat is { } s) session.Mate!.Client.PickSide(Teams.Other(s.Team)); });
        Button done = Ui.Small("返回", Close);
        box.AddChild(Ui.Row(done, _side, Ui.Small("2P 離開", () => { session.Leave(); Close(); })));
        Show(Job);
        _Process(0);
        next.GrabFocus();
    }

    private void Turn(int step)
    {
        Job = (Profession)(((int)Job + step + Professions.All.Count) % Professions.All.Count);
        settings.Save();
        Show(Job);
        _since = 0;
        Audio.Instance?.Play(Audio.Sound.Move);
    }

    private void Show(Profession job)
    {
        ProfessionInfo info = job.Info();
        _portrait.Texture = Art.Portrait(job, 1);
        (_name.Text, _about.Text) = (info.Name, info.Summary.Replace("；", "；\n"));
        _skill.Text = $"{info.Skill}　冷卻 {info.CooldownTicks / MatchConfig.TickRate} 秒";
    }

    public override void _Process(double delta)
    {
        Art.AnimatePortrait((AtlasTexture)_portrait.Texture, _since += (float)delta, job: Job);
        string Keys(int seat)
        {
            var p = new CouchPilot(seat);
            return $"{seat + 1}P　{p.NameOf(Buttons.Left)} {p.NameOf(Buttons.Right)} 走　{p.NameOf(Buttons.Jump)} 跳　{p.NameOf(Buttons.Bomb)} 放　{p.NameOf(PlayerInput.Throw)} 拋　{p.NameOf(Buttons.Skill)} 技能";
        }
        _keys.Text = $"{Keys(0)}\n{Keys(1)}";
        // 連線還沒好時先選也沒關係，進房後再送
        if (Seat is { } s && s.Profession != Job) session.Mate!.Client.Pick(Job);
        int team = Seat?.Team ?? Teams.None;
        _side.Visible = team != Teams.None;
        if (_side.Visible) _side.Text = $"換到{Teams.Names[Teams.Other(team)]}";
        if (session.Mate == null) Close();
    }

    public void Close()
    {
        _close?.Invoke();
        _close = null;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!PlayerInput.IsBack(e)) return;
        GetViewport().SetInputAsHandled();
        Close();
    }
}
