namespace Luckfall.Shared;

public readonly record struct PlayerView(
    int Id, string Name, Vec2 Pos, Vec2 Vel, sbyte Facing, bool OnGround, bool Stunned, bool Protected,
    bool Warded, bool Rolling, Profession Profession,
    int Luck, int HitsLanded, int HitsTaken, int Collected, Trick Trick, int Team = Teams.None, bool Away = false, bool Slowed = false);
public readonly record struct ZoneView(int Id, int OwnerId, Vec2 Pos, int TicksLeft);
public readonly record struct BombView(int Id, int OwnerId, Vec2 Pos, int Fuse, Trick Trick);
/// <param name="HolderId">誰抱著；-1 是在地上。</param>
public readonly record struct BowlView(int HolderId, Vec2 Pos);
public readonly record struct BagView(int Id, Vec2 Pos, int Life);
/// <param name="TicksLeft">只有放的人和隊友知道；對手看到的是 0，而且不知道這是分身還是本尊，見 <see cref="PlayerState.Shown"/>。</param>
public readonly record struct DecoyView(int Id, int OwnerId, Vec2 Pos, Vec2 Vel, sbyte Facing, bool OnGround, int TicksLeft, bool Slowed = false)
{
    /// <summary>收件者看得出是假的。</summary>
    public bool Known => TicksLeft > 0;
}
/// <param name="Armed">長好了，踩到會中。</param>
public readonly record struct TrapView(int Id, int OwnerId, Vec2 Pos, bool Armed);
public readonly record struct WorkView(int Id, int OwnerId, WorkSite Site, int TicksLeft);
public readonly record struct OrbView(int Id, Vec2 Pos, int Value, bool Natural, int Life);

/// <summary>
/// 畫面唯一的資料來源。單機由本地模擬擷取，連線時由伺服器送來，畫面層分不出差別，
/// 也因此碰不到「下一波氣運在哪」這類不該提前知道的資訊。
/// </summary>
public sealed class MatchSnapshot
{
    public required int Tick { get; init; }
    public required MatchPhase Phase { get; init; }
    public required int CountdownLeft { get; init; }
    public required int TicksLeft { get; init; }
    public required Vec2? PendingNatural { get; init; }
    public required PlayerView[] Players { get; init; }
    public required BombView[] Bombs { get; set; }
    public required OrbView[] Orbs { get; init; }
    public required ZoneView[] Zones { get; init; }
    public required BagView[] Bags { get; init; }
    /// <summary>聚寶盆，見 <see cref="BowlState"/>；沒有時是 null。</summary>
    public BowlView? Bowl { get; init; }
    public required DecoyView[] Decoys { get; init; }
    /// <summary>收件者看得到的毒菇：自己與隊友的，以及走近了的。</summary>
    public required TrapView[] Traps { get; init; }
    /// <summary>木匠改過的地方，依動工先後。</summary>
    public required WorkView[] Works { get; init; }
    /// <summary>倒下的屏風，每面一個位元。</summary>
    public required byte Fallen { get; init; }
    /// <summary>收件者自己的技能剩餘冷卻。</summary>
    public required int SkillCooldown { get; set; }

    /// <param name="crew">幾個人看同一個畫面，編號從 0 起。不同隊時，他們的分身都不標明，否則旁邊的人一眼就看出來。</param>
    public static MatchSnapshot Capture(MatchSim sim, int viewerId, int crew = 1) => new()
    {
        Tick = sim.Tick,
        Phase = sim.Phase,
        CountdownLeft = sim.CountdownLeft,
        TicksLeft = sim.TicksLeft,
        PendingNatural = sim.NaturalSeenBy(viewerId),
        Fallen = sim.Fallen,
        SkillCooldown = sim.Players[viewerId].Motion.SkillCooldown,
        Players = [.. sim.Players.Select(p => View(p, Veil(sim, viewerId, crew, p, Knows(sim, viewerId, p.Id) || p.Id < crew && crew > 1 ? p.Motion : p.Shown.Motion)))],
        Bombs = [.. sim.Bombs.Select(b => new BombView(b.Id, b.OwnerId, b.Body.Pos, b.Fuse, b.Trick))],
        Orbs = [.. sim.Orbs.Select(o => new OrbView(o.Id, o.Body.Pos, o.Value, o.Natural, o.Life))],
        Zones = [.. sim.Zones.Select(z => new ZoneView(z.Id, z.OwnerId, z.Pos, z.TicksLeft))],
        Bags = [.. sim.Bags.Select(b => new BagView(b.Id, b.Body.Pos, b.Life))],
        Bowl = sim.Bowl is { } bowl ? new(bowl.HolderId, bowl.Body.Pos) : null,
        Decoys = [.. sim.Decoys.Select(d => Veil(sim, viewerId, crew, d, crew > 1 && d.OwnerId < crew && !Teams.Allied(sim.Players[0], sim.Players[1])
            ? View(d, true) with { TicksLeft = 0 } : View(d, Knows(sim, viewerId, d.OwnerId))))],
        Traps = [.. sim.Traps.Where(t => !t.Armed || t.OwnerId < crew && crew > 1 || Knows(sim, viewerId, t.OwnerId) || Near(sim, viewerId, t)).Select(t => new TrapView(t.Id, t.OwnerId, t.Body.Pos, t.Armed))],
        Works = [.. sim.Works.Select(w => new WorkView(w.Id, w.OwnerId, w.Site, w.TicksLeft))],
    };

