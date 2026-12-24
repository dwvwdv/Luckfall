using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>把相鄰兩份快照內插成畫面。只負責畫，不含任何規則。</summary>
public partial class MatchView : Node2D
{
    private const float Zoom = 2f;
    // 右側多留一段，走到場地右緣時才不會被排行榜蓋住
    private const int BoardMargin = 125;
    /// <summary>滿 8 人時氣運榜在世界座標占的高度，含指標半徑。</summary>
    private const int BoardHeight = 190;
    private readonly List<Fx> _fx = [];
    private readonly Dictionary<int, Vector2> _bombPrev = [], _orbPrev = [];
    private ArenaMap _map = null!;
    private MatchSnapshot _prev = null!, _now = null!;
    private int _localId;
    private float _alpha, _shake, _time, _hurt;
    private Camera2D _camera = null!;
    private Backdrop _backdrop = null!;
    private Font _font = null!;
    private Audio? _audio;

    private sealed class Fx
    {
        public required Vector2 Pos, Vel;
        public required float Life;
        public required Color Color;
        public float Age, Radius;
        public string? Text;
        public bool Ring, Paper, Smoke;
    }

    public void Setup(ArenaMap map, MatchSnapshot first, int localId, Audio? audio)
    {
        _audio = audio;
        _map = map;
        _prev = _now = first;
        _localId = localId;
        _font = ThemeDB.GetProjectTheme()?.DefaultFont ?? ThemeDB.FallbackFont;
        _backdrop = new(map) { ZIndex = -20 };
        AddChild(_backdrop);
        AddChild(new ArenaView(map) { ZIndex = -10 });
        AddChild(new WindView(map) { ZIndex = -9 });
        _camera = new Camera2D
        {
            Zoom = Vector2.One * Zoom, LimitLeft = 0, LimitTop = 0,
            LimitRight = (int)map.PixelWidth + BoardMargin, LimitBottom = (int)map.PixelHeight,
        };
        AddChild(_camera);
        _camera.Position = V(first.Players[localId].Pos);
        _camera.MakeCurrent();
    }

    public void Advance(MatchSnapshot next, IReadOnlyList<GameEvent> events)
    {
        _bombPrev.Clear();
        foreach (BombView b in _now.Bombs) _bombPrev[b.Id] = V(b.Pos);
        _orbPrev.Clear();
        foreach (OrbView o in _now.Orbs) _orbPrev[o.Id] = V(o.Pos);
        _prev = _now;
        _now = next;
        foreach (GameEvent e in events) Spawn(e);
        for (int i = 0; i < next.Players.Length; i++)
        {
            if (Bounced(i))
            {
                _fx.Add(new() { Pos = V(next.Players[i].Pos), Vel = default, Life = .25f, Color = Palette.Gold, Ring = true, Radius = 22 });
                for (int k = 0; k < 6; k++) Burst(V(next.Players[i].Pos), Palette.Gold, 110, 1.5f);
            }
            // 落地揚塵
            if (_prev.Players[i].OnGround || !next.Players[i].OnGround || _prev.Players[i].Vel.Y < 150) continue;
            for (int k = 0; k < 5; k++) Burst(V(next.Players[i].Pos), new Color(Palette.PaperShade, .8f), 45, 1.5f);
        }
        if (_audio != null) PlaySounds(events, _audio);
    }

