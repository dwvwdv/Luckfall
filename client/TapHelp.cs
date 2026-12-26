using Godot;

namespace Luckfall.Client;

/// <summary>
/// 手機上的按鈕只有四、五公釐高，手指常按在旁邊。按偏一點時當作按在最近的按鈕上。
/// 只移動觸控的位置，之後仍由引擎判斷按到什麼，被別的頁面蓋住的按鈕不會因此按得到。
/// </summary>
public static class TapHelp
{
    /// <summary>離按鈕邊緣多遠以內算按偏，約兩公釐。</summary>
    private const float Reach = 20;
    /// <summary>自己處理觸控、按在上面就不該挪走的控制項放進這個群組，例如編輯器的畫布。</summary>
    public const string Keep = "keep_taps";

    /// <summary>每根手指按下時挪了多少，拖動與放開時也要挪一樣多才算按完。</summary>
    private static readonly Dictionary<int, Vector2> Shifts = [];

    public static void Aim(InputEvent e, Node root)
    {
        // 按鈕只認觸控本身，不認引擎另外送的模擬滑鼠；在這裡改位置，之後送給按鈕的就是改過的
        if (e is InputEventScreenTouch touch)
        {
            // 螢幕鍵盤打開時整個畫面會往上推
            if (touch.Pressed) Shifts[touch.Index] = Missed(root, root.GetViewport().GlobalCanvasTransform.AffineInverse() * touch.Position);
            touch.Position += Shifts.GetValueOrDefault(touch.Index);
            if (!touch.Pressed) Shifts.Remove(touch.Index);
        }
        else if (e is InputEventScreenDrag drag) drag.Position += Shifts.GetValueOrDefault(drag.Index);
    }

    private static Vector2 Missed(Node root, Vector2 at)
    {
        List<Control> all = [];
        Collect(root, all);
        // 本來就按在能用的東西上，或正停在按不得的按鈕上，都照原樣
        if (all.Any(c => c.GetGlobalRect().HasPoint(at))) return Vector2.Zero;
        Vector2 best = Vector2.Zero;
        float near = Reach;
        foreach (Control c in all)
        {
            if (c is not BaseButton { Disabled: false }) continue;
            Rect2 inside = c.GetGlobalRect().Grow(-2);
            Vector2 way = at.Clamp(inside.Position, inside.End) - at;
            if (way.Length() < near) (near, best) = (way.Length(), way);
        }
        return best;
    }

    private static void Collect(Node node, List<Control> all)
    {
        if (node is CanvasItem { Visible: false } or CanvasLayer { Visible: false }) return;
        if (node is BaseButton or LineEdit || node is Control && node.IsInGroup(Keep)) all.Add((Control)node);
        foreach (Node child in node.GetChildren()) Collect(child, all);
    }
}
