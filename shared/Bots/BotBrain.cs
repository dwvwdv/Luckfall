namespace Luckfall.Shared;

public enum BotLevel : byte { Easy, Normal, Hard }

/// <summary>難度只改變判斷快慢與失誤多寡，不給任何額外數值或資訊。困難不比普通更常出手：實測出手越頻繁反而拿得越少。</summary>
/// <param name="PauseScale">兩次攻擊之間的間隔倍率。</param>
/// <param name="SparsePause">四人以下時，出手間隔再乘多少；五到七人依人數漸變，八人不變。輕鬆本來就很亂，不再加快。</param>
/// <param name="AttackChance">看到目標時每 tick 出手的機率。</param>
/// <param name="NoticeFuse">引信剩多少 tick 才會注意到危險；炸彈剛放下時不會立刻反應。</param>
/// <param name="SkillChance">施放技能機率的倍率。</param>
/// <param name="Hesitate">每次換目標前發呆的 tick 上限。</param>
/// <param name="Rethink">隔多少 tick 重新評估目標。</param>
/// <param name="Fumble">出手時丟錯方向的機率。</param>
public sealed record BotTuning(string Name, float PauseScale, float SparsePause, float AttackChance, int NoticeFuse, float SkillChance, int Hesitate, int Rethink, float Fumble)
{
    public static readonly IReadOnlyList<BotTuning> All =
    [
        new("輕鬆", 2.6f, 1f, .08f, 10, .3f, 45, 40, .5f),
        new("普通", 1f, .4f, .25f, 60, 1f, 0, 12, 0),
        new("困難", 1f, .4f, .25f, 34, 2.2f, 0, 5, 0),
    ];
}

/// <summary>
/// 電腦玩家。只讀取真人也看得到的公開狀態，並且和真人一樣只輸出按鍵，沒有任何作弊權限。
/// 這個檔案負責去哪裡，出手與技能在 BotBrain.Combat.cs。
/// </summary>
/// <param name="puppet">要操縱的分身；給了就只負責走動，不出手。</param>
public sealed partial class BotBrain(int playerId, NavGraph nav, ulong seed, BotLevel level = BotLevel.Normal, BotTrait? trait = null, PlayerState? puppet = null)
{
    private readonly BotTrait _trait = trait ?? BotTrait.Plain;
    private readonly BotTuning _tuning = BotTuning.All[(int)level];
    private readonly DetRandom _rng = new(seed);
    private NavGraph.Edge? _edge;
    private int _edgeTick;
    private int _goal = -1;
    private int _rethink;
    private int _attackPause, _idle;
    /// <summary>撤到高處的剩餘時間；期間不換目標，除非有危險或有人追上來。</summary>
    private int _retreat;
    /// <summary>想追的人就在腳邊卻一直沒出手的時間，以及因此暫時不追人的剩餘時間。</summary>
    private int _standoff, _bored;
    /// <summary>開始對峙的地方；離開這附近就重新計時。</summary>
    private Vec2 _anchor;
    /// <summary>起跳前對準格子中心已經花了多久。</summary>
    private int _aligning;
    /// <summary>同一段路接連跳失敗幾次了。</summary>
    private (int From, int To, int Times) _missed;
    /// <summary>沒有照著路線、卻一直在半空中的時間，以及因此決定往哪邊離開。</summary>
    private int _adrift;
    private Buttons _way;
    /// <summary>站在木匠搭的東西上多久了。</summary>
    private int _perched;
    /// <summary>目前的目標是躲爆炸選的。</summary>
    private bool _dodging;
    private bool _bombHeld, _skillHeld;
    private readonly List<(Vec2 At, int Value)> _piles = [];
    private readonly List<int> _region = [];

