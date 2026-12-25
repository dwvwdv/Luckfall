namespace Luckfall.Shared;

/// <summary>福袋裡的特殊爆竹，只作用在下一次出手。</summary>
public enum Trick : byte
{
    None,
    /// <summary>大爆竹：爆炸範圍較大。</summary>
    Big,
    /// <summary>沖天炮：不受重力，直線飛出，碰到牆或別人就爆。</summary>
    Rocket,
    /// <summary>連珠炮：一次往左、上、右各拋一顆。</summary>
    Scatter,
}

/// <summary>暫定數值，理由寫在 docs/01_core_rules.md。</summary>
public static class Tricks
{
    public const int BigPercent = 160;
    public const float RocketSpeed = 300f, RocketHeight = 14f;
    /// <summary>沖天炮離人的身體多近就算碰到。</summary>
    public const float RocketTouch = 12f;

    public static readonly IReadOnlyList<string> Names = ["", "大爆竹", "沖天炮", "連珠炮"];
    public static string Name(this Trick trick) => Names[(int)trick];

    public static float Blast(this MatchConfig rules, Trick trick) =>
        trick == Trick.Big ? rules.BlastRadius * BigPercent / 100 : rules.BlastRadius;

    /// <summary>按下爆竹的那一刻會放出哪些東西，各自多久後爆炸。伺服器與客戶端預測共用。</summary>
    public static IReadOnlyList<(Body Body, int Fuse)> Launch(Trick trick, in MotionState by, Buttons input, ArenaMap map, MatchConfig rules)
    {
        int fuse = rules.BombFuseTicks;
        Vec2 hand = new(by.Pos.X, by.Pos.Y - BombState.TossHeight);
        Body Toss(float x, float lift) => new() { Pos = hand, Vel = new(x, -lift) };
        switch (trick)
        {
            case Trick.Rocket:
                var rocket = new Body
                {
                    Pos = new(by.Pos.X, by.Pos.Y - RocketHeight),
                    Vel = input.HasFlag(Buttons.Up) ? new(0, -RocketSpeed) : new(by.Facing * RocketSpeed, 0),
                };
                // 撞牆的時間一開始就算得出來，直接當成引信
                Body probe = rocket;
                int flight = 1;
                while (flight < fuse && Fly(ref probe, map)) flight++;
                return [(rocket, flight)];
            case Trick.Scatter:
                return [(Toss(-BombState.TossSpeed, BombState.TossLift), fuse), (Toss(0, BombState.TossLift * 1.3f), fuse), (Toss(BombState.TossSpeed, BombState.TossLift), fuse)];
            default:
                return [(BombState.Launch(by, input), fuse)];
        }
    }

    /// <summary>一個 tick 的移動。</summary>
    public static void Step(Trick trick, ref Body body, ArenaMap map, int tick = -1)
    {
        if (trick == Trick.Rocket) Fly(ref body, map);
        else body.Step(map, BombState.Radius, BombState.Bounce, true, tick);
    }

    /// <returns>前方是牆就停在原地並傳回 false。</returns>
    private static bool Fly(ref Body body, ArenaMap map)
    {
        Vec2 next = body.Pos + body.Vel * MatchConfig.Dt;
        if (map.SolidAt(next.X, next.Y)) return false;
        body.Pos = next;
        return true;
    }
}

/// <summary>場上的福袋。內容撿到才知道，不放進快照。</summary>
public sealed class BagState
{
    public const float Radius = 6f;
    public required int Id { get; init; }
    public required Trick Trick { get; init; }
    public Body Body;
    public int PickupDelay;
    public int Life;
}
