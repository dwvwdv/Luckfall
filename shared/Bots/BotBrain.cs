namespace Luckfall.Shared;

/// <summary>
/// 電腦玩家。只讀取真人也看得到的公開狀態，並且和真人一樣只輸出按鍵，沒有任何作弊權限。
/// </summary>
public sealed class BotBrain(int playerId, NavGraph nav, ulong seed)
{
    private readonly DetRandom _rng = new(seed);
    private NavGraph.Edge? _edge;
    private int _edgeTick;
    private int _goal = -1;
    private int _rethink;
    private int _attackPause;
    private bool _bombHeld, _skillHeld;

    public Buttons Think(MatchSim sim)
    {
        PlayerState me = sim.Players[playerId];
        if (sim.Phase != MatchPhase.Playing || me.Stunned) { _edge = null; _bombHeld = false; return Buttons.None; }
        if (_attackPause > 0) _attackPause--;

        Buttons move = Navigate(sim, me);
        // 按鍵需要放開再按才算一次
        bool bomb = !_bombHeld && _edge?.Kind is null or NavGraph.Kind.Walk && WantsBomb(sim, me, ref move);
        _bombHeld = bomb;
        if (bomb) move |= Buttons.Bomb;
        bool skill = !_skillHeld && me.Motion.SkillCooldown == 0 && WantsSkill(sim, me);
        _skillHeld = skill;
        return skill ? move | Buttons.Skill : move;
    }

    private Buttons Navigate(MatchSim sim, PlayerState me)
    {
        if (_edge is { } running)
        {
            bool arrived = me.Motion.OnGround && _edgeTick > 2 && nav.NodeUnder(me.Motion.Pos) != running.From;
            bool overdue = me.Motion.OnGround ? _edgeTick > running.Ticks + 6 : _edgeTick > 70;
            if (!arrived && !overdue) return running.Input(_edgeTick++);
            _edge = null;
        }
        if (!me.Motion.OnGround) return Buttons.None;
        int here = nav.NodeUnder(me.Motion.Pos);
        if (here < 0) return Buttons.None;

        bool danger = InDanger(sim, nav.Feet(here));
        if (danger) { _goal = SafestNear(sim, here); _rethink = 6; }
        else if (--_rethink <= 0 || _goal == here || _goal < 0)
        {
            _goal = ChooseGoal(sim, me, here);
            _rethink = _rng.Range(12, 24);
        }
        if (_goal < 0 || nav.Next(here, _goal) is not { } edge) return Buttons.None;
        // 安全時不主動走進即將爆炸的範圍
        if (!danger && InDanger(sim, nav.Feet(edge.To))) return Buttons.None;

        if (edge.Kind != NavGraph.Kind.Walk)
        {
            float off = nav.Feet(here).X - me.Motion.Pos.X;
            if (MathF.Abs(off) > 3f) return off > 0 ? Buttons.Right : Buttons.Left;
            if (MathF.Abs(me.Motion.Vel.X) > 20f) return Buttons.None;
        }
        _edge = edge;
        _edgeTick = 0;
        return edge.Input(_edgeTick++);
    }

    private static bool InDanger(MatchSim sim, Vec2 feet)
    {
        foreach (BombState b in sim.Bombs)
            if (MatchSim.BlastReaches(sim.Map, b.Body.Pos, feet, sim.Config.BlastRadius + 8)) return true;
        return false;
    }

    private int SafestNear(MatchSim sim, int here)
    {
        int best = -1, bestCost = int.MaxValue;
        for (int n = 0; n < nav.Count; n++)
        {
            if (nav.Feet(n).DistanceTo(nav.Feet(here)) > 170) continue;
            int cost = nav.CostTo(here, n);
            if (cost < bestCost && !InDanger(sim, nav.Feet(n))) { best = n; bestCost = cost; }
        }
        return best;
    }

    private int ChooseGoal(MatchSim sim, PlayerState me, int here)
    {
        int best = -1;
        float bestScore = 0;
        void Consider(int node, float value)
        {
            if (node < 0) return;
            int cost = nav.CostTo(here, node);
            if (cost == int.MaxValue) return;
            float score = value / (cost + 25) * _rng.Range(.8f, 1.2f);
            if (score > bestScore) { best = node; bestScore = score; }
        }
        foreach (LuckOrb o in sim.Orbs) Consider(nav.NodeBelow(o.Body.Pos), 6 + o.Value * 4);
        if (sim.NaturalSeenBy(playerId) is { } soon) Consider(nav.NodeBelow(soon), 30);
        if (_attackPause == 0 && me.ActiveBombs < sim.BombLimit(me))
            foreach (PlayerState p in sim.Players)
                if (p != me && p.CanBeHit)
                    Consider(nav.NodeBelow(p.Motion.Pos with { Y = p.Motion.Pos.Y - 1 }), p.Luck * sim.Config.DropPercent / 100f);
        return best >= 0 ? best : _rng.Range(0, nav.Count - 1);
    }

    private bool WantsSkill(MatchSim sim, PlayerState me)
    {
        float blast = sim.Config.BlastRadius;
        switch (me.Profession)
        {
            case Profession.TalismanAdept:
                bool catches = false;
                foreach (BombState b in sim.Bombs)
                {
                    if (b.OwnerId != playerId) continue;
                    if (MatchSim.BlastReaches(sim.Map, b.Body.Pos, me.Motion.Pos, blast)) return false;
                    foreach (PlayerState p in sim.Players)
                        catches |= p != me && p.CanBeHit && MatchSim.BlastReaches(sim.Map, b.Body.Pos, p.Motion.Pos, blast - 6);
                }
                return catches && _rng.NextFloat() < .3f;
            case Profession.FormationMaster:
                int loose = sim.Orbs.Where(o => o.Body.Pos.DistanceTo(me.Motion.Center) < Professions.ZoneRadius).Sum(o => o.Value);
                return loose >= 10 && _rng.NextFloat() < .2f;
            case Profession.FortuneTeller:
                // 反應時間有限，所以只有一部分機會抓得到
                return sim.Bombs.Any(b => b.Fuse is > 2 and < 12 && MatchSim.BlastReaches(sim.Map, b.Body.Pos, me.Motion.Pos, blast)) && _rng.NextFloat() < .08f;
            case Profession.Commoner:
                return me.Motion.OnGround && _edge?.Kind == NavGraph.Kind.Walk && MathF.Abs(me.Motion.Vel.X) > 60 && InDanger(sim, me.Motion.Pos) && _rng.NextFloat() < .3f;
            default: return false;
        }
    }

    private bool WantsBomb(MatchSim sim, PlayerState me, ref Buttons move)
    {
        if (_attackPause > 0 || me.BombCooldown > 0 || me.ActiveBombs >= sim.BombLimit(me)) return false;
        if (InDanger(sim, me.Motion.Pos)) return false;
        foreach (PlayerState p in sim.Players)
        {
            if (p == me || !p.CanBeHit) continue;
            Vec2 d = p.Motion.Pos - me.Motion.Pos;
            if (MathF.Abs(d.Y) > 40 || MathF.Abs(d.X) > 120) continue;
            if (_rng.NextFloat() > .25f) continue;
            _attackPause = _rng.Range(20, 70);
            _rethink = 0;
            if (MathF.Abs(d.X) > 45)
            {
                Buttons toward = d.X > 0 ? Buttons.Right : Buttons.Left;
                move = toward | Buttons.Up;
                _edge = null;
            }
            return true;
        }
        return false;
    }
}
