using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>畫出跟在每個人身後的跟班，慢半拍追著主人。只看畫面上的位置，不影響對局。</summary>
public sealed class PalView
{
    private const int Size = 12, Frames = 2;
    /// <summary>離主人這麼遠就直接出現在旁邊，例如走密道。</summary>
    private const float Lost = 110, Loop = .7f;
    /// <summary>自己會發光的，背後襯一圈淡光。</summary>
    private static readonly HashSet<string> Glowing = ["小燈籠", "螢火蟲"];
    private static readonly Texture2D Sheet = GD.Load<Texture2D>("res://assets/fx/pals.png");
    private readonly Dictionary<int, (Vector2 At, bool Left, float Time)> _pals = [];
    private readonly Dictionary<int, float> _cheers = [];

    /// <summary>主人炸中了人，高興得翻一圈。分身身邊的也一起翻，才不會洩底。</summary>
    public void Cheer(int owner, float time)
    {
        // 一次炸到好幾個人只翻一圈
        if (time - _cheers.GetValueOrDefault(owner, -Loop) >= Loop) _cheers[owner] = time;
    }

    /// <summary>爆竹在附近炸開時嚇得彈開多遠、多久才飛回來。</summary>
    private const float Leap = 22, Calm = .8f;
    private readonly Dictionary<int, (Vector2 Away, float Time)> _frights = [];

    /// <summary>附近有東西炸開，跟班往反方向彈開，再飛回主人旁邊。</summary>
    public void Startle(Vector2 at, float reach, float time)
    {
        foreach (var (key, pal) in _pals)
        {
            Vector2 from = pal.At - at;
            // 很久沒畫的是已經散掉的分身，或躲在暗處的人
            if (time - pal.Time > .2f || from.Length() >= reach) continue;
            // 越近彈得越遠；正好在上面就往上逃
            _frights[key] = ((from.Length() < 1 ? Vector2.Up : from.Normalized()) * Leap * (1.4f - .7f * from.Length() / reach), time);
        }
    }

    /// <summary>翻圈翻了 <paramref name="since"/> 秒時離原位多遠。</summary>
    private static Vector2 Turn(float since, bool left)
    {
        if (since is < 0 or >= Loop) return Vector2.Zero;
        float angle = Mathf.SmoothStep(0, 1, since / Loop) * Mathf.Tau;
        return new((1 - Mathf.Cos(angle)) * (left ? 7 : -7), -Mathf.Sin(angle) * 7);
    }

    private static Rect2 Region(int pal, int frame) => new(((pal - 1) * Frames + frame) * Size, 0, Size, Size);

    public static TextureRect Picture(int pal, int scale = 5)
    {
        TextureRect picture = Ui.Picture(new AtlasTexture { Atlas = Sheet, Region = Region(pal, 0) }, scale);
        picture.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;
        return picture;
    }

    /// <summary>把 <see cref="Picture"/> 換成別隻，沒帶就收起來。</summary>
    public static void Swap(TextureRect picture, int pal)
    {
        picture.Visible = pal > 0;
        if (pal > 0) ((AtlasTexture)picture.Texture).Region = Region(pal, 0);
    }

    /// <summary>讓 <see cref="Picture"/> 拍翅膀。</summary>
    public static void Animate(TextureRect picture, int pal, float time) => ((AtlasTexture)picture.Texture).Region = Region(pal, (int)(time * 5) % Frames);

    /// <summary>頒獎台上，在得獎人肩膀旁邊上下飄。</summary>
    /// <param name="cheer">從幾秒前開始翻圈；翻完或沒在高興都不必管。</param>
    public static void Stand(CanvasItem c, int pal, Vector2 feet, float time, float cheer = Loop)
    {
        if (pal > 0) c.DrawTextureRectRegion(Sheet, new Rect2((feet + new Vector2(-20, -29 + Mathf.Sin(time * 3) * 2) + Turn(cheer, false)).Round(), Vector2.One * Size), Region(pal, (int)(time * 5) % Frames));
    }

    /// <summary>介面上單獨露臉，放大兩倍，在 <paramref name="center"/> 上下飄。</summary>
    public static void Show(CanvasItem c, int pal, Vector2 center, float time) =>
        c.DrawTextureRectRegion(Sheet, new Rect2((center - Vector2.One * Size + new Vector2(0, Mathf.Sin(time * 4) * 2)).Round(), Vector2.One * Size * 2), Region(pal, (int)(time * 5) % Frames));

    /// <summary>身體換了編號，跟班的位置跟著搬過去。</summary>
    public void Rename((int From, int To)[] keys)
    {
        var moved = keys.Where(k => _pals.ContainsKey(k.From)).Select(k => (k.To, Pal: _pals[k.From])).ToArray();
        var scared = keys.Select(k => (k.To, Fright: _frights.GetValueOrDefault(k.From, (Vector2.Zero, -Calm)))).ToArray();
        // 原本那個身體還沒畫過跟班，這一格留著的是前一個身體的，不清掉會從那裡飛過來
        int[] fresh = [.. keys.Where(k => !_pals.ContainsKey(k.From)).Select(k => k.To)];
        foreach (int to in fresh) _pals.Remove(to);
        foreach (var (to, pal) in moved) _pals[to] = pal;
        foreach (var (to, fright) in scared) _frights[to] = fright;
    }

    /// <param name="key">分身要和本尊分開記。</param>
    /// <param name="feet">主人腳下的位置。</param>
    public void Draw(CanvasItem c, int key, int pal, PlayerView owner, Vector2 feet, float time, float alpha)
    {
        Vector2 home = feet + new Vector2(owner.Facing >= 0 ? -17 : 17, -22 + Mathf.Sin(time * 3 + key) * 2);
        // 主人被炸暈時嚇得飛高打轉
        if (owner.Stunned) home = feet + new Vector2(Mathf.Cos(time * 9) * 12, -40 + Mathf.Sin(time * 9) * 3);
        var (at, left, last) = _pals.GetValueOrDefault(key, (home, owner.Facing < 0, time));
        float step = Mathf.Clamp(time - last, 0, .1f);
        at = at.DistanceTo(home) > Lost ? home : at.Lerp(home, 1 - Mathf.Exp(-6 * step));
        // 追趕時看著要去的方向，追上了就和主人看同一邊
        left = Mathf.Abs(home.X - at.X) > 6 ? home.X < at.X : owner.Facing < 0;
        _pals[key] = (at, left, time);
        // 往外側繞一圈回來，才不會躲進主人的名字後面；不影響追趕的位置
        if (!owner.Stunned) at += Turn(time - _cheers.GetValueOrDefault(owner.Id, -Loop), left);
        float beat = 5;
        if (!owner.Stunned && _frights.TryGetValue(key, out var fright) && time - fright.Time is >= 0 and < Calm and var since)
        {
            // 一下就彈開，慢慢飛回來
            float t = since / Calm, far = t < .15f ? t / .15f : 1 - Mathf.SmoothStep(.15f, 1, t);
            at += fright.Away * far;
            beat = 14;
        }
        if (Glowing.Contains(Pals.Names[pal])) c.DrawCircle(at.Round(), 11, new Color(1, .85f, .4f, .16f * alpha));
        var box = new Rect2((at - Vector2.One * Size / 2).Round(), Vector2.One * Size);
        if (left) box.Size = new(-Size, Size);
        c.DrawTextureRectRegion(Sheet, box, Region(pal, (int)(time * beat + Mathf.Abs(key)) % Frames), new Color(1, 1, 1, alpha));
    }
}