    private void PlaySounds(IReadOnlyList<GameEvent> events, Audio audio)
    {
        Vector2 ear = V(_now.Players[_localId].Pos);
        foreach (GameEvent e in events)
        {
            Vector2 at = V(e.Pos) - ear;
            switch (e.Kind)
            {
                case EventKind.MatchStarted: audio.Play(Audio.Sound.Start); break;
                case EventKind.MatchEnded: audio.Play(Audio.Sound.Finish); break;
                case EventKind.Exploded: audio.Play(Audio.Sound.Explode, at); break;
                case EventKind.PlayerHit when e.PlayerId == _localId || e.OtherId == _localId: audio.Play(Audio.Sound.Hit, at); break;
                case EventKind.LuckPicked when e.PlayerId == _localId: audio.PlayCoin(_time); break;
                case EventKind.NaturalSpawned: audio.Play(Audio.Sound.Natural); break;
                case EventKind.Warded: audio.Play(Audio.Sound.Ward, at); break;
                case EventKind.SkillUsed: audio.Play(Audio.Sound.SkillTalisman + e.Amount, at); break;
            }
        }
        // 沒有對應事件的動作，從前後兩份快照的差異判斷
        foreach (BombView b in _now.Bombs)
            if (!_bombPrev.ContainsKey(b.Id)) audio.Play(Audio.Sound.Place, V(b.Pos) - ear);
        for (int i = 0; i < _now.Players.Length; i++)
            if (Bounced(i)) audio.Play(Audio.Sound.Drum, V(_now.Players[i].Pos) - ear);
        PlayerView was = _prev.Players[_localId], me = _now.Players[_localId];
        if (was.OnGround && !me.OnGround && me.Vel.Y < -150 && !me.Stunned && !Bounced(_localId)) audio.Play(Audio.Sound.Jump);
        if (_now.Phase == MatchPhase.Countdown ? Second(_now.CountdownLeft) != Second(_prev.CountdownLeft)
            : _now.Phase == MatchPhase.Playing && Second(_now.TicksLeft) <= 10 && Second(_now.TicksLeft) != Second(_prev.TicksLeft))
            audio.Play(Audio.Sound.Tick);
    }

    /// <summary>踩到大鼓的那一刻：只有鼓能讓上升速度遠超過跳躍。</summary>
    private bool Bounced(int id)
    {
        const float Fast = -(PlayerMotion.DrumSpeed + PlayerMotion.JumpSpeed) / 2;
        return _now.Players[id].Vel.Y < Fast && _prev.Players[id].Vel.Y >= Fast;
    }

    private static int Second(int ticks) => (ticks + MatchConfig.TickRate - 1) / MatchConfig.TickRate;

    public void Render(float alpha, float delta)
    {
        _alpha = alpha;
        _time += delta;
        _shake = Mathf.Max(0, _shake - delta * 24);
        _hurt = Mathf.Max(0, _hurt - delta * 2.2f);
        for (int i = _fx.Count - 1; i >= 0; i--)
        {
            Fx f = _fx[i];
            f.Age += delta;
            f.Pos += f.Vel * delta;
            if (f.Smoke) f.Vel *= Mathf.Exp(-3 * delta);
            // 紙屑先被炸開，再慢慢飄落
            else if (f.Paper) f.Vel = f.Vel.Lerp(new(Mathf.Sin(f.Age * 7 + f.Radius * 9) * 22, 48), 1 - Mathf.Exp(-3.5f * delta));
            else if (f.Text == null && !f.Ring) f.Vel += new Vector2(0, 260) * delta;
            if (f.Age >= f.Life) _fx.RemoveAt(i);
        }
        Vector2 target = PlayerPos(_localId) + new Vector2(0, -30);
        _camera.Position = _camera.Position.Lerp(target, 1 - Mathf.Exp(-9 * delta));
        _camera.Offset = new Vector2(GD.Randf() - .5f, GD.Randf() - .5f) * _shake;
        _backdrop.Follow(_camera.GetScreenCenterPosition(), GetViewportRect().Size / Zoom);
        QueueRedraw();
    }

