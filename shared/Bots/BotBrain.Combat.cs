namespace Luckfall.Shared;

/// <summary>出手與技能。</summary>
public sealed partial class BotBrain
{
    /// <summary>
    /// 先在心裡拋一次再決定：放腳下、往左拋、往右拋各會停在哪裡，那裡炸得到誰。
    /// 平台不擋爆炸，所以從上層往下拋、跳起來往上層拋都會自然出現。
    /// </summary>
    private bool WantsBomb(MatchSim sim, PlayerState me, ref Buttons move)
    {
        if (_attackPause > 0 || me.BombCooldown > 0 || me.ActiveBombs >= sim.BombLimit(me)) return false;
        if (_rng.NextFloat() > _tuning.AttackChance || InDanger(sim, me.Motion.Pos)) return false;
        // 半空中轉身會毀掉這次跳躍，只能朝原本的方向拋
        bool free = me.Motion.OnGround && _edge?.Kind is null or NavGraph.Kind.Walk;
        float best = 0;
        int choice = 0;
        for (int dir = -1; dir <= 1; dir++)
        {
            if (!free && dir == -me.Motion.Facing) continue;
            float value = ThrowValue(sim, me, dir);
            if (value > best) (best, choice) = (value, dir);
        }
        if (best <= 0) return false;
        if (_tuning.Fumble > 0 && _rng.NextFloat() < _tuning.Fumble) choice = free ? _rng.Range(-1, 1) : 0;
        // 催符快好時，符師會很快補上第二顆，一次引爆兩顆
        bool pairs = me.Profession == Profession.TalismanAdept && me.ActiveBombs == 0 && me.Motion.SkillCooldown < 30;
        _attackPause = (int)((pairs ? _rng.Range(14, 26) : _rng.Range(32, 112)) * _tuning.PauseScale * _trait.Pause * SparsePause(sim) * PlentyPause(sim));
        _rethink = 0;
        if (choice == 0)
        {
            // 沖天炮不按上就是往前飛，往上才要按
            if (me.Trick == Trick.Rocket) move |= Buttons.Up;
            return true;
        }
        if (free)
        {
            move = choice > 0 ? Buttons.Right : Buttons.Left;
            _edge = null;
        }
        if (me.Trick == Trick.Rocket) move &= ~Buttons.Up; else move |= Buttons.Up;
        return true;
    }

    /// <summary>人少時不會有旁人製造混亂，出手得更密才熱鬧。爆竹的冷卻與數量上限照舊。</summary>
    private float SparsePause(MatchSim sim)
    {
        float missing = Math.Clamp((MatchSim.MaxPlayers - sim.Players.Count) / 4f, 0, 1);
        return 1 + (_tuning.SparsePause - 1) * missing;
    }

    /// <summary>場上能多放幾顆時（「爆竹滿手」），出手也照比例變快，不然多出來的額度用不到。</summary>
    private static float PlentyPause(MatchSim sim) => Math.Min(1, (float)Usual.MaxActiveBombs / sim.Config.MaxActiveBombs);

    private static readonly MatchConfig Usual = new();

    private float ThrowValue(MatchSim sim, PlayerState me, int dir)
    {
        if (me.Trick == Trick.Rocket) return RocketValue(sim, me, dir);
        if (me.Trick == Trick.Scatter)
            // 連珠炮不分方向，三顆的落點一起算
            return dir == 0 ? TossValue(sim, me, -1) + TossValue(sim, me, 0) + TossValue(sim, me, 1) : 0;
        return TossValue(sim, me, dir);
    }

    /// <summary>沖天炮的路線上有沒有人；太近會炸到自己，太遠對方早就走開了。</summary>
    private float RocketValue(MatchSim sim, PlayerState me, int dir)
    {
        const float near = 62, far = 240;
        Vec2 from = me.Motion.Pos - new Vec2(0, Tricks.RocketHeight), way = dir == 0 ? new(0, -1) : new(dir, 0);
        float value = 0;
        foreach (PlayerState p in _bodies)
        {
            if (Friendly(me, p)) continue;
            Vec2 to = p.Motion.Center - from;
            float along = to.X * way.X + to.Y * way.Y;
            if (along is < near or > far || (to - way * along).Length > 16) continue;
            int arrive = (int)(along / (Tricks.RocketSpeed * MatchConfig.Dt));
            if (p.Motion.Stun + p.Protect < arrive && sim.Ground.HasLineOfSight(from, from + way * along)) value = Math.Max(value, p.Luck);
        }
        return value;
    }

