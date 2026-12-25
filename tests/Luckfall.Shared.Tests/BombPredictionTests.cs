using Luckfall.Shared;
using Xunit.Abstractions;

namespace Luckfall.Tests;

/// <summary>自己的爆竹按下就先畫出來，之後接到伺服器那顆；沒被接受就收掉。</summary>
public class BombPredictionTests(ITestOutputHelper output)
{
    private FakeNetwork _net = null!;
    private NetClient _me = null!;
    /// <summary>畫面層以「上一格沒有的編號」決定要不要播放置音效，這裡照同樣的方式數。</summary>
    private int _appeared;
    private HashSet<int> _ids = [];

    private BombView[] Shown => _me.Current!.Bombs;
    private MatchSim Server => _net.Host.Sim!;

    private void Start(int delay, int jitter = 0, float loss = 0)
    {
        _net = new(new() { FillTo = 1, MapIndex = 0, LobbyTicks = 5, Match = new() { CountdownTicks = 5, MatchTicks = 60 * MatchConfig.TickRate } }) { Delay = delay, Jitter = jitter };
        _me = _net.Join("甲").Client;
        while (_me.Current?.Phase != MatchPhase.Playing) Tick(Buttons.None);
        for (int i = 0; i < 40; i++) Tick(Buttons.None);
        _net.Loss = loss;
    }

    private void Tick(Buttons input)
    {
        _net.Tick();
        _me.Step(input);
        if (_me.Current == null) return;
        _appeared += Shown.Count(b => !_ids.Contains(b.Id));
        _ids = [.. Shown.Select(b => b.Id)];
    }

    [Theory]
    [InlineData(0, Buttons.Bomb)]
    [InlineData(2, Buttons.Bomb | Buttons.Up)]
    [InlineData(4, Buttons.Bomb)]
    [InlineData(4, Buttons.Bomb | Buttons.Up)]
    public void Own_bomb_appears_on_the_same_tick_and_becomes_the_real_one(int delay, Buttons press)
    {
        Start(delay);
        Tick(press);
        BombView first = Assert.Single(Shown);
        Assert.Equal(_me.LocalId, first.OwnerId);
        Assert.True(first.Pos.DistanceTo(_me.Current!.Players[0].Pos) < 30);

        Vec2 last = first.Pos;
        int fuse = first.Fuse, ticks = 0;
        GameEvent? boom = null;
        while (boom == null && ticks++ < 120)
        {
            Tick(Buttons.None);
            boom = _me.Events.Where(e => e.Kind == EventKind.Exploded).Cast<GameEvent?>().FirstOrDefault();
            if (Shown.Length == 0) continue;
            BombView now = Assert.Single(Shown);
            Assert.Equal(first.Id, now.Id);
            Assert.True(now.Fuse <= fuse, $"引信倒退 {fuse} → {now.Fuse}");
            Assert.True(now.Pos.DistanceTo(last) < 16, $"跳了 {now.Pos.DistanceTo(last):F1}px");
            (last, fuse) = (now.Pos, now.Fuse);
        }
        Assert.NotNull(boom);
        Assert.InRange(fuse, 1, 3); // 引信燒完就是爆炸，不會卡在零
        Assert.True(boom.Value.Pos.DistanceTo(last) < 2, $"爆炸點差 {boom.Value.Pos.DistanceTo(last):F1}px");
        for (int i = 0; i < 5; i++) Tick(Buttons.None);
        Assert.Empty(Shown);
        Assert.Equal(1, _appeared);
        Assert.Equal((1, 0), _me.PredictedBombs);
    }

    /// <summary>福袋的爆竹一樣按下就出現，交接時不跳動也不重複出現。</summary>
    [Theory]
    [InlineData(Trick.Big, 1, 0)]
    [InlineData(Trick.Big, 1, 4)]
    [InlineData(Trick.Rocket, 1, 0)]
    [InlineData(Trick.Rocket, 1, 4)]
    [InlineData(Trick.Scatter, 3, 0)]
    [InlineData(Trick.Scatter, 3, 4)]
    public void Special_firecrackers_are_predicted_too(Trick trick, int count, int delay)
    {
        Start(delay);
        Server.Players[0].Trick = trick;
        for (int i = 0; i < 20; i++) Tick(Buttons.None);
        Tick(Buttons.Bomb);
        Assert.Equal(count, Shown.Length);
        Assert.All(Shown, b => Assert.Equal(trick, b.Trick));
        var last = Shown.ToDictionary(b => b.Id, b => b.Pos);
        for (int t = 0; t < 90; t++)
        {
            Tick(Buttons.None);
            foreach (BombView b in Shown)
            {
                Assert.True(b.Pos.DistanceTo(last[b.Id]) < 24, $"跳了 {b.Pos.DistanceTo(last[b.Id]):F1}px");
                last[b.Id] = b.Pos;
            }
        }
        Assert.Empty(Shown);
        Assert.Equal(count, _appeared);
        Assert.Equal((count, 0), _me.PredictedBombs);
    }