    /// <summary>自己與隊友的分身看得出是假的。</summary>
    private static bool Knows(MatchSim sim, int viewer, int owner) => viewer == owner || Teams.Allied(sim.Players[viewer], sim.Players[owner]);

    /// <summary>看不到的人不寫出位置，見 <see cref="Night"/>。同一個畫面前有好幾個人時，誰看得到都算。</summary>
    private static MotionState Veil(MatchSim sim, int viewer, int crew, PlayerState who, MotionState body) =>
        Seen(sim, viewer, crew, who, body.Pos) ? body : new() { Profession = body.Profession, Pos = Night.Nowhere, Facing = 1 };

    private static DecoyView Veil(MatchSim sim, int viewer, int crew, DecoyState d, DecoyView view) =>
        Seen(sim, viewer, crew, d.Body, view.Pos) ? view : view with { Pos = Night.Nowhere, Vel = default, Facing = 1, OnGround = false, Slowed = false };

    private static bool Seen(MatchSim sim, int viewer, int crew, PlayerState who, Vec2 at)
    {
        for (int i = viewer; i < Math.Max(crew, viewer + 1); i++)
            if (Night.Sees(sim, sim.Players[i], who, at)) return true;
        return false;
    }

    private static bool Near(MatchSim sim, int viewer, TrapState t) => sim.Players[viewer].Motion.Pos.DistanceTo(t.Body.Pos) <= Professions.TrapSight;

    /// <summary>這一刻的地形。</summary>
    public ArenaMap Ground(ArenaMap map) => WorkSite.Apply(map, Works.Select(w => w.Site));

    private static PlayerView View(PlayerState p, in MotionState m) => new(p.Id, p.Name, m.Pos, m.Vel, m.Facing,
        m.OnGround, p.Stunned, p.Protect > 0, p.Ward > 0, p.Motion.Roll > 0, p.Profession, p.Luck, p.HitsLanded, p.HitsTaken, p.LuckCollected, p.Trick, p.Team, Slowed: m.Slow > 0);

    private static DecoyView View(DecoyState d, bool known)
    {
        MotionState m = (known ? d.Body : d.Shown).Motion;
        return new(d.Id, d.OwnerId, m.Pos, m.Vel, m.Facing, m.OnGround, known ? d.TicksLeft : 0, m.Slow > 0);
    }

    public List<RankEntry> Ranking() =>
        Rankings.Build(Players.Select(p => (p.Id, p.Name, p.Luck)));

    /// <summary>分隊對戰。</summary>
    public bool Teamed => Players[0].Team != Teams.None;
    public int TeamLuck(int team) => Teams.Luck(Players.Select(p => (p.Team, p.Luck)), team);
}

public static class Rankings
{
    /// <summary>依氣運排名，同分同名次（1、1、3）。</summary>
    public static List<RankEntry> Build(IEnumerable<(int Id, string Name, int Luck)> players)
    {
        var result = new List<RankEntry>();
        foreach (var (id, name, luck) in players.OrderByDescending(p => p.Luck).ThenBy(p => p.Id))
        {
            int rank = result.Count > 0 && result[^1].Luck == luck ? result[^1].Rank : result.Count + 1;
            result.Add(new(rank, id, name, luck));
        }
        return result;
    }
}
