namespace Luckfall.Shared;

/// <summary>等待室裡一個人現在的樣子，由他自己的遊戲算好送來。</summary>
/// <param name="Id">座位編號，見 <see cref="LobbySeat.Id"/>。</param>
public readonly record struct Stroll(int Id, Vec2 Pos, Vec2 Vel, sbyte Facing, bool OnGround);

/// <summary>
/// 等待室：大廳裡大家一起走走跳跳的小場地。不能放爆竹也不能用技能，不算分。
/// 每個人的位置由自己的遊戲照 <see cref="PlayerMotion"/> 算，伺服器只把它夾在場地裡再轉給其他人；這裡沒有輸贏，不必防作弊。
/// </summary>
public static class Yard
{
    /// <summary>40 x 14 格，用廟埕的圖塊。地面正中間鋪著準備的紅毯，兩側有上升氣流能飄上去。</summary>
    public static readonly ArenaMap Map = new("等待室", [.. new[]
    {
        "####################",
        "#...................",
        "#...................",
        "#...................",
        "#..............=====",
        "#...................",
        "#...................",
        "#.....=====.........",
        "#...................",
        "#...................",
        "#.^^.........=====..",
        "#.^^................",
        "#.^^.P...P...P......",
        "####################",
    }.Select(r => r + new string([.. r.Reverse().Select(ArenaMap.Flip)]))], Maps.Courtyard);

    /// <summary>每隔幾個 tick 轉送一次大家的位置。</summary>
    public const int SendEvery = 2;

    /// <summary>紅毯左右兩端的 x，以及鋪在哪一列的地面上。</summary>
    public const float MatLeft = 16 * ArenaMap.TileSize, MatRight = 24 * ArenaMap.TileSize, MatFloor = 13 * ArenaMap.TileSize;

    /// <summary>站在紅毯上，就是準備好了。</summary>
    public static bool OnMat(Vec2 feet, bool onGround) => onGround && feet.X >= MatLeft && feet.X <= MatRight && MathF.Abs(feet.Y - MatFloor) < 1;

    /// <summary>剛進來的人站在哪裡；同一個編號每次都一樣，別人還沒收到他的位置時也畫在這裡。</summary>
    public static Vec2 Spawn(int id) => Map.PlayerSpawns[(id % Map.PlayerSpawns.Count + Map.PlayerSpawns.Count) % Map.PlayerSpawns.Count];

    /// <summary>等待室裡只能走和跳。</summary>
    public const Buttons Moves = Buttons.Left | Buttons.Right | Buttons.Up | Buttons.Down | Buttons.Jump;

    /// <summary>夾在場地裡，傳過來再怎麼亂也不會畫到外面。</summary>
    public static Stroll Clamp(Stroll s) => s with
    {
        Pos = new(Math.Clamp(Finite(s.Pos.X), 0, Map.Width * ArenaMap.TileSize), Math.Clamp(Finite(s.Pos.Y), 0, Map.Height * ArenaMap.TileSize)),
        Vel = new(Math.Clamp(Finite(s.Vel.X), -MaxSpeed, MaxSpeed), Math.Clamp(Finite(s.Vel.Y), -MaxSpeed, MaxSpeed)),
        Facing = (sbyte)(s.Facing < 0 ? -1 : 1),
    };

    private const float MaxSpeed = 600;
    private static float Finite(float v) => float.IsFinite(v) ? v : 0;
}
