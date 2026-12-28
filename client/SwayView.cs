using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>掛在平台與樓板下的燈籠、旗子、魚網：附近爆炸時被震得左右搖，有人經過時被帶著擺一下，慢慢停下來。純裝飾，不影響碰撞。</summary>
public sealed partial class SwayView : Node2D
{
    /// <summary>震得到多遠；比爆炸範圍大，離得遠只輕輕晃一下。</summary>
    private const float Reach = 170;
    private const float Kick = 4.5f, Pull = 90, Drag = 2.2f, Most = .4f;
    /// <summary>全速跑過時帶起來的擺動，與碰得到的左右距離。</summary>
    private const float Carry = 1.3f, Touch = 14;
    private const int Size = 32, Strip = 2;

    private sealed class Item(Art.Prop prop, Vector2 top)
    {
        public readonly Art.Prop Prop = prop;
        public readonly Vector2 Top = top;
        /// <summary>往旁邊歪多少：每往下一像素偏幾像素。</summary>
        public float Lean, Speed;
    }

    private readonly List<Item> _items = [];

    /// <summary>靜靜掛著的風鈴被碰響了，與它的位置。</summary>
    public event Action<Vector2>? Rang;

    /// <summary>推一下；還在晃的風鈴不會再響一次，免得有人站在旁邊就響個不停。</summary>
    private void Push(Item item, float speed)
    {
        if (item.Prop == Art.Prop.WindChime && Math.Abs(item.Lean) < .04f && Math.Abs(item.Speed) < .3f && Math.Abs(speed) > .6f) Rang?.Invoke(item.Top);
        item.Speed = speed;
        SetProcess(true);
    }

    /// <param name="top">懸掛的頂端中央。</param>
    public void Hang(Art.Prop prop, Vector2 top) => _items.Add(new(prop, top));

    /// <summary>掛了哪些東西，與圖的中心。</summary>
    public IEnumerable<(Art.Prop, Vector2)> Hung => _items.Select(i => (i.Prop, i.Top + new Vector2(0, Size / 2)));

    public void Shake(Vector2 at, float force = 1)
    {
        foreach (Item item in _items)
        {
            Vector2 away = item.Top + new Vector2(0, Size / 2) - at;
            float near = 1 - away.Length() / Reach;
            // 冰柱是凍住的
            if (near <= 0 || item.Prop == Art.Prop.Icicles) continue;
            Push(item, item.Speed + (away.X < 0 ? -1 : 1) * near * Kick * force);
        }
    }

    /// <summary>有人從前面經過，順著他的方向帶起來。</summary>
    /// <param name="body">身體中央。</param>
    public void Brush(Vector2 body, Vector2 velocity)
    {
        foreach (Item item in _items)
        {
            Vector2 off = body - item.Top - new Vector2(0, Size / 2);
            if (Mathf.Abs(off.X) > Touch || Mathf.Abs(off.Y) > Size / 2 + PlayerMotion.Height / 2 || item.Prop == Art.Prop.Icicles) continue;
            // 直上直下時往旁邊撥開，力道小一些
            float push = Mathf.Abs(velocity.X) > 20 ? velocity.X : (off.X < 0 ? 1 : -1) * Mathf.Abs(velocity.Y) / 3;
            float speed = Mathf.Clamp(push / PlayerMotion.RunSpeed, -1.5f, 1.5f) * Carry;
            // 已經晃得更快就不管，不會愈推愈大
            if (Mathf.Abs(speed) < .2f || item.Speed * Mathf.Sign(speed) >= Mathf.Abs(speed)) continue;
            Push(item, speed);
        }
    }

    public override void _Ready() => SetProcess(false);

    public override void _Process(double delta)
    {
        // 掉格時不要一次推太遠，彈簧會愈晃愈大
        float dt = Mathf.Min((float)delta, 1 / 30f);
        bool moving = false;
        foreach (Item item in _items)
        {
            if (item.Lean == 0 && item.Speed == 0) continue;
            item.Speed -= (item.Lean * Pull + item.Speed * Drag) * dt;
            item.Lean = Mathf.Clamp(item.Lean + item.Speed * dt, -Most, Most);
            // 底端偏不到半個像素就看不出來了
            if (Math.Abs(item.Lean) * Size < .5f && Math.Abs(item.Speed) < .15f) (item.Lean, item.Speed) = (0, 0);
            else moving = true;
        }
        QueueRedraw();
        SetProcess(moving);
    }

    /// <summary>平台被拆開的地方，掛在那裡的東西跟著收起來，才不會懸空。</summary>
    public void Gap(IReadOnlySet<(int X, int Y)> open)
    {
        _open = open;
        QueueRedraw();
    }

    private IReadOnlySet<(int X, int Y)> _open = new HashSet<(int, int)>();

    public override void _Draw()
    {
        foreach (Item item in _items)
        {
            if (_open.Count > 0 && _open.Contains((ArenaMap.ToTile(item.Top.X), ArenaMap.ToTile(item.Top.Y)))) continue;
            if (item.Lean == 0) { Art.DrawProp(this, item.Prop, item.Top, true); continue; }
            // 一條一條橫著錯開而不是旋轉，像素才不會糊掉；偏移相同的併成一條
            int from = 0;
            for (int y = Strip; y <= Size; y += Strip)
            {
                if (y < Size && Shift(item, y) == Shift(item, from)) continue;
                Art.DrawProp(this, item.Prop, item.Top + new Vector2(Shift(item, from), 0), true, from, y - from);
                from = y;
            }
        }
    }

    private static float Shift(Item item, int y) => Mathf.Round(item.Lean * y);
}
