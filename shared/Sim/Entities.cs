namespace Luckfall.Shared;

public sealed class PlayerState
{
    public required int Id { get; init; }
    public required string Name { get; set; }
    public MotionState Motion;
    public int Luck;
    public Profession Profession { get => Motion.Profession; set => Motion.Profession = value; }
    /// <summary>隊伍，見 <see cref="Teams"/>；個人戰一律是 0。</summary>
    public int Team { get; init; }
    public int Protect;
    /// <summary>算命師避劫的剩餘時間。</summary>
    public int Ward;
    public int BombCooldown;
    /// <summary>早按的放爆竹還留幾個 tick，見 <see cref="MatchConfig.BombBufferTicks"/>。</summary>
    public int BombBuffer;
    /// <summary>按下那一刻的按鍵；等到能放時多半已經放開，仍要照當時的意思放或拋。</summary>
    public Buttons BombInput;
    public int ActiveBombs;
    /// <summary>福袋給的、下一次出手要用的特殊爆竹。</summary>
    public Trick Trick;
    /// <summary>兩手空空多久了，見 <see cref="MatchConfig.TrickRefillTicks"/>。</summary>
    public int EmptyHanded;
    /// <summary>
    /// 對手的快照裡，這個位子放的是誰的身體：平常是自己，放出分身後可能是分身，而自己在分身的位子上。
    /// 改過的客戶端拆開封包也只看得到一群身體，分不出哪個是真的。自己出手、被炸或撿到東西時就會換回來。
    /// </summary>
    public PlayerState Shown;

    /// <summary>更夫最近幾秒每個 tick 站的地方，最舊的在前；其他職業是空的。</summary>
    public readonly Queue<Vec2> Trail = new();

    public PlayerState() => Shown = this;

    // 結算統計，不影響勝負
    public int HitsTaken, HitsLanded, LuckCollected, LuckLost;

    public bool Stunned => Motion.Stun > 0;
    public bool CanBeHit => !Stunned && Protect == 0;
}

/// <summary>會受重力、碰牆反彈的小物件（爆竹與氣運共用）。</summary>
public struct Body
{
    public Vec2 Pos, Vel;
    /// <summary>每個 tick 貼地時保留多少水平速度。</summary>
    private const float GroundKeep = .7f, IceKeep = .96f;

    /// <param name="floats">會不會被上升氣流托起。只有爆竹會；氣運太容易被吹走，撿不到。</param>
    /// <param name="tick">同 <see cref="PlayerMotion.Step"/>。</param>
    public void Step(ArenaMap map, float radius, float bounce, bool floats = false, int tick = -1)
    {
        const float dt = MatchConfig.Dt;
        Vel = new(Vel.X, MathF.Min(Vel.Y + PlayerMotion.Gravity * dt, PlayerMotion.MaxFall));
        if (floats && map.WindAt(ArenaMap.ToTile(Pos.X), ArenaMap.ToTile(Pos.Y))) Vel = new(Vel.X, MathF.Min(Vel.Y, -BombState.WindSpeed));
        if (floats && Geyser.Erupting(tick) && map.GeyserAt(ArenaMap.ToTile(Pos.X), ArenaMap.ToTile(Pos.Y))) Vel = new(Vel.X, MathF.Min(Vel.Y, -Geyser.BombSpeed));

        float nx = Pos.X + Vel.X * dt;
        // 貼著牆角落下時，底部可能已低於牆頂；只看中心高度會橫移進牆裡
        int side = ArenaMap.ToTile(nx + MathF.CopySign(radius, Vel.X));
        if (Vel.X != 0 && map.PassageAt(side, ArenaMap.ToTile(Pos.Y)))
            nx = Vel.X > 0 ? (map.Width - side) * ArenaMap.TileSize + radius : (map.Width - 1 - side) * ArenaMap.TileSize - radius;
        else if (map.SolidAt(nx + MathF.CopySign(radius, Vel.X), Pos.Y) || map.SolidAt(nx, Pos.Y + radius - .01f)) { nx = Pos.X; Vel = new(-Vel.X * bounce, Vel.Y); }

        float ny = Pos.Y + Vel.Y * dt;
        if (Vel.Y >= 0)
        {
            int row = ArenaMap.ToTile(ny + radius);
            float top = row * ArenaMap.TileSize;
            Tile t = map.At(ArenaMap.ToTile(nx), row);
            if (t == Tile.Solid || ((t == Tile.Drum || map.PlatformAt(ArenaMap.ToTile(nx), row, tick)) && Pos.Y + radius <= top + .01f))
            {
                ny = top - radius;
                Vel = new(Vel.X * (map.IceAt(ArenaMap.ToTile(nx), row) ? IceKeep : GroundKeep), Vel.Y > 60 ? -Vel.Y * bounce : 0);
                float carry = map.BeltAt(ArenaMap.ToTile(nx), row) * PlayerMotion.BeltSpeed * dt;
                if (carry != 0 && !map.SolidAt(nx + carry + MathF.CopySign(radius, carry), ny)) nx += carry;
            }
        }
        else if (map.SolidAt(nx, ny - radius)) { ny = Pos.Y; Vel = new(Vel.X, 0); }
        // 風只吹得動爆竹；氣運留在原地，才撿得到
        float drift = floats ? map.GustAt(ArenaMap.ToTile(nx), ArenaMap.ToTile(ny)) * BombState.GustSpeed * dt : 0;
        if (drift != 0 && !map.SolidAt(nx + drift + MathF.CopySign(radius, drift), ny) && !map.SolidAt(nx + drift, ny + radius - .01f)) nx += drift;
        Pos = new(nx, ny);
    }
}

