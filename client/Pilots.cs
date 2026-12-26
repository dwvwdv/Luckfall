using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>一個玩家的按鍵從哪裡來。</summary>
public interface IPilot
{
    /// <summary>目前按住的鍵。</summary>
    Buttons Held();
    /// <summary>這一幀按下的鍵。</summary>
    Buttons Tapped();
    /// <summary>這一幀新按下放或拋。</summary>
    bool BombTapped();
}

/// <summary>平常只有一個人玩：鍵盤、手把與觸控都算他的。</summary>
public sealed class SolePilot : IPilot
{
    public Buttons Held() => PlayerInput.Held();
    public Buttons Tapped() => PlayerInput.Tapped();
    public bool BombTapped() => PlayerInput.BombTapped();
}

/// <summary>
/// 兩個人用同一台電腦時的其中一個。接了手把就是一人鍵盤、一人手把；接了兩支時，1P 也可以拿另一支。
/// 沒有手把時鍵盤分左右兩邊。中途插拔手把會馬上跟著換。
/// </summary>
/// <param name="seat">0 是 1P，1 是 2P。</param>
public sealed class CouchPilot(int seat) : IPilot
{
    // 順序同 PlayerInput.Actions：左、右、下、跳、放、拋、技能
    private static readonly (Key[] Keys, string Name)[][] Sides =
    [
        [([Key.A], "A"), ([Key.D], "D"), ([Key.S], "S"), ([Key.W, Key.Space], "W"), ([Key.F, Key.J], "F"), ([Key.G, Key.U], "G"), ([Key.H, Key.L], "H")],
        [([Key.Left], "←"), ([Key.Right], "→"), ([Key.Down], "↓"), ([Key.Up], "↑"), ([Key.Comma, Key.Kp1], "，"), ([Key.Period, Key.Kp2], "。"), ([Key.Slash, Key.Kp3], "／")],
    ];
    private const float Tilt = .4f;
    private static readonly int Count = PlayerInput.Actions.Length;

    private bool[] _was = Read(seat), _now = Read(seat);
    private ulong _frame = Engine.GetProcessFrames();

    /// <summary>這個人用的手把，沒有則為 -1。</summary>
    public static int PadOf(int seat)
    {
        Godot.Collections.Array<int> pads = Input.GetConnectedJoypads();
        // 第一支給 2P，1P 本來就有鍵盤
        int i = seat == 1 ? 0 : 1;
        return i < pads.Count ? pads[i] : -1;
    }

    /// <summary>沒有手把，兩個人擠同一個鍵盤。</summary>
    public static bool Sharing => PadOf(1) < 0;

    private static bool[] Read(int seat)
    {
        var down = new bool[Count];
        int pad = PadOf(seat);
        bool sharing = Sharing;
        for (int i = 0; i < Count; i++)
        {
            if (sharing) down[i] = Sides[seat][i].Keys.Any(k => Input.IsPhysicalKeyPressed(k));
            else if (seat == 0) down[i] = PlayerInput.Keys[i].Any(k => Input.IsPhysicalKeyPressed((Key)k));
            if (pad >= 0) down[i] |= PlayerInput.Pad[i].Any(b => Input.IsJoyButtonPressed(pad, (JoyButton)b)) || i < 3 && Leaning(pad, i);
        }
        return down;
    }

    private static bool Leaning(int pad, int action) => action switch
    {
        0 => Input.GetJoyAxis(pad, JoyAxis.LeftX) < -Tilt,
        1 => Input.GetJoyAxis(pad, JoyAxis.LeftX) > Tilt,
        _ => Input.GetJoyAxis(pad, JoyAxis.LeftY) > Tilt,
    };

    private void Look()
    {
        if (_frame == Engine.GetProcessFrames()) return;
        _frame = Engine.GetProcessFrames();
        (_was, _now) = (_now, Read(seat));
    }

    private Buttons Collect(Func<int, bool> active)
    {
        Look();
        Buttons result = Buttons.None;
        for (int i = 0; i < Count; i++) if (active(i)) result |= PlayerInput.Actions[i].Button;
        return result;
    }

    public Buttons Held() => Collect(i => _now[i]);
    public Buttons Tapped() => Collect(i => _now[i] && !_was[i]);

    public bool BombTapped()
    {
        Look();
        return Enumerable.Range(0, Count).Any(i => PlayerInput.Actions[i].Button.HasFlag(Buttons.Bomb) && _now[i] && !_was[i]);
    }

    /// <summary>這個人某個動作要按什麼。</summary>
    public string NameOf(Buttons button)
    {
        int i = Array.FindIndex(PlayerInput.Actions, a => a.Button == button);
        return Sharing ? Sides[seat][i].Name : PlayerInput.NameOf(button, pad: seat == 1);
    }

    /// <summary>右類比喊話是誰推的；鍵盤上的數字鍵算 1P。</summary>
    public static int Shouter()
    {
        int pad = PadOf(1);
        return pad >= 0 && new Vector2(Input.GetJoyAxis(pad, JoyAxis.RightX), Input.GetJoyAxis(pad, JoyAxis.RightY)).Length() > .6f ? 1 : 0;
    }
}