    private void Spawn(GameEvent e)
    {
        Vector2 at = V(e.Pos);
        switch (e.Kind)
        {
            case EventKind.Exploded:
                _fx.Add(new() { Pos = at, Vel = default, Life = .32f, Color = Palette.Cinnabar, Ring = true, Radius = 50 });
                for (int i = 0; i < 6; i++)
                    _fx.Add(new()
                    {
                        Pos = at, Vel = Vector2.FromAngle(GD.Randf() * Mathf.Tau) * (30 + GD.Randf() * 60) + new Vector2(0, -18),
                        Life = .5f + GD.Randf() * .4f, Color = new(Palette.InkSoft, .45f), Radius = 5 + GD.Randf() * 4, Smoke = true,
                    });
                for (int i = 0; i < 14; i++) Burst(at, Palette.Gold, 240, GD.Randf() * 1.5f + 1);
                for (int i = 0; i < 18; i++)
                    _fx.Add(new()
                    {
                        Pos = at, Vel = Vector2.FromAngle(GD.Randf() * Mathf.Tau) * (80 + GD.Randf() * 220),
                        Life = .8f + GD.Randf() * .9f, Color = GD.Randf() < .8f ? Palette.Cinnabar : Palette.Gold, Radius = 1 + GD.Randf(), Paper = true,
                    });
                if (at.DistanceTo(PlayerPos(_localId)) < 260) _shake = 7;
                break;
            case EventKind.PlayerHit:
                if (e.PlayerId == _localId) _hurt = 1;
                _fx.Add(new() { Pos = at + new Vector2(0, -20), Vel = new(0, -26), Life = 1.1f, Color = Palette.Cinnabar, Text = $"-{e.Amount}" });
                break;
            case EventKind.LuckPicked:
                Burst(at, Palette.Gold, 70, 1.5f);
                if (e.PlayerId == _localId)
                    _fx.Add(new() { Pos = at + new Vector2(0, -16), Vel = new(0, -34), Life = .6f, Color = new("a86a00"), Text = $"+{e.Amount}" });
                break;
            case EventKind.SkillUsed:
                Profession job = (Profession)e.Amount;
                Color hue = job == Profession.TalismanAdept ? Palette.Cinnabar : Palette.Jade;
                if (job != Profession.Commoner) _fx.Add(new() { Pos = at, Vel = default, Life = .35f, Color = hue, Ring = true, Radius = 26 });
                // 只標自己的招式名，八個人同時出招才不會滿畫面是字
                if (e.PlayerId == _localId) _fx.Add(new() { Pos = at + new Vector2(-24, -34), Vel = new(0, -22), Life = .7f, Color = hue, Text = job.Info().Skill });
                break;
            case EventKind.Warded:
                for (int i = 0; i < 16; i++) Burst(at, Palette.Jade, 160, 2);
                _fx.Add(new() { Pos = at + new Vector2(-24, -20), Vel = new(0, -26), Life = 1, Color = Palette.Jade, Text = "化解" });
                break;
            case EventKind.NaturalSpawned:
                _fx.Add(new() { Pos = at, Vel = default, Life = .5f, Color = Palette.Gold, Ring = true, Radius = 40 });
                break;
        }
    }

    private void Burst(Vector2 at, Color color, float speed, float radius) => _fx.Add(new()
    {
        Pos = at, Vel = Vector2.FromAngle(GD.Randf() * Mathf.Tau) * speed * (.3f + GD.Randf() * .7f),
        Life = .25f + GD.Randf() * .35f, Color = color, Radius = radius,
    });

    private Vector2 PlayerPos(int id) => V(_prev.Players[id].Pos).Lerp(V(_now.Players[id].Pos), _alpha);

    public override void _Draw()
    {
        if (_now.PendingNatural is { } soon)
        {
            float pulse = .5f + .5f * Mathf.Sin(_time * 9);
            DrawArc(V(soon), 14 + pulse * 8, 0, Mathf.Tau, 32, new Color(Palette.Gold, .9f), 2);
            DrawCircle(V(soon), 3 + pulse * 2, new Color(Palette.Gold, .6f));
        }
        foreach (ZoneView z in _now.Zones) DrawZone(z);
        foreach (OrbView o in _now.Orbs)
        {
            if (o.Life < 90 && o.Life % 8 < 3) continue;
            Vector2 at = V(o.Pos);
            if (_orbPrev.TryGetValue(o.Id, out Vector2 p)) at = p.Lerp(at, _alpha);
            Art.DrawItem(this, o.Value >= 5 ? Art.Item.Ingot : Art.Item.Coin, at + new Vector2(0, -4));
        }
        foreach (BombView b in _now.Bombs) DrawBomb(b);
        List<RankEntry> ranking = _now.Ranking();
        // 並列第一時不標榜首
        int leader = ranking.Count > 1 && ranking[1].Rank == 1 ? -1 : ranking[0].PlayerId;
        foreach (PlayerView p in _now.Players) if (p.Id != _localId) DrawPlayer(p, p.Id == leader);
        DrawPlayer(_now.Players[_localId], _localId == leader);
        foreach (Fx f in _fx) DrawFx(f);
        DrawPointers(leader);
        if (_hurt <= 0) return;
        // 自己被炸時畫面邊緣閃紅
        Vector2 view = GetViewportRect().Size / Zoom;
        var frame = new Rect2(_camera.GetScreenCenterPosition() - view / 2, view);
        for (int i = 0; i < 6; i++) DrawRect(frame.Grow(-i * 4 - 2), new Color(Palette.Cinnabar, _hurt * (.5f - i * .08f)), false, 4);
    }

