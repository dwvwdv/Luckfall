using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>職業示範：小場景裡照著排好的動作演一遍每個職業的技能，用的是對局真正的規則，不是動畫。</summary>
public partial class SkillDemo(Profession first) : Panel
{
    private Action _close = null!;
    private readonly Label _title = Ui.Text("", 36, Palette.Cinnabar), _step = Ui.Centered("", 24, Palette.Ink);
    private readonly Stage _stage = new() { CustomMinimumSize = new(800, 448) };

    public SkillDemo() : this(Profession.TalismanAdept) { }

    public override void _Ready()
    {
        _close = Ui.Cover(this);
        VBoxContainer box = Ui.Screen(this);
        box.AddThemeConstantOverride("separation", 12);
        var jobs = new VBoxContainer();
        jobs.AddThemeConstantOverride("separation", 10);
        var group = new ButtonGroup();
        Button chosen = null!;
        foreach (Profession p in Enum.GetValues<Profession>())
        {
            Button b = Ui.Button(p.Info().Name, () => { });
            (b.ToggleMode, b.ButtonGroup) = (true, group);
            // 移到哪個就演哪個，不必再按一次
            b.FocusEntered += () => b.ButtonPressed = true;
            b.Toggled += on => { if (on) Play(p); };
            jobs.AddChild(b);
            if (p == first) chosen = b;
        }
        var right = new VBoxContainer();
        right.AddThemeConstantOverride("separation", 8);
        foreach (Control c in (Control[])[_title, _stage, _step]) right.AddChild(c);
        _title.HorizontalAlignment = HorizontalAlignment.Center;
        HBoxContainer body = Ui.Row(jobs, right);
        body.AddThemeConstantOverride("separation", 28);
        box.AddChild(body);
        box.AddChild(Ui.Row(Ui.Button("完成", () => _close())));
        chosen.GrabFocus();
    }

    private void Play(Profession p)
    {
        _title.Text = $"{p.Info().Name}・{p.Info().Skill}";
        _stage.Open(p);
    }

    public override void _Process(double delta) => _step.Text = _stage.Words;

    public override void _UnhandledInput(InputEvent e)
    {
        if (!PlayerInput.IsBack(e)) return;
        GetViewport().SetInputAsHandled();
        _close();
    }

    /// <param name="From">從第幾格開始按。</param>
    /// <param name="Who">0 是示範的人，其他是對手。</param>
    private readonly record struct Press(int From, int Ticks, int Who, Buttons Keys);

    /// <param name="Starts">每個人站在第幾格寬的地方；第一個是示範的人。</param>
    /// <param name="Words">第幾格開始換成哪句說明。</param>
    private sealed record Scene(float[] Starts, Press[] Presses, (int From, string Text)[] Words, int Length);

    private static Scene Of(Profession p) => p switch
    {
        Profession.TalismanAdept => new([5, 13, 16],
            [new(15, 2, 0, PlayerInput.Throw), new(35, 2, 0, PlayerInput.Throw), new(56, 2, 0, Buttons.Skill)],
            [(0, "先拋出幾顆爆竹"), (50, "按技能：不必等引信，馬上一起爆")], 150),
        Profession.FormationMaster => new([5, 13, 19],
            [new(10, 2, 0, PlayerInput.Throw), new(66, 24, 0, Buttons.Right), new(92, 2, 0, Buttons.Skill), new(100, 60, 2, Buttons.Left)],
            [(0, "先把對手的氣運炸出來"), (84, "按技能：布陣把地上的氣運吸過來，對手走進來會變慢")], 230),
        Profession.FortuneTeller => new([8, 13],
            [new(10, 14, 1, Buttons.Left), new(26, 2, 1, Buttons.Bomb), new(30, 40, 1, Buttons.Right), new(66, 2, 0, Buttons.Skill)],
            [(0, "對手在旁邊放了爆竹"), (56, "快爆的時候按技能：擋下這一炸，氣運一點都不掉")], 150),
        Profession.Commoner => new([8, 13],
            [new(10, 14, 1, Buttons.Left), new(26, 2, 1, Buttons.Bomb), new(30, 40, 1, Buttons.Right), new(54, 30, 0, Buttons.Left), new(56, 2, 0, Buttons.Skill)],
            [(0, "對手在旁邊放了爆竹"), (50, "按技能：往前翻滾，一下就離開爆炸範圍")], 140),
        // 還沒排動作的職業，至少看得到技能放出來的樣子
        _ => new([8, 16], [new(30, 2, 0, Buttons.Skill)], [(0, p.Info().Summary.Replace("；", "，"))], 210),
    };

    private partial class Stage : SubViewportContainer
    {
        private static readonly ArenaMap Map = new("示範", [
            "#.......................#", .. Enumerable.Repeat("#.......................#", 7),
            "#...====.......====.....#", .. Enumerable.Repeat("#.......................#", 3),
            "#P..P..P..P....P...P..L.#", "#########################"], Maps.Courtyard);

        private readonly SubViewport _port = new() { HandleInputLocally = false, GuiDisableInput = true };
        private Scene _scene = null!;
        private Profession _job;
        private MatchSim _sim = null!;
        private MatchView? _view;
        private double _accumulator;
        private int _tick;

        public string Words => _scene?.Words.Last(w => w.From <= _tick).Text ?? "";

        public override void _Ready()
        {
            (Stretch, MouseFilter) = (true, MouseFilterEnum.Ignore);
            AddChild(_port);
        }

        public void Open(Profession job)
        {
            (_job, _scene, _tick, _accumulator) = (job, Of(job), 0, 0);
            // 不要讓自然氣運與福袋來搶戲
            var quiet = new MatchConfig { CountdownTicks = 1, NaturalFirstDelayTicks = 9999, BagFirstDelayTicks = 9999 };
            int people = _scene.Starts.Length;
            _sim = new(Map, ["你", .. Enumerable.Range(1, people - 1).Select(i => people == 2 ? "對手" : $"對手{i}")], 3, quiet,
                [job, .. Enumerable.Repeat(Profession.Commoner, people - 1)]);
            for (int i = 0; i < people; i++)
            {
                _sim.Players[i].Motion.Pos = new(_scene.Starts[i] * ArenaMap.TileSize, (Map.Height - 1) * ArenaMap.TileSize);
                _sim.Players[i].Motion.Facing = (sbyte)(i == 0 ? 1 : -1);
            }
            _sim.Step([]);
            _view?.QueueFree();
            _port.AddChild(_view = new() { Showcase = true });
            _view.Setup(Map, MatchSnapshot.Capture(_sim, 0), 0, null);
        }

        public override void _Process(double delta)
        {
            if (_view == null) return;
            float step = Mathf.Min((float)delta, .1f);
            for (_accumulator += step; _accumulator >= MatchConfig.Dt; _accumulator -= MatchConfig.Dt)
            {
                if (_tick >= _scene.Length) { Open(_job); return; }
                var keys = new Buttons[_scene.Starts.Length];
                foreach (Press p in _scene.Presses) if (_tick >= p.From && _tick < p.From + p.Ticks) keys[p.Who] |= p.Keys;
                _tick++;
                _sim.Step(keys);
                _view.Advance(MatchSnapshot.Capture(_sim, 0), _sim.Events);
            }
            _view.Render((float)(_accumulator / MatchConfig.Dt), step);
        }
    }
}
