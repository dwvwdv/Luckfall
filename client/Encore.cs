using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>闖關九關全過的謝幕：山頂放煙火，自己的立繪站中間，其他職業在兩旁慶祝。</summary>
/// <param name="cast">闖完的人用的職業，多人同機有好幾位。</param>
/// <param name="clears">第幾次闖完。</param>
public partial class Encore((Profession Job, bool Suit)[] cast, int clears) : Panel
{
    /// <summary>背景的大小，以及石板地上站人的高度。</summary>
    private const int Wide = 320, High = 180, Floor = 149;
    private readonly Profession[] _friends = [.. Enum.GetValues<Profession>().Where(p => cast.All(c => c.Job != p))];
    private readonly FireworkView _sky = new(new(60, 24, 200, 44)) { Left = 0 };
    private readonly Texture2D _scene = GD.Load<Texture2D>("res://assets/backgrounds/summit.png");
    private readonly Control _stage = new() { MouseFilter = MouseFilterEnum.Ignore };
    private float _time;
    private Action _close = null!;

    public Encore() : this([], 1) { }

    public override void _Ready()
    {
        _close = Ui.Cover(this);
        // 不鋪平常的紙，整頁畫背景圖
        AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        // 煙火接在背景之後、人物之前
        AddChild(_sky);
        _stage.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _stage.Draw += DrawCast;
        AddChild(_stage);
        _sky.Boomed += () => Audio.Instance?.Play(Audio.Sound.Firework);

        var words = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        words.AddThemeConstantOverride("separation", 0);
        words.AddChild(Shadowed(Ui.Centered("九關全過", 72, new("f0c860"))));
        words.AddChild(Shadowed(Ui.Centered(clears > 1 ? $"功德圓滿，第 {clears} 次闖完" : "功德圓滿，好運都是闖出來的", 24, Palette.Paper)));
        words.SetAnchorsAndOffsetsPreset(LayoutPreset.TopWide, LayoutPresetMode.Minsize, 28);
        AddChild(words);

        Button done = Ui.Dress(Ui.Button("完成", () => _close()), Ui.Look.Main);
        AddChild(done);
        done.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomRight, LayoutPresetMode.Minsize, 24);
        done.GrabFocus();
        AddChild(new Fortune());
    }

    /// <summary>夜空有亮有暗，字描一圈邊才讀得清楚。</summary>
    private static Label Shadowed(Label label)
    {
        label.LabelSettings.OutlineSize = 12;
        label.LabelSettings.OutlineColor = Palette.Ink;
        return label;
    }

    /// <summary>背景與人物同一個倍率，填滿畫面；手機比較寬，上下各切掉一些。</summary>
    private Transform2D View()
    {
        float scale = Mathf.Max(Size.X / Wide, Size.Y / High);
        return new(0, Vector2.One * scale, 0, (Size - new Vector2(Wide, High) * scale) / 2);
    }

    public override void _Process(double delta)
    {
        _time += (float)delta;
        _sky.Transform = View();
        QueueRedraw();
        _stage.QueueRedraw();
    }

    public override void _Draw()
    {
        DrawSetTransformMatrix(View());
        DrawTexture(_scene, Vector2.Zero);
    }

    private void DrawCast()
    {
        _stage.DrawSetTransformMatrix(View());
        const int apart = 56, step = 23;
        float half = (cast.Length - 1) * apart / 2f;
        // 兩旁輪流往外站；人多時站到畫面外的就不畫
        for (int i = _friends.Length - 1; i >= 0; i--)
        {
            int side = i % 2 == 0 ? -1 : 1;
            float x = side * (half + 50 + i / 2 * step);
            if (Mathf.Abs(x) > Wide / 2 - 14) continue;
            Art.Pose pose = (i % 3) switch { 0 => Art.Pose.Victory, 1 => Art.Pose.Cheer, _ => Art.Pose.Laugh };
            Art.DrawPlayer(_stage, new() { Id = i + 1, Profession = _friends[i], Facing = (sbyte)-side, OnGround = true }, new(Wide / 2 + x, Floor - 2 + i % 2 * 4), _time, Colors.White, pose, (_time + i * .37f) % 2, suit: false);
        }
        for (int i = 0; i < cast.Length; i++)
        {
            float hop = Mathf.Max(0, Mathf.Sin(_time * 5 + i * 1.3f)) * 3;
            _stage.DrawTexture(Art.Standing(cast[i].Job, cast[i].Suit), new Vector2(Wide / 2 - half + i * apart - 48, Floor + 6 - 96 - hop).Round());
        }
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!PlayerInput.IsBack(e)) return;
        GetViewport().SetInputAsHandled();
        _close();
    }
}