    private void DrawZone(ZoneView z)
    {
        const float radius = Professions.ZoneRadius;
        Vector2 at = V(z.Pos);
        // 最後一秒淡出，提醒陣法將散
        float fade = Mathf.Clamp(z.TicksLeft / (float)MatchConfig.TickRate, 0, 1);
        Color line = new(Palette.Players[z.OwnerId], .75f * fade);
        DrawCircle(at, radius, new Color(Palette.Jade, .14f * fade));
        DrawArc(at, radius, 0, Mathf.Tau, 64, line, 2);
        DrawArc(at, radius * .42f, 0, Mathf.Tau, 40, line, 1);
        for (int i = 0; i < 8; i++)
        {
            // 八卦的八個方位，緩慢旋轉
            Vector2 dir = Vector2.FromAngle(_time * .6f + i * Mathf.Tau / 8), side = dir.Orthogonal() * 9;
            for (int k = 0; k < 3; k++)
            {
                Vector2 mid = at + dir * (radius * .62f + k * 6);
                DrawLine(mid - side, mid + side, line, 2);
            }
        }
    }

    private void DrawBomb(BombView b)
    {
        Vector2 at = V(b.Pos);
        if (_bombPrev.TryGetValue(b.Id, out Vector2 p)) at = p.Lerp(at, _alpha);
        // 引信越短，範圍圈越明顯
        float urgency = 1 - Mathf.Clamp(b.Fuse / 48f, 0, 1);
        DrawArc(at, 50, 0, Mathf.Tau, 48, new Color(Palette.Cinnabar, .15f + urgency * .45f), 1);
        bool flash = b.Fuse < 15 && b.Fuse % 4 < 2;
        Art.DrawItem(this, Art.Item.Firecracker, at + new Vector2(0, -3), flash ? new Color(3, 3, 3) : null);
        DrawCircle(at + new Vector2(2, -11), 1 + GD.Randf() * 1.5f, Palette.Gold);
    }

    private void DrawPlayer(PlayerView p, bool leader)
    {
        Vector2 feet = PlayerPos(p.Id);
        Color color = Palette.Players[p.Id];
        if (p.Protected && (int)(_time * 16) % 2 == 0) color.A = .35f;
        // 腳下色圈對應氣運榜顏色，同造型的玩家也分得出來
        DrawSetTransform(feet, 0, new Vector2(1, .35f));
        DrawArc(Vector2.Zero, 10, 0, Mathf.Tau, 24, color, 3);
        DrawSetTransform(Vector2.Zero);
        Art.DrawPlayer(this, p, feet, _time, new Color(1, 1, 1, color.A));

        if (p.Warded)
        {
            Vector2 body = feet + new Vector2(0, -12);
            DrawCircle(body, 19, new Color(Palette.Jade, .22f));
            DrawArc(body, 19, _time * 7, _time * 7 + Mathf.Tau * .8f, 28, Palette.Jade, 2);
        }

        string label = p.Name;
        Vector2 size = _font.GetStringSize(label, HorizontalAlignment.Left, -1, 12);
        Vector2 at = new(Mathf.Round(feet.X - size.X / 2), Mathf.Round(feet.Y - 34));
        DrawStringOutline(_font, at, label, HorizontalAlignment.Left, -1, 12, 4, Palette.Paper);
        DrawString(_font, at, label, HorizontalAlignment.Left, -1, 12, p.Id == _localId ? Palette.Cinnabar : Palette.Ink);
        if (leader)
        {
            // 榜首標記：告訴所有人現在炸誰最值得
            Vector2 c = feet + new Vector2(0, -50 + Mathf.Sin(_time * 4) * 2);
            DrawCrown(c);
        }
        if (p.Stunned)
            for (int i = 0; i < 3; i++)
            {
                // 僵直時頭上轉星星，讓人看得出現在炸不到也動不了
                float turn = _time * 6 + i * Mathf.Tau / 3;
                Vector2 star = (feet + new Vector2(Mathf.Cos(turn) * 11, -28 + Mathf.Sin(turn) * 3)).Round();
                DrawRect(new Rect2(star - new Vector2(2, .5f), new(4, 1)), Palette.Gold);
                DrawRect(new Rect2(star - new Vector2(.5f, 2), new(1, 4)), Palette.Gold);
            }
    }

