namespace Luckfall.Shared;

/// <summary>
/// 自己放的爆竹先畫出來，等伺服器確認。只影響顯示，規則一律以伺服器為準。
/// 一顆爆竹從按下到爆炸都用同一個（負數）編號，畫面層因此不必知道有「交接」這回事，音效也只會響一次。
/// </summary>
internal sealed class BombPrediction
{
    /// <summary>這麼多 tick 都等不到伺服器的答覆就先收掉。</summary>
    private const int PatienceTicks = 45;
    /// <summary>預測與伺服器穿過密道的時間最多差這麼多 tick，再久就是走了不同側。</summary>
    private const int CrossingSlack = 4;
    /// <summary>除了對局長度，規則只隨玩法改變。</summary>
    private MatchConfig _rules = new();

    private sealed class Entry
    {
        public required int Id;
        public required uint Seq;
        /// <summary>第 n 格是放下後第 n 個 tick 的位置，與伺服器同一套物理。</summary>
        public required Vec2[] Path;
        public required Trick Trick;
        /// <summary>放下後幾個 tick 爆炸。</summary>
        public int Fuse => Path.Length - 1;
        /// <summary>伺服器在哪個 tick 放下；確認前是估計值。</summary>
        public int Placed;
        /// <summary>伺服器上的編號與第一次出現在快照的 tick；確認前為 null。</summary>
        public int? RealId;
        public int FirstSeen;
        /// <summary>畫面上的這顆已經過了幾個 tick。</summary>
        public double Age;
        public int Waited;
        /// <summary>目前套用與應該套用的位置修正。</summary>
        public Vec2 Offset, Target;

        public Vec2 At(double age)
        {
            age = Math.Clamp(age, 0, Path.Length - 1);
            int i = Math.Min((int)age, Path.Length - 2);
            // 穿過密道的那一步直接到對面
            return Crosses(i) ? Path[i] : Path[i] + (Path[i + 1] - Path[i]) * (float)(age - i);
        }

        private bool Crosses(int i) => Path[i].DistanceTo(Path[i + 1]) > ArenaMap.Teleport;

        /// <summary>伺服器在 age 那一刻的位置。</summary>
        public void Correct(double age, Vec2 real)
        {
            Vec2 gap = real - At(age);
            if (gap.Length <= ArenaMap.Teleport) { Target = gap; return; }
            // 兩邊穿過密道的時間差幾個 tick，等都到了同一側再比
            int now = (int)Math.Clamp(age, 0, Path.Length - 1);
            for (int i = Math.Max(0, now - CrossingSlack); i < Math.Min(Path.Length - 1, now + CrossingSlack); i++) if (Crosses(i)) return;
            // 真的走了不同側：之後的軌跡作廢，改跟著伺服器的位置
            Array.Fill(Path, real, now, Path.Length - now);
            Offset = Target = Vec2.Zero;
        }
    }

    private readonly List<Entry> _entries = [];
    /// <summary>伺服器上出現過的自己的爆竹。</summary>
    private readonly HashSet<int> _seen = [];
    private int _nextId, _lastPlaced, _lastTick;
    /// <summary>早按的還留幾格，同 <see cref="PlayerState.BombBuffer"/>。</summary>
    private int _early;
    private Buttons _pressed;
    private double _playhead;
    private ArenaMap _map = Maps.All[0];
    private int _localId;

    /// <summary>先畫出來的次數，以及其中被伺服器拒絕的次數，供診斷。</summary>
    public int Shown { get; private set; }
    public int Refused { get; private set; }

    public void Reset(ArenaMap map, int localId, Twist twist)
    {
        (_map, _localId, _rules) = (map, localId, twist.Apply(new()));
        _entries.Clear();
        _seen.Clear();
        (_nextId, _lastPlaced, _lastTick, _early, _playhead, Shown, Refused) = (-1, int.MinValue / 2, 0, 0, 0, 0, 0);
    }

    /// <summary>伺服器每 tick 套用一格輸入，由此推算這一格會在哪個 tick 生效。</summary>
    public static int Expected(SnapshotPacket newest, uint seq) => newest.State.Tick + (int)(seq - newest.AckSeq);