    private float TossValue(MatchSim sim, PlayerState me, int dir)
    {
        // 初速與 MatchSim.TryPlaceBomb 相同；差一點沒關係，真人也是憑手感
        var body = new Body
        {
            Pos = me.Motion.Pos with { Y = me.Motion.Pos.Y - (dir != 0 ? BombState.TossHeight : BombState.Radius) },
            Vel = dir != 0 ? new(dir * BombState.TossSpeed + me.Motion.Vel.X * BombState.TossCarry, -BombState.TossLift) : Vec2.Zero,
        };
        for (int t = 0; t < sim.Config.BombFuseTicks; t++) body.Step(sim.Ground, BombState.Radius, .35f, true, sim.Tick + t);
        float value = 0;
        foreach (PlayerState p in _bodies)
        {
            // 爆炸時還在僵直或保護中的人炸了也沒用
            if (Friendly(me, p) || p.Motion.Stun + p.Protect >= sim.Config.BombFuseTicks - 4) continue;
            // 對方會動，落點差一點也值得逼他閃；被自己的陣或蠱罐拖慢的人優先
            if (sim.BlastReaches(body.Pos, p.Motion.Pos, sim.Config.Blast(me.Trick) + 20)) value += InMyZone(sim, p) || p.Motion.Slow > 10 ? p.Luck * 2 : p.Luck;
        }
        return value;
    }

    private bool InMyZone(MatchSim sim, PlayerState p)
    {
        foreach (ZoneState z in sim.Zones)
            if (z.OwnerId == playerId && z.Pos.DistanceTo(p.Motion.Center) < Professions.ZoneRadius) return true;
        return false;
    }

    private bool Decides(float chance) => _rng.NextFloat() < chance * _tuning.SkillChance;