    public Buttons Think(MatchSim sim)
    {
        PlayerState me = puppet ?? sim.Players[playerId];
        if (sim.Phase != MatchPhase.Playing || me.Stunned) { _edge = null; _bombHeld = false; return Buttons.None; }
        LookAround(sim);
        if (_attackPause > 0) _attackPause--;
        if (_bored > 0) _bored--;

        Buttons move = Navigate(sim, me);
        if (puppet != null)
        {
            Feint(sim, me);
            return move;
        }
        // 按鍵需要放開再按才算一次
        bool bomb = !_bombHeld && WantsBomb(sim, me, ref move);
        _bombHeld = bomb;
        if (bomb) move |= Buttons.Bomb;
        bool skill = !_skillHeld && me.Motion.SkillCooldown == 0 && !(bomb && me.Profession == Profession.Carpenter) && WantsSkill(sim, me, ref move);
        _skillHeld = skill;
        if (!skill) return move;
        FollowUp(me);
        return move | Buttons.Skill;
    }

    /// <summary>分身貼近對手後裝作剛放完爆竹，先往沒人的地方跑開；一直黏著人又不出手，一看就是假的。</summary>
    private void Feint(MatchSim sim, PlayerState me)
    {
        if (_attackPause > 0 || Others(sim, me.Motion.Pos, 50, true) == 0 || _rng.NextFloat() > .1f) return;
        (_attackPause, _rethink) = ((int)(_rng.Range(32, 112) * SparsePause(sim)), 0);
        for (int i = 0; i < 8; i++)
        {
            int away = _rng.Range(0, nav.Count - 1);
            if (!nav.CanStand(away) || nav.Feet(away).DistanceTo(me.Motion.Pos) is < 80 or > 260 || Others(sim, nav.Feet(away), 80, true) > 0) continue;
            (_goal, _retreat) = (away, 40);
            return;
        }
    }