public sealed class BombState
{
    public const float Radius = 5f;
    /// <summary>拋出時的水平與向上初速、離腳底的高度，以及帶入多少跑動速度。電腦估落點也用這組。</summary>
    public const float TossSpeed = 170f, TossLift = 230f, TossHeight = 16f, TossCarry = .3f;
    public const float Bounce = .35f;
    /// <summary>被上升氣流托起的速度，比人慢一點，追得上自己丟出去的爆竹。</summary>
    public const float WindSpeed = 240f;
    /// <summary>被橫風吹走的速度，爆竹輕，比人快。</summary>
    public const float GustSpeed = 90f;
    public required int Id { get; init; }
    public required int OwnerId { get; init; }
    public Trick Trick { get; init; }
    public Body Body;
    public int Fuse;

    /// <summary>剛離手的位置與速度：按住上是拋，否則放在腳邊。伺服器與客戶端預測共用。</summary>
    public static Body Launch(in MotionState by, Buttons input)
    {
        bool toss = input.HasFlag(Buttons.Up);
        return new()
        {
            Pos = new(by.Pos.X, by.Pos.Y - (toss ? TossHeight : Radius)),
            Vel = toss ? new(by.Facing * TossSpeed + by.Vel.X * TossCarry, -TossLift) : Vec2.Zero,
        };
    }
}

public sealed class LuckOrb
{
    public const float Radius = 4f;
    public required int Id { get; init; }
    public required int Value { get; init; }
    public required bool Natural { get; init; }
    public Body Body;
    public int PickupDelay;
    public int Life;
}

public enum EventKind : byte
{
    MatchStarted,
    /// <summary>這兩項的 Amount 是 <see cref="Trick"/>。</summary>
    BombPlaced, Exploded,
    PlayerHit, LuckPicked, NaturalWarning, NaturalSpawned, MatchEnded,
    /// <summary>Amount 是職業編號。</summary>
    SkillUsed,
    /// <summary>避劫成功擋下爆炸。</summary>
    Warded,
    BagSpawned,
    /// <summary>Amount 是 <see cref="Trick"/>。</summary>
    BagPicked,
    /// <summary>分身散掉。PlayerId 是本尊，OtherId 是炸掉它的人，時間到則是 -1。</summary>
    DecoyGone,
    /// <summary>踩破蠱罐。PlayerId 是踩的人，OtherId 是蠱師。</summary>
    TrapSprung,
    /// <summary>木牆或木台被炸壞。PlayerId 是木匠，OtherId 是炸的人，Amount 是 <see cref="WorkKind"/>。</summary>
    WorkBroken,
}

/// <summary>給畫面與音效用的一次性事件，不影響規則。PlayerId 是主角，OtherId 是來源玩家，沒有則為 -1。</summary>
public readonly record struct GameEvent(EventKind Kind, Vec2 Pos, int PlayerId = -1, int OtherId = -1, int Amount = 0);

public enum MatchPhase : byte { Countdown, Playing, Finished }

public readonly record struct RankEntry(int Rank, int PlayerId, string Name, int Luck);