    [Fact]
    public void Press_refused_by_the_server_disappears_after_one_round_trip()
    {
        Start(4);
        // 伺服器上已經被炸，客戶端還不知道
        Server.Players[0].Motion.Stun = 27;
        Tick(Buttons.Bomb);
        Assert.Single(Shown);
        int ticks = 0;
        while (Shown.Length > 0) { Tick(Buttons.None); ticks++; }
        output.WriteLine($"{ticks} 格後消失");
        Assert.InRange(ticks, 5, 11);
        for (int i = 0; i < 60; i++) { Tick(Buttons.None); Assert.Empty(Shown); }
        Assert.Equal((1, 1), _me.PredictedBombs);

        // 之後照常能放
        Tick(Buttons.Bomb);
        Assert.Single(Shown);
    }

    [Fact]
    public void Lost_press_does_not_leave_a_ghost()
    {
        Start(2);
        _net.Loss = 1;
        Tick(Buttons.Bomb);
        Assert.Single(Shown);
        for (int i = 0; i < 50; i++) Tick(Buttons.None);
        Assert.Empty(Shown);
        _net.Loss = 0;
        for (int i = 0; i < 60; i++) { Tick(Buttons.None); Assert.Empty(Shown); }
        Assert.Equal(1, _appeared);
    }

    [Fact]
    public void Known_cooldown_limit_and_stun_are_not_predicted()
    {
        Start(4);
        int limit = Server.BombLimit(Server.Players[0]);
        Tick(Buttons.Bomb);
        for (int i = 0; i < 6; i++) Tick(Buttons.None);
        Tick(Buttons.Bomb); // 還在冷卻
        Assert.Single(Shown);
        for (int n = 1; n < limit; n++) { for (int i = 0; i < 12; i++) Tick(Buttons.None); Tick(Buttons.Bomb); }
        Assert.Equal(limit, Shown.Length);
        for (int i = 0; i < 6; i++) Tick(Buttons.None);
        for (int i = 0; i < 6; i++) Tick(Buttons.None);
        Tick(Buttons.Bomb); // 已達數量上限
        Assert.Equal(limit, Shown.Length);

        for (int i = 0; i < 90; i++) Tick(Buttons.None);
        Server.Players[0].Motion.Stun = 27;
        for (int i = 0; i < 12; i++) Tick(Buttons.None);
        Tick(Buttons.Bomb);
        Assert.Empty(Shown);
        Assert.Equal((limit, 0), _me.PredictedBombs);
    }

    [Theory]
    [InlineData(2, 0, 0f)]
    [InlineData(2, 3, .05f)]
    [InlineData(4, 4, .10f)]
    public void Mashing_shows_every_bomb_exactly_once(int delay, int jitter, float loss)
    {
        Start(delay, jitter, loss);
        var rng = new DetRandom(11);
        int placed = 0;
        Buttons held = Buttons.None;
        for (int t = 0; t < 900; t++)
        {
            // 最後兩秒放手，讓場上的都爆完
            if (t >= 840) held = Buttons.None;
            else if (rng.NextFloat() < .25f) held = (Buttons)rng.Range(0, 63);
            Tick(held);
            placed += Server.Events.Count(e => e.Kind == EventKind.BombPlaced);
            // 畫面上最多是伺服器允許的數量，加上一顆已爆但還沒播到的
            Assert.True(Shown.Length <= Server.BombLimit(Server.Players[0]) + 1);
        }
        var (shown, refused) = _me.PredictedBombs;
        output.WriteLine($"伺服器放下={placed} 出現={_appeared} 先畫={shown} 收掉={refused}");
        Assert.True(placed > 15);
        Assert.True(shown > placed * .8);
        Assert.Equal(placed, _appeared - refused);
        Assert.True(refused <= shown * .15, $"誤顯示 {refused}/{shown}");
        Assert.Empty(Shown);
    }
}