    private Buttons Navigate(MatchSim sim, PlayerState me)
    {
        if (_edge is { } running)
        {
            bool arrived = me.Motion.OnGround && _edgeTick > 2 && nav.NodeUnder(me.Motion.Pos) != running.From;
            bool overdue = me.Motion.OnGround ? _edgeTick > running.Ticks + 6 : _edgeTick > 70;
            if (!arrived && !overdue) return running.Input(_edgeTick++);
            _edge = null;
            // 撞到天花板再被風吹落到隔壁格，也算沒跳成
            if (running.Kind != NavGraph.Kind.Walk && me.Motion.OnGround)
            {
                bool again = (running.From, running.To) == (_missed.From, _missed.To);
                if (nav.NodeUnder(me.Motion.Pos) != running.To) _missed = (running.From, running.To, again ? _missed.Times + 1 : 1);
                else if (again) _missed = default;
            }
            // 起跳點差一兩個像素就可能撞到天花板落回原地；照原路再試通常還是失敗，先往別處走幾步
            if (!arrived && me.Motion.OnGround && running.Kind != NavGraph.Kind.Walk)
                (_goal, _rethink, _retreat) = (Somewhere(), 20, 0);
        }
        if (!me.Motion.OnGround)
        {
            // 被炸到鼓上時，一落下又被彈起，永遠等不到站穩；過一陣子就往場中央那一側離開
            if (++_adrift < 45) return Buttons.None;
            if (_adrift == 45) _way = me.Motion.Pos.X < sim.Map.PixelWidth / 2f ? Buttons.Right : Buttons.Left;
            return _way;
        }
        _adrift = 0;
        int here = nav.NodeUnder(me.Motion.Pos);
        // 只有腳下踩的是木匠的木作才要下來；踩在原本的地形上只是剛好不在路線點上
        if (here < 0) return sim.Works.Count > 0 && OnWork(sim, me.Motion.Pos) ? LeaveWork(sim, me) : Buttons.None;
        _perched = 0;

        bool danger = InDanger(sim, nav.Feet(here));
        // 到了高處只喘口氣，不會一直站著等
        if (_retreat > 0) _retreat = _goal == here ? puppet != null ? 0 : Math.Min(_retreat - 1, 45) : _retreat - 1;
        // 撤退路上的下一步若是安全的就繼續走，不必先停下來閃
        bool escaping = _retreat > 0 && _goal >= 0 && nav.Next(here, _goal) is { } next && !InDanger(sim, nav.Feet(next.To));
        if (danger && !escaping) { _goal = SafestNear(sim, here); _rethink = 6; _dodging = true; }
        else if (_retreat > 0 && _goal >= 0 && (_goal != here || Others(sim, me.Motion.Pos, 110, true) == 0)) { }
        else if (--_rethink <= 0 || _goal == here || _goal < 0)
        {
            _retreat = 0;
            _dodging = false;
            _goal = ChooseGoal(sim, me, here);
            // 有些位置怎麼丟都炸不到腳邊的人（例如爆竹會被氣流吹走），兩個電腦會互相等到天荒地老
            // 兩人也可能在相鄰兩格之間互相追，每次換目標都隔好幾個 tick，所以算多一點
            if (me.Motion.Pos.DistanceTo(_anchor) > 48) (_anchor, _standoff) = (me.Motion.Pos, 0);
            bool beside = nav.Feet(_goal).DistanceTo(nav.Feet(here)) <= ArenaMap.TileSize;
            _standoff = _attackPause > 0 || !beside ? 0 : _standoff + (_goal == here ? 1 : 3);
            if (_standoff > 20) (_standoff, _bored) = (0, 90);
            _rethink = _rng.Range(_tuning.Rethink, _tuning.Rethink * 2);
            if (_tuning.Hesitate > 0) _idle = _rng.Range(0, _tuning.Hesitate);
        }
        if (!danger && _idle > 0) { _idle--; return Buttons.None; }
        if (_goal < 0 || nav.Next(here, _goal) is not { } edge) return Buttons.None;
        // 安全時不主動走進即將爆炸的範圍；馬上另找目標，別在旁邊乾等
        if (!danger && InDanger(sim, nav.Feet(edge.To))) { _rethink = Math.Min(_rethink, 3); return Buttons.None; }

        // 要去的雲台到時候散著：快聚起來就等一下，不然先往別處走走
        if (!danger && Absent(sim, edge) is > 0 and var wait)
        {
            if (wait > 20) (_goal, _rethink, _retreat) = (Somewhere(), wait, 0);
            return Buttons.None;
        }

        if (edge.Kind != NavGraph.Kind.Walk)
        {
            float off = nav.Feet(here).X + Shift(sim, nav.Feet(here), edge) - me.Motion.Pos.X;
            if (MathF.Abs(off) > 3f) { _aligning++; return off > 0 ? Buttons.Right : Buttons.Left; }
            // 滾貨道會一直把人推離中心，等不到停穩；對準過久就直接跳
            if (MathF.Abs(me.Motion.Vel.X) > 20f && _aligning++ < 15) return Buttons.None;
        }
        _aligning = 0;
        // 前面被木牆擋住就跳過去
        if (edge.Kind == NavGraph.Kind.Walk && WalledOff(sim, me, edge.Dir)) edge = edge with { Kind = NavGraph.Kind.Jump, JumpHold = 16, Ticks = 30 };
        _edge = edge;
        _edgeTick = 0;
        return edge.Input(_edgeTick++);
    }

    /// <summary>
    /// 同一段路接連失敗，多半是每次都差同樣的一點點：往上風那一側挪一些再跳，沒有風就左右輪流試。
    /// 風看起跳點身體中間那一格，和 <see cref="PlayerMotion"/> 一樣；看起跳點而不是人在哪，走到一半跨過風的邊界時才不會左右來回。
    /// </summary>
    private float Shift(MatchSim sim, Vec2 from, in NavGraph.Edge edge)
    {
        if (_missed.Times < 2 || (edge.From, edge.To) != (_missed.From, _missed.To)) return 0;
        int gust = sim.Map.GustAt(ArenaMap.ToTile(from.X), ArenaMap.ToTile(from.Y - PlayerMotion.Height / 2));
        return 3f * (gust != 0 ? -gust : _missed.Times % 2 == 0 ? 1 : -1);
    }

    private static bool WalledOff(MatchSim sim, PlayerState me, int dir)
    {
        if (sim.Works.Count == 0) return false;
        (int x, int y) = (ArenaMap.ToTile(me.Motion.Pos.X + dir * (PlayerMotion.HalfWidth + 10)), ArenaMap.ToTile(me.Motion.Pos.Y - 1));
        return sim.Ground.At(x, y) == Tile.Solid && sim.Map.At(x, y) != Tile.Solid;
    }