    private void DrawCrown(Vector2 c)
    {
        Vector2[] crown = [c + new Vector2(-8, 4), c + new Vector2(-8, -4), c + new Vector2(-4, 0), c + new Vector2(0, -6), c + new Vector2(4, 0), c + new Vector2(8, -4), c + new Vector2(8, 4)];
        DrawColoredPolygon(crown, Palette.Gold);
        DrawPolyline([.. crown, crown[0]], Palette.Ink, 1);
    }

    /// <summary>畫面外的榜首與自然氣運，在畫面邊緣指出方向。只用快照裡本來就有的資訊。</summary>
    private void DrawPointers(int leader)
    {
        if (_now.Phase != MatchPhase.Playing) return;
        Vector2 size = GetViewportRect().Size / Zoom;
        var view = new Rect2(_camera.GetScreenCenterPosition() - size / 2, size);
        if (leader >= 0 && leader != _localId) Point(view, PlayerPos(leader) + new Vector2(0, -12), at => DrawCrown(at + new Vector2(0, 1)));
        Vector2 me = PlayerPos(_localId);
        Vector2[] natural = _now.PendingNatural is { } soon ? [V(soon)] : [.. _now.Orbs.Where(o => o.Natural).Select(o => V(o.Pos))];
        if (natural.Length > 0 && !natural.Any(view.HasPoint))
            Point(view, natural.MinBy(at => at.DistanceSquaredTo(me)), at => Art.DrawItem(this, Art.Item.Ingot, at));
    }

    private void Point(Rect2 view, Vector2 target, Action<Vector2> icon)
    {
        if (view.HasPoint(target)) return;
        // 讓開上方的時鐘、右側的氣運榜與下方的操作說明
        float y = Mathf.Clamp(target.Y, view.Position.Y + 68, view.End.Y - 40);
        float right = y < view.Position.Y + BoardHeight ? BoardMargin + 26 : 26;
        Vector2 at = new Vector2(Mathf.Clamp(target.X, view.Position.X + 26, view.End.X - right), y).Round(), dir = (target - at).Normalized(), side = dir.Orthogonal() * 6;
        DrawCircle(at, 14, new Color(Palette.Paper, .9f));
        DrawArc(at, 14, 0, Mathf.Tau, 28, Palette.Ink, 2);
        Vector2[] tip = [at + dir * 25, at + dir * 15 + side, at + dir * 15 - side];
        DrawColoredPolygon(tip, Palette.Cinnabar);
        DrawPolyline([.. tip, tip[0]], Palette.Ink, 1);
        icon(at);
    }

    private void DrawFx(Fx f)
    {
        float t = f.Age / f.Life;
        var color = new Color(f.Color, 1 - t);
        if (f.Text != null)
        {
            DrawStringOutline(_font, f.Pos, f.Text, HorizontalAlignment.Left, -1, 24, 6, new Color(Palette.Paper, 1 - t));
            DrawString(_font, f.Pos, f.Text, HorizontalAlignment.Left, -1, 24, color);
        }
        else if (f.Ring)
        {
            float r = f.Radius * Mathf.Ease(t, .3f);
            DrawCircle(f.Pos, r, new Color(f.Color, .35f * (1 - t)));
            if (t < .35f) DrawCircle(f.Pos, r * .6f, new Color(1, .95f, .75f, 1 - t / .35f));
            DrawArc(f.Pos, r, 0, Mathf.Tau, 40, color, 3);
        }
        else if (f.Smoke) DrawCircle(f.Pos, f.Radius * (1 + t), new Color(f.Color, f.Color.A * (1 - t)));
        else if (f.Paper)
        {
            // 翻面時變窄，看起來是薄紙
            var size = new Vector2(f.Radius * 2.4f * Mathf.Abs(Mathf.Cos(f.Age * 9 + f.Radius * 5)) + .6f, f.Radius * 1.8f);
            DrawRect(new Rect2(f.Pos - size / 2, size), new Color(f.Color, Mathf.Min(1, (1 - t) * 3)));
        }
        else DrawCircle(f.Pos, f.Radius, color);
    }

    private static Vector2 V(Vec2 v) => new(v.X, v.Y);
}

