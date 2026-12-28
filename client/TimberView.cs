using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>木匠立的牆、搭的台、拆開的平台。蓋好時由下往上冒出來，快到期時閃爍，讓人知道地形要變回去了。</summary>
public partial class TimberView(ArenaMap map) : Node2D
{
    public TimberView() : this(Maps.Courtyard) { }

    private const int S = ArenaMap.TileSize, WarnTicks = 45;
    private const float RaiseSeconds = .16f;
    /// <summary>圖格的順序，見 tools/make_fx.py 的 timber。</summary>
    private const int WallTop = 0, WallMiddle = 1, WallFoot = 2, StageLeft = 3, StageMiddle = 4, StageRight = 5, StubLeft = 6, StubRight = 7;
    private static readonly Texture2D Sheet = GD.Load<Texture2D>("res://assets/fx/timber.png");

    private WorkView[] _works = [];
    private readonly Dictionary<int, float> _born = [];
    private float _time;

    /// <summary>被拆開、場地原本的平台不必畫出來的格子。</summary>
    public IReadOnlySet<(int, int)> Open { get; private set; } = new HashSet<(int, int)>();

    /// <returns>拆開的地方變了，場地要重畫。</returns>
    public bool Advance(WorkView[] works)
    {
        if (works.Length == 0 && _works.Length == 0) return false;
        _works = works;
        foreach (int gone in _born.Keys.Where(id => works.All(w => w.Id != id)).ToArray()) _born.Remove(gone);
        foreach (WorkView w in works) _born.TryAdd(w.Id, _time);
        QueueRedraw();
        HashSet<(int, int)> open = [.. works.Where(w => w.Site.Kind == WorkKind.Gap).SelectMany(w => w.Site.Tiles())];
        if (open.SetEquals(Open)) return false;
        Open = open;
        return true;
    }

    public override void _Process(double delta)
    {
        _time += (float)delta;
        if (_works.Length > 0) QueueRedraw();
    }

    public override void _Draw()
    {
        foreach (WorkView w in _works)
        {
            float raised = Mathf.Min(1, (_time - _born[w.Id]) / RaiseSeconds);
            var tint = new Color(1, 1, 1, w.TicksLeft < WarnTicks && w.TicksLeft % 10 < 4 ? .45f : 1);
            (int X, int Y)[] tiles = [.. w.Site.Tiles()];
            foreach ((int x, int y) in tiles)
            {
                bool Joined(int dx, int dy) => tiles.Contains((x + dx, y + dy));
                var at = new Vector2(x * S, y * S);
                switch (w.Site.Kind)
                {
                    case WorkKind.Wall:
                        Blit(at + new Vector2(0, Mathf.Round((1 - raised) * S * 1.5f)), !Joined(0, -1) ? WallTop : !Joined(0, 1) ? WallFoot : WallMiddle, new(tint, tint.A * raised));
                        break;
                    case WorkKind.Stage:
                        Blit(at + new Vector2(0, Mathf.Round((1 - raised) * 6)), !Joined(-1, 0) ? StageLeft : !Joined(1, 0) ? StageRight : StageMiddle, new(tint, tint.A * raised));
                        break;
                    default:
                        // 雲台沒有木頭的斷口
                        bool cloud = map.CloudAt(x, y);
                        if (!cloud && !Joined(-1, 0)) Blit(at, StubLeft, Colors.White);
                        if (!cloud && !Joined(1, 0)) Blit(at, StubRight, Colors.White);
                        // 虛線標出原本的平台，快接回去時變亮
                        for (int i = 2; i < S; i += 6) DrawRect(new Rect2(at + new Vector2(i, 1), new(3, 1)), new Color(Palette.Paper, w.TicksLeft < WarnTicks && w.TicksLeft % 10 < 6 ? .95f : .4f));
                        break;
                }
            }
        }
    }

    private void Blit(Vector2 at, int frame, Color tint) => DrawTextureRectRegion(Sheet, new Rect2(at, S, S), new Rect2(frame * S, 0, S, S), tint);
}