    /// <summary>腳下（含左右半個身寬）有一格是木作改出來的。</summary>
    private static bool OnWork(MatchSim sim, Vec2 feet)
    {
        int y = ArenaMap.ToTile(feet.Y + 1);
        foreach (float dx in (float[])[0, -PlayerMotion.HalfWidth, PlayerMotion.HalfWidth - .01f])
        {
            int x = ArenaMap.ToTile(feet.X + dx);
            if (sim.Ground.At(x, y) != sim.Map.At(x, y)) return true;
        }
        return false;
    }

    /// <summary>尋路圖只認得原本的場地。站在木台上就往下跳，站在牆頂就往目標那一側走下去；一直下不來就換一邊。</summary>
    private Buttons LeaveWork(MatchSim sim, PlayerState me)
    {
        _perched++;
        if (sim.Ground.At(ArenaMap.ToTile(me.Motion.Pos.X), ArenaMap.ToTile(me.Motion.Pos.Y + 1)) == Tile.OneWay)
            return _perched % 2 == 0 ? Buttons.None : Buttons.Down | Buttons.Jump;
        float to = _goal >= 0 ? nav.Feet(_goal).X : sim.Map.PixelWidth / 2;
        return to < me.Motion.Pos.X == _perched % 80 < 40 ? Buttons.Left : Buttons.Right;
    }

    /// <summary>照這條路跳過去時，那裡的雲台還要幾個 tick 才聚起來；踩得到就是 0。</summary>
    private int Absent(MatchSim sim, in NavGraph.Edge edge)
    {
        (int x, int y) = (ArenaMap.ToTile(nav.Feet(edge.To).X), ArenaMap.ToTile(nav.Feet(edge.To).Y));
        int then = sim.Tick + edge.Ticks;
        return sim.Map.CloudAt(x, y) && Cloud.Gone(then, y) ? Cloud.Period - (int)Cloud.Phase(then, y) : 0;
    }

    private bool InDanger(MatchSim sim, Vec2 feet)
    {
        foreach (BombState b in sim.Bombs)
            if (b.Fuse <= _tuning.NoticeFuse && Harms(sim, b) && (b.Trick == Trick.Rocket ? InFlightPath(sim, b, feet)
                : sim.BlastReaches(b.Body.Pos, feet, sim.Config.Blast(b.Trick) + 8))) return true;
        return false;
    }

    /// <summary>沖天炮會飛過來撞到，或在終點炸到。</summary>
    private bool InFlightPath(MatchSim sim, BombState b, Vec2 feet)
    {
        Vec2 dir = b.Body.Vel * (1 / Tricks.RocketSpeed), to = feet - new Vec2(0, PlayerMotion.Height / 2) - b.Body.Pos;
        float reach = b.Fuse * Tricks.RocketSpeed * MatchConfig.Dt, along = to.X * dir.X + to.Y * dir.Y;
        if (b.OwnerId != playerId && along > -10 && along < reach && (to - dir * along).Length < 24) return true;
        return sim.BlastReaches(b.Body.Pos + dir * reach, feet, sim.Config.BlastRadius + 8);
    }

    private int SafestNear(MatchSim sim, int here)
    {
        Vec2 from = nav.Feet(here);
        // 已經選好的避難處只要還安全就別換，否則會原地左右來回
        if (_dodging && _goal >= 0 && _goal != here && nav.Feet(_goal).DistanceTo(from) <= 170 && !InDanger(sim, nav.Feet(_goal)) && !MeetsOwnBomb(sim, here, _goal)) return _goal;
        int best = -1;
        float bestCost = float.MaxValue;
        for (int n = 0; n < nav.Count; n++)
        {
            Vec2 feet = nav.Feet(n);
            if (!nav.CanStand(n) || feet.DistanceTo(from) > 170) continue;
            int cost = nav.CostTo(here, n);
            if (cost == int.MaxValue) continue;
            // 往下跳最快，但每次都往下躲，所有人最後會擠在地面
            float real = cost + MathF.Max(0, feet.Y - from.Y) * .2f;
            if (real >= bestCost || InDanger(sim, feet)) continue;
            if (DeadEnd(sim, n)) real += 60;
            if (real < bestCost && MeetsOwnBomb(sim, here, n)) real += 300;
            if (real < bestCost) { best = n; bestCost = real; }
        }
        return best;
    }

