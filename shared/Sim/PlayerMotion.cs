namespace Luckfall.Shared;

[Flags]
public enum Buttons : byte
{
    None = 0, Left = 1, Right = 2, Up = 4, Down = 8, Jump = 16, Bomb = 32, Skill = 64,
}

/// <summary>移動所需的全部狀態。獨立成 struct，Client 預測與回溯可直接複製重算。</summary>
public struct MotionState
{
    /// <summary>腳底中心。</summary>
    public Vec2 Pos;
    public Vec2 Vel;
    public sbyte Facing;
    public bool OnGround;
    public byte Coyote;
    public byte JumpBuffer;
    public byte DropThrough;
    public byte Stun;
    public Buttons Prev;
    public Profession Profession;
    /// <summary>移動速度百分比，由模擬每 tick 設定（例如被陣法減速）。</summary>
    public byte SpeedPercent;
    public ushort SkillCooldown;
    public byte Roll;
    /// <summary>早按的技能還留幾格，用掉就歸零。翻滾在這裡用掉，其他職業的由 <see cref="MatchSim"/> 用掉。</summary>
    public byte SkillBuffer;
    /// <summary>踩到毒菇後還要慢多久。</summary>
    public byte Slow;

    public readonly Vec2 Center => new(Pos.X, Pos.Y - PlayerMotion.Height / 2);
}

/// <summary>玩家移動規則。Server 模擬、Client 預測、Bot 尋路共用同一份。</summary>
public static class PlayerMotion
{
    public const float HalfWidth = 6f, Height = 24f;
    public const float RunSpeed = 130f, GroundAccel = 1500f, AirAccel = 900f, StunFriction = 260f;
    public const float Gravity = 900f, JumpSpeed = 375f, MaxFall = 420f, JumpCut = 0.45f;
    /// <summary>陸地上一跳上得去幾格高的平台；同樣高度時左右也大約跳得過這麼多格。</summary>
    public const int JumpRows = (int)(JumpSpeed * JumpSpeed / (2 * Gravity) / ArenaMap.TileSize);
    /// <summary>大鼓彈起的初速，約 8 格半高，也就是兩層。</summary>
    public const float DrumSpeed = 510f;
    /// <summary>在上升氣流裡按住跳躍時，至少維持的上升速度。</summary>
    public const float WindSpeed = 280f;
    /// <summary>滾貨道帶動人、爆竹與氣運的速度，不到跑速的一半，逆著走也走得動。</summary>
    public const float BeltSpeed = 60f;
    /// <summary>橫風吹動人的速度。逆風跑只剩一半多，順風跳得更遠。</summary>
    public const float GustSpeed = 55f;
    /// <summary>冰上的加減速與僵直中的摩擦力。全速放開約滑一格多才停。</summary>
    public const float IceAccel = 420f, IceStunFriction = 60f;
    /// <summary>水中的重力、最大落速與跑速比例。看身體中心在不在水裡，出水就恢復。</summary>
    public const float WaterGravity = 300f, WaterFall = 120f, WaterRun = .8f;
    public const float RollSpeed = 330f;
    public const byte RollTicks = 7;
    private const byte CoyoteTicks = 3, BufferTicks = 4, DropTicks = 6;

