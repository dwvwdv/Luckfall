using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>把相鄰兩份快照內插成畫面。只負責畫，不含任何規則。</summary>
public partial class MatchView : Node2D
{
    private const float Zoom = 2f;
    // 右側多留一段，走到場地右緣時才不會被排行榜蓋住
    private const int BoardMargin = 125;
    private readonly List<Fx> _fx = [];
    private readonly Dictionary<int, Vector2> _bombPrev = [], _orbPrev = [];
    private ArenaMap _map = null!;
    private MatchSnapshot _prev = null!, _now = null!;
    private int _localId;
    private float _alpha, _shake, _time;
    private Camera2D _camera = null!;
    private Font _font = null!;

    private sealed class Fx
    {
        public required Vector2 Pos, Vel;
        public required float Life;
        public required Color Color;
        public float Age, Radius;
        public string? Text;
        public bool Ring;
    }

    public void Setup(ArenaMap map, MatchSnapshot first, int localId)
    {
        _map = map;
        _prev = _now = first;
        _localId = localId;
        _font = ThemeDB.GetProjectTheme()?.DefaultFont ?? ThemeDB.FallbackFont;
        AddChild(new ArenaView(map) { ZIndex = -10 });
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
    }

    public void Render(float alpha, float delta)
    {
        _alpha = alpha;
        _time += delta;
        _shake = Mathf.Max(0, _shake - delta * 24);
        for (int i = _fx.Count - 1; i >= 0; i--)
        {
            Fx f = _fx[i];
            f.Age += delta;
            f.Pos += f.Vel * delta;
            if (f.Text == null && !f.Ring) f.Vel += new Vector2(0, 260) * delta;
            if (f.Age >= f.Life) _fx.RemoveAt(i);
        }
        Vector2 target = PlayerPos(_localId) + new Vector2(0, -30);
        _camera.Position = _camera.Position.Lerp(target, 1 - Mathf.Exp(-9 * delta));
        _camera.Offset = new Vector2(GD.Randf() - .5f, GD.Randf() - .5f) * _shake;
        QueueRedraw();
    }

