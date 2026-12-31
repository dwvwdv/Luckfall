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
/// 幾個人用同一台電腦時的其中一個。兩個人時接了手把就是一人鍵盤、一人手把；接了兩支時，1P 也可以拿另一支。
/// 沒有手把可用時鍵盤分左右兩邊。中途插拔手把會馬上跟著換。
/// 手把按 Start 可以單獨當 3P、4P，剩下的手把才照上面分給 1P 與 2P：一支手把就能三個人玩。
/// </summary>
/// <param name="seat">0 是 1P，依此類推。</param>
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

    public const int Most = 4;
    public static Godot.Collections.Array<int> Pads() => Input.GetConnectedJoypads();
    /// <summary>自己加入當 3P、4P 的手把，照加入的順序。</summary>
    private static readonly List<int> Joined = [];
    /// <summary>現在幾個人。</summary>
    public static int Crew => 2 + Joined.Count;
    /// <summary>目前以 3P、4P 加入的手把順序，用來判斷座位有沒有換人。</summary>
    public static int[] Roster() => [.. Joined];
    public static string People(int count) => $"{"一兩三四"[count - 1]}人";

    /// <summary>3P 遞補成 2P 時手上那支手把；不在時照順序分。</summary>
    private static int _second = -1;

    /// <summary>重新排成幾個人：3P、4P 拿最後面的手把，剩下的分給 1P 與 2P。</summary>
    public static void Seat(int people)
    {
        _second = -1;
        Joined.Clear();
        Joined.AddRange(Pads().TakeLast(Math.Clamp(people, 2, Most) - 2));
    }

    /// <summary>還有手把可以給下一個人；1P、2P 的都拿走時，他們兩個就分鍵盤。</summary>
    public static bool Spare => Crew < Most && Pads().Any(p => !Joined.Contains(p));

    /// <summary>下一個人拿最後一支還沒加入的手把。</summary>
    public static void Claim()
    {
        if (Spare) Joined.Add(Pads().Last(p => !Joined.Contains(p)));
    }

    /// <summary>有人離開，後面的人往前遞補，各自拿著原本的手把。</summary>
    /// <param name="seat">1 是 2P；他離開時由 3P 遞補，3P 的手把就和其他手把一起分給 1P 與 2P。</param>
    public static void Unseat(int seat)
    {
        int i = Math.Max(0, seat - 2);
        if (i >= Joined.Count) return;
        // 2P 離開時，遞補上來的 3P 還拿著自己的手把，不能換成剛離開的人放下的那支
        if (seat == 1) _second = Joined[0];
        Joined.RemoveAt(i);
    }

    /// <summary>這支手把加入，已經加入的就退出。回傳人數有沒有變。</summary>
    public static bool Toggle(int pad)
    {
        if (Joined.Remove(pad)) return true;
        if (Crew == Most) return false;
        Joined.Add(pad);
        return true;
    }

    /// <summary>拔掉的手把不再占位子。回傳人數有沒有變。</summary>
    public static bool DropMissing() => Joined.RemoveAll(p => !Pads().Contains(p)) > 0;

    /// <summary>這個人用的手把，沒有則為 -1。</summary>
    public static int PadOf(int seat)
    {
        if (seat >= 2) return seat - 2 < Joined.Count && Pads().Contains(Joined[seat - 2]) ? Joined[seat - 2] : -1;
        int[] pads = [.. Pads().Where(p => !Joined.Contains(p))];
        // 第一支給 2P，1P 本來就有鍵盤，有第二支才拿
        int second = pads.Contains(_second) ? _second : pads.Length > 0 ? pads[0] : -1;
        return seat == 1 ? second : pads.Where(p => p != second).DefaultIfEmpty(-1).First();
    }

    /// <summary>沒有手把給 2P，和 1P 擠同一個鍵盤。</summary>
    public static bool Sharing => PadOf(1) < 0;

    private static bool[] Read(int seat)
    {
        var down = new bool[Count];
        int pad = PadOf(seat);
        bool sharing = Sharing;
        for (int i = 0; i < Count; i++)
        {
            if (seat >= 2) { }
            else if (sharing) down[i] = Sides[seat][i].Keys.Any(k => Input.IsPhysicalKeyPressed(k));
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

    /// <summary>把目前按著的鍵當作原本就按著，放開再按才算新按。</summary>
    public void Forget()
    {
        _frame = Engine.GetProcessFrames();
        _was = _now = Read(seat);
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
        return Sharing && seat < 2 ? Sides[seat][i].Name : PlayerInput.NameOf(button, pad: seat > 0);
    }

    /// <summary>右類比喊話是誰推的；鍵盤上的數字鍵算 1P。</summary>
    public static int Shouter()
    {
        for (int seat = 1; seat < Crew; seat++)
            if (PadOf(seat) is >= 0 and var pad && new Vector2(Input.GetJoyAxis(pad, JoyAxis.RightX), Input.GetJoyAxis(pad, JoyAxis.RightY)).Length() > .6f) return seat;
        return 0;
    }
}