    /// <param name="tick">這一步是對局的第幾個 tick，間歇泉與雲台看它決定噴不噴、散不散；不給就當作沒在噴、都聚著。</param>
    public static void Step(ref MotionState s, Buttons input, ArenaMap map, int tick = -1)
    {
        const float dt = MatchConfig.Dt;
        Buttons raw = input;
        bool stunned = s.Stun > 0;
        if (stunned) { s.Stun--; input = Buttons.None; }

        int dir = (input.HasFlag(Buttons.Right) ? 1 : 0) - (input.HasFlag(Buttons.Left) ? 1 : 0);
        if (dir != 0) s.Facing = (sbyte)dir;
        if (s.SkillCooldown > 0) s.SkillCooldown--;
        // 翻滾屬於移動，放在這裡才能被客戶端立即預測
        // 早按看實際的按鍵，僵直快結束時按的才留得住
        s.SkillBuffer = raw.HasFlag(Buttons.Skill) && !s.Prev.HasFlag(Buttons.Skill) ? (byte)(BufferTicks + 1) : (byte)Math.Max(0, s.SkillBuffer - 1);
        if (s.SkillBuffer > 0 && s.Profession == Profession.Commoner && s.SkillCooldown == 0 && !stunned)
        {
            s.SkillBuffer = 0;
            s.Roll = RollTicks;
            s.SkillCooldown = (ushort)Profession.Commoner.Info().CooldownTicks;
        }
        if (stunned) s.Roll = 0;
        float speedScale = s.SpeedPercent == 0 ? 1f : s.SpeedPercent / 100f;
        // 同時被陣法拖慢時只算比較慢的那個，不疊加
        if (s.Slow > 0) { s.Slow--; speedScale = MathF.Min(speedScale, Professions.TrapSpeedPercent / 100f); }
        bool ice = s.OnGround && map.IceAt(ArenaMap.ToTile(s.Pos.X), ArenaMap.ToTile(s.Pos.Y + 1));
        bool water = map.WaterAt(ArenaMap.ToTile(s.Pos.X), ArenaMap.ToTile(s.Pos.Y - Height / 2));
        if (water) speedScale *= WaterRun;
        float accel = !s.OnGround ? (stunned ? 0 : AirAccel) : stunned ? (ice ? IceStunFriction : StunFriction) : ice ? IceAccel : GroundAccel;
        float vx = Approach(s.Vel.X, dir * RunSpeed * speedScale, accel * dt);
        float vy = s.Vel.Y;
        if (s.Roll > 0) { s.Roll--; vx = s.Facing * RollSpeed * speedScale; }

        bool jumpPressed = raw.HasFlag(Buttons.Jump) && !s.Prev.HasFlag(Buttons.Jump);
        bool jumpReleased = !input.HasFlag(Buttons.Jump) && s.Prev.HasFlag(Buttons.Jump);
        if (s.OnGround) s.Coyote = CoyoteTicks; else if (s.Coyote > 0) s.Coyote--;
        if (jumpPressed) s.JumpBuffer = BufferTicks; else if (s.JumpBuffer > 0) s.JumpBuffer--;
        if (s.DropThrough > 0) s.DropThrough--;

        if (s.JumpBuffer > 0 && s.Coyote > 0 && !stunned)
        {
            s.JumpBuffer = 0;
            s.Coyote = 0;
            if (input.HasFlag(Buttons.Down) && StandingOnlyOnOneWay(s, map)) s.DropThrough = DropTicks;
            else vy = -JumpSpeed;
        }
        else if (jumpReleased && vy < 0 && !stunned) vy *= JumpCut;

        vy = MathF.Min(vy + (water ? WaterGravity : Gravity) * dt, water ? WaterFall : MaxFall);
        // 只托住正在上升的人，放開或開始下墜就失效，所以不會有人被困在半空
        if (s.Vel.Y < 0 && vy > -WindSpeed && input.HasFlag(Buttons.Jump) && map.WindAt(ArenaMap.ToTile(s.Pos.X), ArenaMap.ToTile(s.Pos.Y - Height / 2)))
            vy = -WindSpeed;
        if (Geyser.Erupting(tick) && map.GeyserAt(ArenaMap.ToTile(s.Pos.X), ArenaMap.ToTile(s.Pos.Y - Height / 2))) vy = MathF.Min(vy, -Geyser.Speed);
        s.Prev = raw;
        s.Vel = new(vx, vy);
        MoveX(ref s, vx * dt, map);
        MoveY(ref s, vy * dt, map, tick);
        // 和滾貨道一樣只挪位置、不改速度，離開風區就沒有餘速
        int gust = map.GustAt(ArenaMap.ToTile(s.Pos.X), ArenaMap.ToTile(s.Pos.Y - Height / 2));
        if (gust != 0) Carry(ref s, gust * GustSpeed * dt, map);
        if (!s.OnGround) return;
        // 只挪位置、不改速度，離開滾貨道就沒有餘速；撞牆時也不影響自己的跑速
        int belt = map.BeltAt(ArenaMap.ToTile(s.Pos.X), ArenaMap.ToTile(s.Pos.Y + 1));
        if (belt == 0) return;
        Carry(ref s, belt * BeltSpeed * dt, map);
    }

