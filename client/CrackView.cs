using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>爆炸在冰面震出的裂紋，越近越密，幾秒後從外往內凍回去。只是裝飾，冰照樣站得住。</summary>
public sealed partial class CrackView(ArenaMap map) : Node2D
{
    private const int S = ArenaMap.TileSize, Reach = 50;
    /// <summary>幾秒凍回去，其中最後這幾秒才漸漸變淡。</summary>
    private const float Life = 6, Fade = 2.5f;
    private static readonly Color Line = new("24597c"), Edge = new("f4fcff");

    /// <param name="Near">離爆炸多近，1 是正下方。</param>
    private readonly record struct Crack(float Near, float Born);
    private readonly Dictionary<Vector2I, Crack> _cracks = [];
    private float _time;

    public CrackView() : this(Maps.FrozenRiver) { }

    public override void _Ready() => SetProcess(false);

    /// <summary>炸裂附近的冰面，回傳裂開的地方。</summary>
    /// <param name="ground">加上木作的地形，木牆擋得住爆炸。</param>
    public List<Vector2> Burst(ArenaMap ground, Vector2 at, bool big)
    {
        List<Vector2> hit = [];
        foreach ((Vector2I tile, float near) in Blown(ground, at, big, map.IceAt))
        {
            hit.Add(new((tile.X + .5f) * S, tile.Y * S));
            // 又被炸到就重新裂開，取比較密的那次
            _cracks[tile] = new(Mathf.Max(near, _cracks.TryGetValue(tile, out Crack old) ? old.Near : 0), _time);
        }
        if (hit.Count > 0) SetProcess(true);
        return hit;
    }

    /// <summary>爆炸掃得到的地面：在範圍內，而且中間沒有隔著實心的東西。</summary>
    public static IEnumerable<(Vector2I Tile, float Near)> Blown(ArenaMap map, Vector2 at, bool big, Func<int, int, bool> counts)
    {
        float reach = big ? Reach * 1.6f : Reach;
        for (int y = ArenaMap.ToTile(at.Y - reach); y <= ArenaMap.ToTile(at.Y + reach); y++)
            for (int x = ArenaMap.ToTile(at.X - reach); x <= ArenaMap.ToTile(at.X + reach); x++)
            {
                var top = new Vector2((x + .5f) * S, y * S - 1);
                float far = at.DistanceTo(top);
                if (counts(x, y) && far < reach && map.HasLineOfSight(new(at.X, at.Y), new(top.X, top.Y))) yield return (new(x, y), 1 - far / reach);
            }
    }

    public override void _Process(double delta)
    {
        _time += (float)delta;
        foreach (Vector2I tile in _cracks.Where(c => _time - c.Value.Born >= Life).Select(c => c.Key).ToArray()) _cracks.Remove(tile);
        QueueRedraw();
        if (_cracks.Count == 0) SetProcess(false);
    }

    public override void _Draw()
    {
        foreach ((Vector2I tile, Crack crack) in _cracks)
        {
            // 離得遠的先凍回去
            float left = Life - (_time - crack.Born) - (1 - crack.Near) * 1.5f;
            if (left <= 0) continue;
            float alpha = Mathf.Min(1, left / Fade);
            var roll = new RandomNumberGenerator { Seed = (ulong)(tile.X * 7919 + tile.Y * 104729) };
            for (int i = 0, lines = 1 + (int)(crack.Near * 3); i < lines; i++)
            {
                // 從冰面往下歪歪扭扭地走
                int x = roll.RandiRange(2, S - 3), lean = roll.Randf() < .5f ? -1 : 1;
                for (int y = 1; y < 9; y++)
                {
                    if (roll.Randf() < .55f) x = Mathf.Clamp(x + lean, 0, S - 1);
                    if (roll.Randf() < .2f) lean = -lean;
                    Vector2 at = new(tile.X * S + x, tile.Y * S + y);
                    DrawRect(new Rect2(at + Vector2.Right, Vector2.One), new Color(Edge, .8f * alpha));
                    DrawRect(new Rect2(at, Vector2.One), new Color(Line, alpha));
                }
            }
        }
    }
}