    /// <summary>每送出一格輸入呼叫一次。條件與 MatchSim 相同，只是以生效那個 tick 的狀況估計。</summary>
    /// <param name="stunned">套用這一格之前是否僵直。</param>
    /// <param name="own">套用這一格輸入之後的移動狀態。</param>
    /// <param name="slide">自己的角色畫面上偏離預測位置多少，爆竹才會從看到的腳邊出現。</param>
    public void Step(uint seq, Buttons input, bool pressed, bool stunned, in MotionState own, Vec2 slide, SnapshotPacket newest)
    {
        _early = pressed ? _rules.BombBufferTicks + 1 : Math.Max(0, _early - 1);
        if (pressed) _pressed = input;
        if (_early == 0 || stunned) return;
        int at = Expected(newest, seq);
        int waiting = 0, last = _lastPlaced;
        Trick trick = newest.State.Players[_localId].Trick;
        foreach (Entry e in _entries.Where(e => e.RealId == null)) { waiting++; if (e.Trick != Trick.None) trick = Trick.None; last = Math.Max(last, Expected(newest, e.Seq)); }
        int active = waiting + newest.State.Bombs.Count(b => b.OwnerId == _localId && newest.State.Tick + b.Fuse >= at);
        if (at - last < _rules.BombCooldownTicks || active >= MatchSim.BombLimit(_rules, own.Profession)) return;
        _early = 0;

        foreach ((Body start, int fuse) in Tricks.Launch(trick, own, _pressed, _map, _rules))
        {
            Body body = start;
            var path = new Vec2[fuse + 1];
            path[0] = body.Pos;
            for (int i = 1; i < path.Length; i++) { Tricks.Step(trick, ref body, _map, at + i - 1); path[i] = body.Pos; }
            _entries.Add(new() { Id = _nextId--, Seq = seq, Path = path, Trick = trick, Placed = at, Offset = slide });
            Shown++;
        }
    }

    /// <summary>
    /// 收到更新的快照：認出自己的新爆竹；輸入已生效卻沒有爆竹，就是被拒絕了。
    /// 伺服器可能還留著這一下（見 <see cref="MatchConfig.BombBufferTicks"/>），所以過了那段時間才收，除非已被炸暈。
    /// </summary>
    public void Confirm(SnapshotPacket packet)
    {
        MatchSnapshot s = packet.State;
        foreach (BombView b in s.Bombs)
        {
            if (b.OwnerId != _localId) continue;
            Entry? entry = _entries.Find(e => e.RealId == b.Id);
            if (_seen.Add(b.Id))
            {
                // 引信可能已被連鎖或符咒縮短，但一定晚於上一份還沒有它的快照
                int fuse = _entries.Find(e => e.RealId == null && e.Trick == b.Trick)?.Fuse ?? _rules.BombFuseTicks;
                _lastPlaced = Math.Clamp(s.Tick - (fuse - 1 - b.Fuse), Math.Min(_lastTick + 1, s.Tick), s.Tick);
                entry = _entries.Where(e => e.RealId == null && e.Trick == b.Trick && e.Seq <= packet.AckSeq).MinBy(e => Math.Abs(e.Placed - _lastPlaced));
                if (entry != null) (entry.RealId, entry.Placed, entry.FirstSeen) = (b.Id, _lastPlaced, s.Tick);
            }
            if (entry != null) entry.Correct(s.Tick - entry.Placed + 1, b.Pos);
        }
        uint grace = packet.Own.Stun > _rules.BombBufferTicks ? 0 : (uint)_rules.BombBufferTicks;
        Refused += _entries.RemoveAll(e => e.RealId == null && (e.Seq + grace <= packet.AckSeq || s.Phase != MatchPhase.Playing));
        foreach (Entry e in _entries) if (e.RealId == null) e.Placed = Math.Max(s.Tick + 1, Expected(packet, e.Seq));
        _lastTick = s.Tick;
    }

    /// <summary>
    /// 把先畫的爆竹放進這一格畫面。它比播放中的世界早出現，所以走得稍慢，剛好在爆炸那一刻追平：
    /// 中途不會跳動，引信歸零也和看到的爆炸同時。
    /// </summary>
    public void Apply(MatchSnapshot shown, double playhead)
    {
        bool moving = playhead > _playhead;
        _playhead = playhead;
        if (_entries.Count == 0) return;
        List<BombView> bombs = [.. shown.Bombs];
        for (int i = 0; i < _entries.Count; i++)
        {
            Entry e = _entries[i];
            int at = e.RealId is { } id ? bombs.FindIndex(b => b.Id == id) : -1;
            bool refused = e.RealId == null && ++e.Waited > PatienceTicks;
            if (refused) Refused++;
            if (refused || e.RealId != null && at < 0 && shown.Tick >= e.FirstSeen) { _entries.RemoveAt(i--); continue; }

            double realAge = playhead - e.Placed + 1;
            double left = Math.Max(0, at >= 0 ? bombs[at].Fuse - (playhead - shown.Tick) : e.Fuse - realAge);
            double end = at >= 0 ? realAge + left : e.Fuse;
            // 斷訊時整個世界停住，已確認的也跟著停
            if (moving || e.RealId == null) e.Age = end - (end - e.Age) * left / (left + 1);
            e.Offset += (e.Target - e.Offset) * .25f;
            var view = new BombView(e.Id, _localId, e.At(e.Age) + e.Offset, Math.Max(1, (int)Math.Round(end - e.Age)), e.Trick);
            if (at >= 0) bombs[at] = view; else bombs.Add(view);
        }
        shown.Bombs = [.. bombs];
    }
}
