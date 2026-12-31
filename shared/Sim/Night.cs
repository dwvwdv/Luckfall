namespace Luckfall.Shared;

/// <summary>
/// 「夜黑風高」：對局中只看得見身邊的人。誰看得到誰只寫在這裡，伺服器（快照）、電腦與畫面用同一條規則；
/// 看不到的人連位置都不寫進快照，改過的客戶端也找不出來。氣運、福袋與爆竹自己會發光，永遠看得到；榜首的皇冠也會發光，所以大家都看得到榜首。
/// </summary>
public static class Night
{
    /// <summary>點著的爆竹照亮多遠。</summary>
    public const float FuseLight = 44;
    /// <summary>看不到的人在快照裡的位置，比任何場地都遠；連線時座標最大只到 2047。</summary>
    public static readonly Vec2 Nowhere = new(2000, 2000);

    /// <summary>快照裡的這個位置代表看不到人。</summary>
    public static bool Hides(Vec2 at) => at.X >= Nowhere.X;

    /// <param name="viewer">誰在看；隊友看得到的，他也看得到。</param>
    /// <param name="who">對手的身體，分身也算。</param>
    /// <param name="at">這個身體在哪裡。</param>
    public static bool Sees(MatchSim sim, PlayerState viewer, PlayerState who, Vec2 at)
    {
        if (sim.Config.Sight <= 0 || sim.Phase != MatchPhase.Playing || who.Id == viewer.Id || Teams.Allied(viewer, who)) return true;
        if (Crowned(sim, who.Id)) return true;
        // 剛被炸到的人身上冒著火星，撿氣運的人才知道往哪裡去
        if (who.Stunned || at.DistanceTo(viewer.Motion.Pos) <= sim.Config.Sight) return true;
        if (viewer.Team != Teams.None)
            foreach (PlayerState p in sim.Players)
                if (Teams.Allied(viewer, p) && at.DistanceTo(p.Motion.Pos) <= sim.Config.Sight) return true;
        foreach (BombState b in sim.Bombs)
            if (at.DistanceTo(b.Body.Pos) <= FuseLight) return true;
        return false;
    }

    /// <summary>
    /// 這件事要不要讓 viewer 知道。看不到的人放技能、擋下爆炸、踩到蠱罐、撿走東西，事件裡就有他的位置，送出去等於告訴大家他在哪；
    /// 和自己或隊友有關的照送。被炸到的人身上冒火星本來就看得到，所以炸中照送，結算的統計才完整。
    /// </summary>
    public static bool Shows(MatchSim sim, int viewerId, GameEvent e)
    {
        if (sim.Config.Sight <= 0 || e.Kind is not (EventKind.SkillUsed or EventKind.Warded or EventKind.TrapSprung or EventKind.LuckPicked or EventKind.BagPicked or EventKind.DecoyGone)) return true;
        if (e.PlayerId < 0 || e.PlayerId >= sim.Players.Count || viewerId < 0 || viewerId >= sim.Players.Count) return true;
        PlayerState viewer = sim.Players[viewerId];
        if (Teams.Allied(viewer, sim.Players[e.PlayerId]) || e.PlayerId == viewerId) return true;
        if (e.OtherId >= 0 && e.OtherId < sim.Players.Count && (e.OtherId == viewerId || Teams.Allied(viewer, sim.Players[e.OtherId]))) return true;
        PlayerState who = sim.Players[e.PlayerId];
        // 分身消失的地方是分身站的地方，不是本尊
        return Sees(sim, viewer, who, e.Kind == EventKind.DecoyGone ? e.Pos : who.Motion.Pos);
    }

    /// <summary>氣運是不是單獨最多；並列時沒有人戴皇冠。分身跟著本尊戴。</summary>
    private static bool Crowned(MatchSim sim, int id)
    {
        foreach (PlayerState p in sim.Players)
            if (p.Id != id && p.Luck >= sim.Players[id].Luck) return false;
        return true;
    }
}