    private void Spawn(GameEvent e)
    {
        Vector2 at = V(e.Pos);
        switch (e.Kind)
        {
            case EventKind.Exploded:
                _fx.Add(new() { Pos = at, Vel = default, Life = .32f, Color = Palette.Cinnabar, Ring = true, Radius = 50 });
                for (int i = 0; i < 26; i++)
                    Burst(at, GD.Randf() < .5f ? Palette.Cinnabar : Palette.Gold, 240, GD.Randf() * 2.5f + 1.5f);
                if (at.DistanceTo(PlayerPos(_localId)) < 260) _shake = 7;
                break;
            case EventKind.PlayerHit:
                _fx.Add(new() { Pos = at + new Vector2(0, -20), Vel = new(0, -26), Life = 1.1f, Color = Palette.Cinnabar, Text = $"-{e.Amount}" });
                break;
            case EventKind.LuckPicked:
                Burst(at, Palette.Gold, 70, 1.5f);
                if (e.PlayerId == _localId)
                    _fx.Add(new() { Pos = at + new Vector2(0, -16), Vel = new(0, -34), Life = .6f, Color = new("a86a00"), Text = $"+{e.Amount}" });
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
        foreach (OrbView o in _now.Orbs)
        {
            if (o.Life < 90 && o.Life % 8 < 3) continue;
            Vector2 at = V(o.Pos);
            if (_orbPrev.TryGetValue(o.Id, out Vector2 p)) at = p.Lerp(at, _alpha);
            float r = o.Value >= 5 ? 5.5f : o.Value >= 2 ? 4.5f : 3.5f;
            DrawCircle(at, r + 1, Palette.Ink);
            DrawCircle(at, r, Palette.Gold);
            DrawRect(new Rect2(at - Vector2.One * 1.2f, Vector2.One * 2.4f), Palette.Ink);
        }
        foreach (BombView b in _now.Bombs) DrawBomb(b);
        List<RankEntry> ranking = _now.Ranking();
        // 並列第一時不標榜首
        int leader = ranking.Count > 1 && ranking[1].Rank == 1 ? -1 : ranking[0].PlayerId;
        foreach (PlayerView p in _now.Players) if (p.Id != _localId) DrawPlayer(p, p.Id == leader);
        DrawPlayer(_now.Players[_localId], _localId == leader);
        foreach (Fx f in _fx) DrawFx(f);
    }

    private void DrawBomb(BombView b)
    {
        Vector2 at = V(b.Pos);
        if (_bombPrev.TryGetValue(b.Id, out Vector2 p)) at = p.Lerp(at, _alpha);
        // 引信越短，範圍圈越明顯
        float urgency = 1 - Mathf.Clamp(b.Fuse / 48f, 0, 1);
        DrawArc(at, 50, 0, Mathf.Tau, 48, new Color(Palette.Cinnabar, .15f + urgency * .45f), 1);
        bool flash = b.Fuse < 15 && b.Fuse % 4 < 2;
        DrawRect(new Rect2(at + new Vector2(-4, -6), new Vector2(8, 11)), Palette.Ink);
        DrawRect(new Rect2(at + new Vector2(-3, -5), new Vector2(6, 9)), flash ? Colors.White : Palette.Cinnabar);
        DrawRect(new Rect2(at + new Vector2(-3, -2), new Vector2(6, 2)), Palette.Gold);
        DrawLine(at + new Vector2(0, -6), at + new Vector2(3, -10), Palette.Ink, 1);
        DrawCircle(at + new Vector2(3, -10), 1 + GD.Randf() * 1.5f, Palette.Gold);
    }

    private void DrawPlayer(PlayerView p, bool leader)
    {
        Vector2 feet = PlayerPos(p.Id);
        Color color = Palette.Players[p.Id];
        if (p.Protected && (int)(_time * 16) % 2 == 0) color.A = .35f;
        float bob = p.OnGround && Mathf.Abs(p.Vel.X) > 10 ? Mathf.Abs(Mathf.Sin(_time * 14)) * 2 : 0;
        DrawSetTransform(feet + new Vector2(0, -bob), p.Stunned ? Mathf.Sin(_time * 30) * .25f : 0);
        var ink = new Color(Palette.Ink, color.A);
        DrawRect(new Rect2(-7, -16, 14, 16), ink);
        DrawRect(new Rect2(-6, -15, 12, 14), color);
        DrawRect(new Rect2(-6, -9, 12, 2), ink);
        DrawCircle(new(0, -19), 6.5f, ink);
        DrawCircle(new(0, -19), 5.5f, new Color("f0d2b0", color.A));
        DrawRect(new Rect2(-6, -26, 12, 5), ink);
        DrawRect(new Rect2(p.Facing * 2 - 1, -20, 2, 3), ink);
        DrawSetTransform(Vector2.Zero);

        string label = p.Name;
        Vector2 size = _font.GetStringSize(label, HorizontalAlignment.Left, -1, 12);
        Vector2 at = new(Mathf.Round(feet.X - size.X / 2), Mathf.Round(feet.Y - 32));
        DrawStringOutline(_font, at, label, HorizontalAlignment.Left, -1, 12, 4, Palette.Paper);
        DrawString(_font, at, label, HorizontalAlignment.Left, -1, 12, p.Id == _localId ? Palette.Cinnabar : Palette.Ink);
        if (leader)
        {
            // 榜首標記：告訴所有人現在炸誰最值得
            Vector2 c = feet + new Vector2(0, -50 + Mathf.Sin(_time * 4) * 2);
            Vector2[] crown = [c + new Vector2(-8, 4), c + new Vector2(-8, -4), c + new Vector2(-4, 0), c + new Vector2(0, -6), c + new Vector2(4, 0), c + new Vector2(8, -4), c + new Vector2(8, 4)];
            DrawColoredPolygon(crown, Palette.Gold);
            DrawPolyline([.. crown, crown[0]], Palette.Ink, 1);
        }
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
            DrawArc(f.Pos, r, 0, Mathf.Tau, 40, color, 3);
        }
        else DrawCircle(f.Pos, f.Radius, color);
    }

    private static Vector2 V(Vec2 v) => new(v.X, v.Y);
}

/// <summary>靜態場地，只畫一次。</summary>
public partial class ArenaView(ArenaMap map) : Node2D
{
    public ArenaView() : this(Maps.Courtyard) { }

    public override void _Draw()
    {
        const int s = ArenaMap.TileSize;
        DrawRect(new Rect2(0, 0, map.PixelWidth, map.PixelHeight), Palette.Paper);
        var hill = new Color(Palette.PaperShade, .55f);
        for (int i = 0; i < 7; i++)
            DrawCircle(new(i * 170 - 20, map.PixelHeight + 60 - i % 3 * 50), 210, hill);
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
            {
                var at = new Vector2(x * s, y * s);
                switch (map.At(x, y))
                {
                    case Tile.Solid:
                        DrawRect(new Rect2(at, new(s, s)), Palette.Ink);
                        if (y > 0 && map.At(x, y - 1) != Tile.Solid) DrawRect(new Rect2(at, new(s, 3)), Palette.InkSoft);
                        break;
                    case Tile.OneWay:
                        DrawRect(new Rect2(at, new(s, 5)), Palette.Cinnabar.Darkened(.25f));
                        DrawRect(new Rect2(at + new Vector2(0, 5), new(s, 1)), Palette.Ink);
                        break;
                }
            }
    }
}