    /// <summary>躲別人的爆竹時常會跑過自己放的那顆：沿路走過去，它爆炸的那一刻會不會正好在範圍裡。
    /// 只看自己的；連別人的也算準的話，四人局會變得很難炸到人，只剩符師有利。</summary>
    private bool MeetsOwnBomb(MatchSim sim, int here, int goal)
    {
        foreach (BombState b in sim.Bombs)
        {
            if (b.OwnerId != playerId || b.Trick == Trick.Rocket || b.Fuse > _tuning.NoticeFuse) continue;
            int at = here;
            for (int t = 0; at != goal && nav.Next(at, goal) is { } step; at = step.To)
                if ((t += step.Ticks) > b.Fuse) break;
            if (sim.BlastReaches(b.Body.Pos, nav.Feet(at), sim.Config.Blast(b.Trick))) return true;
        }
        return false;
    }

    /// <summary>躲到那裡之後，不穿過爆炸範圍就出不來的小角落；下一顆爆竹丟進來就沒地方躲。</summary>
    private bool DeadEnd(MatchSim sim, int node)
    {
        const int roomy = 10;
        _region.Clear();
        _region.Add(node);
        for (int i = 0; i < _region.Count; i++)
            foreach (NavGraph.Edge e in nav.EdgesFrom(_region[i]))
            {
                if (_region.Contains(e.To) || InDanger(sim, nav.Feet(e.To))) continue;
                if (_region.Count >= roomy) return false;
                _region.Add(e.To);
            }
        return true;
    }

    private int ChooseGoal(MatchSim sim, PlayerState me, int here)
    {
        int best = -1, last = _goal;
        float bestScore = 0, average = 0;
        foreach (PlayerState p in sim.Players) average += p.Luck;
        average /= sim.Players.Count;
        // 越有錢越想待在高處
        float climb = 4 * _trait.Climb * MathF.Min(me.Luck / MathF.Max(1, average), 2);
        void Consider(int node, float value)
        {
            if (node < 0) return;
            int cost = nav.CostTo(here, node);
            if (cost == int.MaxValue) return;
            if (nav.Next(here, node) is { } step && InDanger(sim, nav.Feet(step.To))) value *= .05f;
            if (node == last) value *= 1.3f;
            value *= 1 + climb * (1 - nav.Feet(node).Y / sim.Map.PixelHeight);
            float score = value / (cost + 25) * _rng.Range(.8f, 1.2f);
            if (score > bestScore) { best = node; bestScore = score; }
        }
        // 人越多越容易被波及，同樣的目標會挑人少的
        float Crowded(Vec2 at) => 1 + .4f * _trait.Crowd * Others(sim, at, 70);
        GatherPiles(sim);
        foreach ((Vec2 at, int value) in _piles) Consider(nav.NodeBelow(at), (6 + value * 4) * _trait.Greed / Crowded(at));
        if (me.Trick == Trick.None) foreach (BagState b in sim.Bags) Consider(nav.NodeBelow(b.Body.Pos), 40 * _trait.Bags / Crowded(b.Body.Pos));
        bool rich = sim.Bowl?.HolderId == playerId;
        if (sim.Bowl is { HolderId: < 0 } bowl && puppet == null) Consider(nav.NodeBelow(bowl.Body.Pos), 120);
        // 算命師看得到別人還不知道的位置，值得提早去占
        if (sim.NaturalSeenBy(playerId) is { } soon) Consider(nav.NodeBelow(soon), me.Profession == Profession.FortuneTeller ? 60 : 30);
        if (_attackPause == 0 && _bored == 0 && me.ActiveBombs < sim.BombLimit(me))
        {
            // 凡人爆竹多、僵直短，最敢追人
            // 抱著聚寶盆時不必去找人打，別人才要來搶
            float chase = (rich ? .4f : 1) * _trait.Chase * sim.Config.DropPercent / 100f * (me.Profession == Profession.Commoner ? 4 : 1);
            foreach (PlayerState p in _bodies)
                if (!Friendly(me, p) && p.CanBeHit)
                    Consider(nav.NodeBelow(p.Motion.Pos with { Y = p.Motion.Pos.Y - 1 }), (p.Luck * chase + (sim.Bowl?.HolderId == p.Id ? 70 : 0)) * (p.Motion.Slow > 20 ? 2 : 1) / (Crowded(p.Motion.Pos) - .4f * _trait.Crowd));
        }

        int pressure = Others(sim, me.Motion.Pos, 110, true);
        if (pressure >= 2 && me.Luck > average || rich && pressure >= 1)
        {
            // 氣運高於平均又被圍住：找高處沒人的地方躲，逼別人追上來
            int refuge = -1;
            float before = bestScore;
            for (int i = 0; i < 8; i++)
            {
                int n = _rng.Range(0, nav.Count - 1);
                Vec2 feet = nav.Feet(n);
                if (!nav.CanStand(n) || feet.Y > me.Motion.Pos.Y - 60 || Others(sim, feet, 110, true) > 0) continue;
                Consider(n, me.Luck * sim.Config.DropPercent / 100f * pressure);
                if (bestScore > before) (refuge, before) = (best, bestScore);
            }
            if (refuge >= 0) _retreat = _rng.Range(150, 300);
        }
        return best >= 0 ? best : Somewhere();
    }