    /// <summary>站在這裡時，身體有沒有和實心的東西重疊。</summary>
    public static bool Fits(Vec2 feet, ArenaMap map)
    {
        for (int y = ArenaMap.ToTile(feet.Y - Height + .01f); y <= ArenaMap.ToTile(feet.Y - .01f); y++)
            for (int x = ArenaMap.ToTile(feet.X - HalfWidth + .01f); x <= ArenaMap.ToTile(feet.X + HalfWidth - .01f); x++)
                if (map.At(x, y) == Tile.Solid) return false;
        return true;
    }

    private static void Carry(ref MotionState s, float dx, ArenaMap map)
    {
        Vec2 own = s.Vel;
        MoveX(ref s, dx, map);
        s.Vel = own;
    }

    private static float Approach(float v, float target, float delta) =>
        v < target ? MathF.Min(v + delta, target) : MathF.Max(v - delta, target);

    private static bool StandingOnlyOnOneWay(in MotionState s, ArenaMap map)
    {
        int row = ArenaMap.ToTile(s.Pos.Y + 1);
        bool any = false;
        for (int x = ArenaMap.ToTile(s.Pos.X - HalfWidth); x <= ArenaMap.ToTile(s.Pos.X + HalfWidth - .01f); x++)
        {
            Tile t = map.At(x, row);
            if (t == Tile.Solid) return false;
            any |= t == Tile.OneWay;
        }
        return any;
    }

    private static void MoveX(ref MotionState s, float dx, ArenaMap map)
    {
        if (dx == 0) return;
        float nx = s.Pos.X + dx;
        int col = ArenaMap.ToTile(dx > 0 ? nx + HalfWidth - .01f : nx - HalfWidth);
        int top = ArenaMap.ToTile(s.Pos.Y - Height + .01f), bottom = ArenaMap.ToTile(s.Pos.Y - .01f);
        // 整個人都對準洞口才進得去；從對稱位置的洞口走出來，所以出口一定和入口一樣空
        bool passage = true;
        for (int y = top; y <= bottom; y++) passage &= map.PassageAt(col, y);
        if (passage)
        {
            float mouth = dx > 0 ? (map.Width - col) * ArenaMap.TileSize + HalfWidth : (map.Width - 1 - col) * ArenaMap.TileSize - HalfWidth;
            s.Pos = new(mouth, s.Pos.Y);
            return;
        }
        for (int y = top; y <= bottom; y++)
        {
            if (map.At(col, y) != Tile.Solid) continue;
            nx = dx > 0 ? col * ArenaMap.TileSize - HalfWidth : (col + 1) * ArenaMap.TileSize + HalfWidth;
            s.Vel = new(0, s.Vel.Y);
            break;
        }
        s.Pos = new(nx, s.Pos.Y);
    }

    private static void MoveY(ref MotionState s, float dy, ArenaMap map, int tick)
    {
        float oldY = s.Pos.Y, ny = oldY + dy;
        s.OnGround = false;
        int left = ArenaMap.ToTile(s.Pos.X - HalfWidth), right = ArenaMap.ToTile(s.Pos.X + HalfWidth - .01f);
        if (dy >= 0)
        {
            int row = ArenaMap.ToTile(ny);
            float rowTop = row * ArenaMap.TileSize;
            bool drum = false, firm = false;
            for (int x = left; x <= right; x++)
            {
                Tile t = map.At(x, row);
                if (t == Tile.Drum && oldY <= rowTop + .01f) { drum = true; continue; }
                bool lands = t == Tile.Solid ||
                    (map.PlatformAt(x, row, tick) && s.DropThrough == 0 && oldY <= rowTop + .01f);
                firm |= lands;
            }
            // 一腳踩鼓、一腳踩地時，看身體中心在哪一邊
            if (drum && (!firm || map.At(ArenaMap.ToTile(s.Pos.X), row) == Tile.Drum))
            {
                ny = rowTop;
                s.Vel = new(s.Vel.X, -DrumSpeed);
                s.Coyote = 0;
            }
            else if (firm)
            {
                ny = rowTop;
                s.OnGround = true;
                s.Vel = new(s.Vel.X, 0);
            }
        }
        else
        {
            int row = ArenaMap.ToTile(ny - Height);
            for (int x = left; x <= right; x++)
            {
                if (map.At(x, row) != Tile.Solid) continue;
                ny = (row + 1) * ArenaMap.TileSize + Height;
                s.Vel = new(s.Vel.X, 0);
                break;
            }
        }
        s.Pos = new(s.Pos.X, ny);
    }
}
