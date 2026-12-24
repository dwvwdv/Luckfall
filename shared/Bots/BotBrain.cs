namespace Luckfall.Shared;

public enum BotLevel : byte { Easy, Normal, Hard }

/// <summary>難度只改變判斷快慢與失誤多寡，不給任何額外數值或資訊。困難不比普通更常出手：實測出手越頻繁反而拿得越少。</summary>
/// <param name="PauseScale">兩次攻擊之間的間隔倍率。</param>
/// <param name="AttackChance">看到目標時每 tick 出手的機率。</param>
/// <param name="NoticeFuse">引信剩多少 tick 才會注意到危險；炸彈剛放下時不會立刻反應。</param>
/// <param name="SkillChance">施放技能機率的倍率。</param>
/// <param name="Hesitate">每次換目標前發呆的 tick 上限。</param>
/// <param name="Rethink">隔多少 tick 重新評估目標。</param>
public sealed record BotTuning(string Name, float PauseScale, float AttackChance, int NoticeFuse, float SkillChance, int Hesitate, int Rethink)
{
    public static readonly IReadOnlyList<BotTuning> All =
    [
        new("輕鬆", 2.6f, .08f, 10, .3f, 45, 40),
        new("普通", 1f, .25f, 60, 1f, 0, 12),
        new("困難", 1f, .25f, 34, 2.2f, 0, 5),
    ];
}

/// <summary>
/// 電腦玩家。只讀取真人也看得到的公開狀態，並且和真人一樣只輸出按鍵，沒有任何作弊權限。
/// </summary>
public sealed class BotBrain(int playerId, NavGraph nav, ulong seed, BotLevel level = BotLevel.Normal)
{
    private readonly BotTuning _tuning = BotTuning.All[(int)level];
    private readonly DetRandom _rng = new(seed);
    private NavGraph.Edge? _edge;
    private int _edgeTick;
    private int _goal = -1;
    private int _rethink;
    private int _attackPause, _idle;
    /// <summary>撤到高處的剩餘時間；期間不換目標，除非有危險或有人追上來。</summary>
    private int _retreat;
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
        if (_retreat > 0) _retreat--;
        // 撤退路上的下一步若是安全的就繼續走，不必先停下來閃
        bool escaping = _retreat > 0 && _goal >= 0 && nav.Next(here, _goal) is { } next && !InDanger(sim, nav.Feet(next.To));
        if (danger && !escaping) { _goal = SafestNear(sim, here); _rethink = 6; }
        else if (_retreat > 0 && _goal >= 0 && (_goal != here || Others(sim, me.Motion.Pos, 110) == 0)) { }
        else if (--_rethink <= 0 || _goal == here || _goal < 0)
        {
            _retreat = 0;
            _goal = ChooseGoal(sim, me, here);
            _rethink = _rng.Range(_tuning.Rethink, _tuning.Rethink * 2);
            if (_tuning.Hesitate > 0) _idle = _rng.Range(0, _tuning.Hesitate);
        }
        if (!danger && _idle > 0) { _idle--; return Buttons.None; }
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

    private bool InDanger(MatchSim sim, Vec2 feet)
    {
        foreach (BombState b in sim.Bombs)
            if (b.Fuse <= _tuning.NoticeFuse && MatchSim.BlastReaches(sim.Map, b.Body.Pos, feet, sim.Config.BlastRadius + 8)) return true;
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
        // 人越多越容易被波及，同樣的目標會挑人少的
        float Crowded(Vec2 at) => 1 + .4f * Others(sim, at, 70);
        foreach (LuckOrb o in sim.Orbs) Consider(nav.NodeBelow(o.Body.Pos), (6 + o.Value * 4) / Crowded(o.Body.Pos));
        if (sim.NaturalSeenBy(playerId) is { } soon) Consider(nav.NodeBelow(soon), 30);
        if (_attackPause == 0 && me.ActiveBombs < sim.BombLimit(me))
            foreach (PlayerState p in sim.Players)
                if (p != me && p.CanBeHit)
                    Consider(nav.NodeBelow(p.Motion.Pos with { Y = p.Motion.Pos.Y - 1 }), p.Luck * sim.Config.DropPercent / 100f / (Crowded(p.Motion.Pos) - .4f));

        int pressure = Others(sim, me.Motion.Pos, 110);
        if (pressure >= 2 && me.Luck * sim.Players.Count > sim.Players.Sum(p => p.Luck))
        {
            // 氣運高於平均又被圍住：找高處沒人的地方躲，逼別人追上來
            int refuge = -1;
            float before = bestScore;
            for (int i = 0; i < 8; i++)
            {
                int n = _rng.Range(0, nav.Count - 1);
                Vec2 feet = nav.Feet(n);
                if (feet.Y > me.Motion.Pos.Y - 60 || Others(sim, feet, 110) > 0) continue;
                Consider(n, me.Luck * sim.Config.DropPercent / 100f * pressure);
                if (bestScore > before) (refuge, before) = (best, bestScore);
            }
            if (refuge >= 0) _retreat = _rng.Range(150, 300);
        }
        return best >= 0 ? best : _rng.Range(0, nav.Count - 1);
    }

    private int Others(MatchSim sim, Vec2 at, float radius)
    {
        int count = 0;
        foreach (PlayerState p in sim.Players)
            if (p.Id != playerId && p.Motion.Pos.DistanceTo(at) < radius) count++;
        return count;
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
                return catches && Decides(.3f);
            case Profession.FormationMaster:
                int loose = sim.Orbs.Where(o => o.Body.Pos.DistanceTo(me.Motion.Center) < Professions.ZoneRadius).Sum(o => o.Value);
                return loose >= 10 && Decides(.2f);
            case Profession.FortuneTeller:
                // 反應時間有限，所以只有一部分機會抓得到
                return sim.Bombs.Any(b => b.Fuse is > 2 and < 12 && MatchSim.BlastReaches(sim.Map, b.Body.Pos, me.Motion.Pos, blast)) && Decides(.08f);
            case Profession.Commoner:
                return me.Motion.OnGround && _edge?.Kind == NavGraph.Kind.Walk && MathF.Abs(me.Motion.Vel.X) > 60 && InDanger(sim, me.Motion.Pos) && Decides(.3f);
            default: return false;
        }
    }

    private bool Decides(float chance) => _rng.NextFloat() < chance * _tuning.SkillChance;

    private bool WantsBomb(MatchSim sim, PlayerState me, ref Buttons move)
    {
        if (_attackPause > 0 || me.BombCooldown > 0 || me.ActiveBombs >= sim.BombLimit(me)) return false;
        if (InDanger(sim, me.Motion.Pos)) return false;
        foreach (PlayerState p in sim.Players)
        {
            if (p == me || !p.CanBeHit) continue;
            Vec2 d = p.Motion.Pos - me.Motion.Pos;
            if (MathF.Abs(d.Y) > 40 || MathF.Abs(d.X) > 120) continue;
            if (_rng.NextFloat() > _tuning.AttackChance) continue;
            _attackPause = (int)(_rng.Range(20, 70) * _tuning.PauseScale);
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