    /// <summary>隨便一個站得住的地方。大鼓一踩就彈走，選它當目的地會在旁邊來回跳個不停。</summary>
    private int Somewhere()
    {
        int n = _rng.Range(0, nav.Count - 1);
        for (int i = 0; i < 8 && !nav.CanStand(n); i++) n = _rng.Range(0, nav.Count - 1);
        return n;
    }

    /// <summary>把散落的氣運併成堆，否則十顆小的只會被當成十個不值得去的目標。</summary>
    private void GatherPiles(MatchSim sim)
    {
        _piles.Clear();
        foreach (LuckOrb o in sim.Orbs)
        {
            int i = 0;
            while (i < _piles.Count && _piles[i].At.DistanceTo(o.Body.Pos) > 40) i++;
            if (i == _piles.Count) _piles.Add((o.Body.Pos, o.Value));
            else _piles[i] = (_piles[i].At, _piles[i].Value + o.Value);
        }
    }

    /// <summary>這個 tick 看得到的人，見 <see cref="LookAround"/>。</summary>
    private readonly List<PlayerState> _bodies = [];

    /// <summary>看得到的所有人，連同分身：電腦和真人一樣分不出對手的真假，一視同仁。自己與隊友的分身不算。</summary>
    private void LookAround(MatchSim sim)
    {
        _bodies.Clear();
        PlayerState eyes = puppet ?? sim.Players[playerId];
        foreach (PlayerState p in sim.Players)
            if (Night.Sees(sim, eyes, p, p.Motion.Pos)) _bodies.Add(p);
        foreach (DecoyState d in sim.Decoys)
            if (d.OwnerId != playerId && !Teams.Allied(d.Body, sim.Players[playerId]) && Night.Sees(sim, eyes, d.Body, d.Body.Motion.Pos)) _bodies.Add(d.Body);
    }

    /// <summary>自己（或自己的本尊）與隊友，不必炸。</summary>
    private static bool Friendly(PlayerState me, PlayerState p) => p.Id == me.Id || Teams.Allied(me, p);

    /// <summary>會炸到自己的爆竹：隊友的不會。</summary>
    private bool Harms(MatchSim sim, BombState b) => !Teams.Allied(sim.Players[b.OwnerId], sim.Players[playerId]);

    /// <param name="foes">只算會威脅自己的人，不算隊友。</param>
    private int Others(MatchSim sim, Vec2 at, float radius, bool foes = false)
    {
        int count = 0;
        foreach (PlayerState p in _bodies)
            if (p.Id != playerId && !(foes && Teams.Allied(p, sim.Players[playerId])) && p.Motion.Pos.DistanceTo(at) < radius) count++;
        return count;
    }
}