    private bool WantsSkill(MatchSim sim, PlayerState me, ref Buttons move)
    {
        switch (me.Profession)
        {
            case Profession.TalismanAdept:
                bool catches = false;
                foreach (BombState b in sim.Bombs)
                {
                    if (b.OwnerId != playerId) continue;
                    float blast = sim.Config.Blast(b.Trick);
                    if (sim.BlastReaches(b.Body.Pos, me.Motion.Pos, blast)) return false;
                    // 夜裡看不到的人不算，和真人一樣只能憑看得到的判斷
                    foreach (PlayerState p in sim.Players)
                        catches |= !Friendly(me, p) && p.CanBeHit && sim.BlastReaches(b.Body.Pos, p.Motion.Pos, blast - 6) && Night.Sees(sim, me, p, p.Motion.Pos);
                }
                return catches && Decides(.45f);
            case Profession.FormationMaster:
                int loose = 0;
                foreach (LuckOrb o in sim.Orbs)
                    if (o.Body.Pos.DistanceTo(me.Motion.Center) < Professions.ZoneRadius) loose += o.Value;
                if (loose >= 10) return Decides(.2f);
                // 沒有氣運可吸時，拿來困住炸彈旁的人，或拖慢追上來的人
                bool chased = _retreat > 0 && _goal != nav.NodeUnder(me.Motion.Pos) && Others(sim, me.Motion.Center, Professions.ZoneRadius, true) >= 2;
                return (chased || TrapsSomeone(sim, me)) && Decides(.08f);
            case Profession.FortuneTeller:
                // 反應時間有限，所以只有一部分機會抓得到
                foreach (BombState b in sim.Bombs)
                    if (b.Fuse is > 2 and < 12 && Harms(sim, b) && sim.BlastReaches(b.Body.Pos, me.Motion.Pos, sim.Config.Blast(b.Trick))) return Decides(.056f);
                return false;
            case Profession.Commoner:
                if (!me.Motion.OnGround || _edge?.Kind != NavGraph.Kind.Walk) return false;
                return RollEscapes(sim, me) && Decides(.06f) || RollSteals(sim, me) && Decides(.03f);
            case Profession.ShadowPuppeteer:
                // 氣運太少時省著用；有人在附近看著才騙得到人
                return me.Luck >= 20 && me.Motion.OnGround && Others(sim, me.Motion.Pos, 150, true) > 0 && Decides(.05f);
            case Profession.NightWatchman:
                if (!me.Trail.TryPeek(out Vec2 back) || back.DistanceTo(me.Motion.Pos) < 60 || InDanger(sim, back)) return false;
                // 快被炸到，或剛被炸飛、氣運掉在原本站的地方
                return AboutToBeHit(sim, me) && Decides(.09f)
                    || _piles.Exists(p => p.Value >= 8 && p.At.DistanceTo(back) < 60 && p.At.DistanceTo(me.Motion.Pos) > 90) && Decides(.12f);
            case Profession.GuWitch:
                if (!me.Motion.OnGround || InDanger(sim, me.Motion.Pos)) return false;
                foreach (TrapState t in sim.Traps)
                    if (t.OwnerId == playerId && t.Body.Pos.DistanceTo(me.Motion.Pos) < 70) return false;
                return Others(sim, me.Motion.Pos, 200, true) > 0 && Decides(.05f);
            case Profession.Carpenter:
                return me.Motion.OnGround && (WallSaves(sim, me) is not 0 and var side && Decides(.15f) && Hands(ref move, side > 0 ? Buttons.Right : Buttons.Left) || Chased(sim, me) && Decides(.02f) && Hands(ref move, Buttons.None))
                    || SharesPlatform(sim, me) && Decides(.01f) && Hands(ref move, Buttons.Down);
            default: return false;
        }
    }

    /// <summary>木匠要做哪一種看上下鍵；走路時按著的跳與下先放開。</summary>
    private bool Hands(ref Buttons move, Buttons way)
    {
        move &= ~(Buttons.Up | Buttons.Down | Buttons.Jump);
        // 要先轉身的話就別往另一邊走
        if (way is Buttons.Left or Buttons.Right) (move, _edge) = (move & ~(Buttons.Left | Buttons.Right), null);
        move |= way;
        return true;
    }

    /// <summary>引信快完，而且自己還在範圍裡。反應時間有限，所以只有一部分機會抓得到。</summary>
    private bool AboutToBeHit(MatchSim sim, PlayerState me)
    {
        if (!me.CanBeHit) return false;
        foreach (BombState b in sim.Bombs)
            if (b.Fuse is > 2 and < 12 && Harms(sim, b) && sim.BlastReaches(b.Body.Pos, me.Motion.Pos, sim.Config.Blast(b.Trick))) return true;
        return false;
    }

    /// <summary>現在往哪一邊立牆，就擋得住快要炸到自己的那顆；都擋不住是 0。</summary>
    private int WallSaves(MatchSim sim, PlayerState me)
    {
        if (!me.CanBeHit) return 0;
        foreach (BombState b in sim.Bombs)
        {
            float blast = sim.Config.Blast(b.Trick);
            if (b.Fuse is <= 2 or >= 24 || !Harms(sim, b) || !sim.BlastReaches(b.Body.Pos, me.Motion.Pos, blast)) continue;
            MotionState turned = me.Motion;
            turned.Facing = (sbyte)(b.Body.Pos.X > me.Motion.Pos.X ? 1 : -1);
            if (WorkSite.Plan(turned, Buttons.None, sim.Ground) is { } wall
                && !MatchSim.BlastReaches(WorkSite.Apply(sim.Ground, [wall]), b.Body.Pos, me.Motion.Pos, blast, sim.Fallen)) return turned.Facing;
        }
        return 0;
    }

