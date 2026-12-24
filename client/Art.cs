using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>圖集與切格。角色圖每格 48x48，四列依序是待機、跑、跳、受擊，全部面向右。</summary>
public static class Art
{
    private const int Cell = 48;
    /// <summary>角色腳底在格子內的 y。</summary>
    private const int FootY = 38;
    private static readonly string[] SkinNames = ["talisman_adept", "formation_master", "fortune_teller", "commoner"];
    private static readonly Texture2D[] Skins = [.. SkinNames.Select(n => Load($"characters/{n}"))];
    public static readonly Texture2D Tiles = Load("tiles/temple"), Backdrop = Load("backgrounds/ink_mountains"),
        Props = Load("props/props"), Items = Load("props/items");

    public enum Item { Firecracker, Coin, Ingot }
    public enum Prop { Censer = 6, Lantern = 7, Lion = 11, Burner = 12, Bonsai = 13, Banner = 14, Urn = 15 }

    private static Texture2D Load(string path) => GD.Load<Texture2D>($"res://assets/{path}.png");

    public static void DrawPlayer(CanvasItem c, PlayerView p, Vector2 feet, float time, Color tint)
    {
        // 每人錯開相位，站在一起時才不會整齊劃一地呼吸
        float t = time + p.Id * .37f;
        (int row, int frame) = p switch
        {
            { Stunned: true } => (3, 2 + (int)(t * 8) % 3),
            { OnGround: false } => (2, p.Vel.Y < -120 ? 3 : p.Vel.Y < 120 ? 4 : 5),
            _ when Mathf.Abs(p.Vel.X) > 12 => (1, (int)(t * 13) % 6),
            _ => (0, (int)(t * 4) % 4),
        };
        // 寬度給負值即水平翻轉
        var at = new Rect2(Mathf.Round(feet.X) - Cell / 2, Mathf.Round(feet.Y) - FootY, p.Facing < 0 ? -Cell : Cell, Cell);
        c.DrawTextureRectRegion(Skins[p.Id % Skins.Length], at, new Rect2(frame * Cell, row * Cell, Cell, Cell), tint);
    }

    public static void DrawItem(CanvasItem c, Item item, Vector2 center, Color? tint = null) =>
        c.DrawTextureRectRegion(Items, new Rect2((center - new Vector2(8, 8)).Round(), new(16, 16)),
            new Rect2((int)item * 16, 0, 16, 16), tint);

    /// <param name="foot">擺飾底部中心；懸掛物則是頂部中心。</param>
    public static void DrawProp(CanvasItem c, Prop prop, Vector2 foot, bool hanging = false)
    {
        int i = (int)prop;
        c.DrawTextureRectRegion(Props, new Rect2(foot + new Vector2(-16, hanging ? 0 : -32), new(32, 32)),
            new Rect2(i % 4 * 32, i / 4 * 32, 32, 32), new Color(1, 1, 1, .5f)); // 半透明退到背景，不和角色搶視線
    }
}