    /// <summary>氣運比別人多，而有人正面追上來。</summary>
    private bool Chased(MatchSim sim, PlayerState me)
    {
        foreach (PlayerState p in _bodies)
        {
            float ahead = (p.Motion.Pos.X - me.Motion.Pos.X) * me.Motion.Facing;
            if (!Friendly(me, p) && p.Luck < me.Luck && ahead is > 34 and < 90 && MathF.Abs(p.Motion.Pos.Y - me.Motion.Pos.Y) < 8) return true;
        }
        return false;
    }

    /// <summary>和對手站在同一塊平台上，拆掉它兩個人都會掉下去，打亂他的腳步。</summary>
    private bool SharesPlatform(MatchSim sim, PlayerState me)
    {
        if (!me.Motion.OnGround || sim.Ground.At(ArenaMap.ToTile(me.Motion.Pos.X), ArenaMap.ToTile(me.Motion.Pos.Y + 1)) != Tile.OneWay) return false;
        foreach (PlayerState p in _bodies)
            if (!Friendly(me, p) && p.Motion.OnGround && p.Luck > me.Luck && MathF.Abs(p.Motion.Pos.X - me.Motion.Pos.X) < 40 && MathF.Abs(p.Motion.Pos.Y - me.Motion.Pos.Y) < 2) return true;
        return false;
    }

    /// <summary>放完技能接著做什麼。</summary>
    private void FollowUp(PlayerState me)
    {
        if (me.Profession == Profession.TalismanAdept) _rethink = 10; // 等炸完再去撿
        if (me.Profession == Profession.FormationMaster) _attackPause = 0;
    }

    /// <summary>有人正站在即將爆炸的範圍裡，減速會讓他來不及跑。</summary>
    private bool TrapsSomeone(MatchSim sim, PlayerState me)
    {
        foreach (BombState b in sim.Bombs)
        {
            if (b.Fuse is < 9 or > 39 || sim.BlastReaches(b.Body.Pos, me.Motion.Pos, sim.Config.Blast(b.Trick))) continue;
            foreach (PlayerState p in sim.Players)
                if (!Friendly(me, p) && !Teams.Allied(sim.Players[b.OwnerId], p) && p.CanBeHit && p.Motion.Center.DistanceTo(me.Motion.Center) < Professions.ZoneRadius - 10
                    && sim.BlastReaches(b.Body.Pos, p.Motion.Pos, sim.Config.Blast(b.Trick)) && Night.Sees(sim, me, p, p.Motion.Pos)) return true;
        }
        return false;
    }

    /// <summary>快爆了，用走的來不及、翻滾才逃得掉。</summary>
    private bool RollEscapes(MatchSim sim, PlayerState me)
    {
        foreach (BombState b in sim.Bombs)
        {
            float blast = sim.Config.Blast(b.Trick);
            if (b.Fuse is < 4 or > 16 || !Harms(sim, b) || !sim.BlastReaches(b.Body.Pos, me.Motion.Pos, blast)) continue;
            float away = (me.Motion.Pos.X - b.Body.Pos.X) * me.Motion.Facing;
            float rolled = away + Math.Min(b.Fuse, (int)PlayerMotion.RollTicks) * MatchConfig.Dt * PlayerMotion.RollSpeed;
            float walked = away + b.Fuse * MatchConfig.Dt * PlayerMotion.RunSpeed;
            return away > -10 && rolled > blast && walked < blast + 6;
        }
        return false;
    }

    /// <summary>前方同一層的氣運有人在搶，翻過去先拿。</summary>
    private bool RollSteals(MatchSim sim, PlayerState me)
    {
        if (InDanger(sim, me.Motion.Pos)) return false;
        foreach ((Vec2 at, int value) in _piles)
        {
            float ahead = (at.X - me.Motion.Pos.X) * me.Motion.Facing;
            if (value < 6 || ahead is < 50 or > 130 || MathF.Abs(at.Y - me.Motion.Center.Y) > 20) continue;
            if (Others(sim, at, ahead + 20, true) > 0 && !InDanger(sim, at)) return true;
        }
        return false;
    }
}
