using Luckfall.Shared;
using Xunit.Abstractions;

namespace Luckfall.Tests;

public class GeyserTests(ITestOutputHelper output)
{
    private const int Height = 22, Quiet = Geyser.Period - Geyser.EruptTicks;
    private const float Floor = (Height - 1) * ArenaMap.TileSize;
    private static readonly ArenaMap Map = new("泉",
    [
        "##########",
        .. Enumerable.Repeat("#........#", 6),
        .. Enumerable.Repeat("#..!!....#", Height - 9),
        "#..ww....#",
        "##########",
    ]);

    /// <summary>從 <paramref name="start"/> 開始站著不動，兩秒內最高到哪裡。</summary>
    private static float Peak(float x, int start, byte stun = 0)
    {
        var s = new MotionState { Pos = new(x, Floor), Facing = 1, OnGround = true, Stun = stun };
        float top = Floor;
        for (int i = 0; i < Geyser.EruptTicks; i++)
        {
            PlayerMotion.Step(ref s, Buttons.None, Map, start + i);
            top = MathF.Min(top, s.Pos.Y);
        }
        return Floor - top;
    }

    [Fact]
    public void Erupts_on_a_fixed_beat()
    {
        Assert.False(Geyser.Erupting(-1));
        Assert.Equal(Geyser.EruptTicks * 3, Enumerable.Range(0, Geyser.Period * 3).Count(Geyser.Erupting));
        Assert.Equal(Quiet, Geyser.Until(0));
        Assert.Equal(1, Geyser.Until(Quiet - 1));
        Assert.True(Geyser.Erupting(Quiet));
        Assert.False(Geyser.Erupting(Geyser.Period));
    }

    /// <summary>不用按任何鍵，連站在池底和僵直中的人都會被沖上去；旁邊的人沒事。</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(50)]
    public void An_eruption_throws_people_up(byte stun)
    {
        Assert.InRange(Peak(4 * 16, Quiet, stun), 13 * 16, 19 * 16);
        Assert.Equal(0, Peak(7 * 16, Quiet, stun));
        Assert.Equal(0, Peak(4 * 16, 0, stun));
    }

    [Fact]
    public void Firecrackers_fly_up_but_luck_stays()
    {
        Body Rise(bool floats)
        {
            var b = new Body { Pos = new(4 * 16, Floor - 20) };
            for (int i = 0; i < 30; i++) b.Step(Map, 4, .3f, floats, Quiet + i);
            return b;
        }
        Assert.True(Rise(true).Pos.Y < Floor - 8 * 16);
        Assert.True(Rise(false).Pos.Y > Floor - 16);
    }

    /// <summary>噴完一定會落地，不會有人一直掛在半空。</summary>
    [Fact]
    public void Everyone_comes_back_down()
    {
        ArenaMap map = Maps.HotSpring;
        for (int x = 1; x < map.Width - 1; x++)
        {
            var s = new MotionState { Pos = new((x + .5f) * 16, 3 * 16), Facing = 1 };
            for (int i = 0; i < Geyser.EruptTicks + 60; i++) PlayerMotion.Step(ref s, Buttons.None, map, Quiet + i);
            Assert.True(s.OnGround, $"第 {x} 欄");
        }
    }

    /// <summary>弱網下站在泉口：伺服器噴的時間客戶端算得出來，不能一直被拉回。</summary>
    [Theory]
    [InlineData(1, 0, 0f, .001)]
    [InlineData(6, 2, .10f, .03)] // 單程約 200ms、10% 掉包
    public void Riders_are_not_pulled_back_on_a_bad_line(int delay, int jitter, float loss, double limit)
    {
        int index = Maps.All.IndexOf(Maps.HotSpring);
        var net = new FakeNetwork(new()
        {
            FillTo = 2, MapIndex = index, LobbyTicks = 5, Match = new() { CountdownTicks = 5, MatchTicks = 90 * MatchConfig.TickRate, BagTicksPerPlayer = 0 },
        });
        NetClient[] clients = [net.Join("甲").Client, net.Join("乙").Client];
        for (int i = 0; i < 60 && net.Host.Sim == null; i++) { net.Tick(); foreach (NetClient c in clients) c.Step(Buttons.None); }
        (net.Delay, net.Jitter, net.Loss) = (delay, jitter, loss);
        int samples = 0, off = 0, rides = 0;
        float worst = 0;
        while (net.Host.Sim is { Phase: not MatchPhase.Finished } sim)
        {
            net.Tick();
            foreach (NetClient me in clients)
            {
                Vec2 at = sim.Players[me.LocalId].Motion.Pos;
                // 走到最近的泉口中間等；被沖上樓就再穿過平台跳下來
                float to = new[] { 10, 22, 34 }.Select(x => x * 16f - at.X).MinBy(MathF.Abs);
                bool above = at.Y < (Maps.HotSpring.Height - 2) * 16 - 1 && sim.Tick % 10 < 2;
                me.Step(to > 6 ? Buttons.Right : to < -6 ? Buttons.Left : above ? Buttons.Down | Buttons.Jump : Buttons.None);
                // 開頭線路剛變差時的誤差不算
                if (sim.Tick < 90 || me.Current is not { Phase: MatchPhase.Playing } || sim.Players[me.LocalId].Stunned) continue;
                samples++;
                if (sim.Players[me.LocalId].Motion.Vel.Y == -Geyser.Speed) rides++;
                if (me.LastCorrection > 2) off++;
                worst = MathF.Max(worst, me.LastCorrection);
            }
        }
        output.WriteLine($"延遲 {delay} 掉包 {loss:P0}：{samples} 格裡修正超過 2px 的 {off} 格（{off / (double)samples:P2}），最大 {worst:F1}px，被沖著走 {rides} 格");
        Assert.True(rides > 200, $"沒什麼人被沖上去：{rides}");
        Assert.True(off / (double)samples <= limit, $"{off}/{samples}");
    }

    /// <summary>水底場地的泉口上方平常也是水；沒在噴的時候走進去，不會像掉進看不見的空洞。</summary>
    [Fact]
    public void Quiet_geysers_under_water_are_water()
    {
        var map = new ArenaMap("水底", ["#######", .. Enumerable.Repeat("#ww!ww#", 12), "#######"]);
        Assert.True(map.Sunken);
        MotionState Fall(int column)
        {
            MotionState s = new() { Pos = new((column + .5f) * ArenaMap.TileSize, 4 * ArenaMap.TileSize) };
            for (int i = 0; i < 40; i++) PlayerMotion.Step(ref s, Buttons.None, map, i);
            return s;
        }
        Assert.Equal(Fall(2).Pos.Y, Fall(3).Pos.Y);
        // 露天的場地不受影響
        Assert.False(new ArenaMap("池子", ["#######", "#.....#", .. Enumerable.Repeat("#ww!ww#", 12), "#######"]).WaterAt(3, 5));
    }
}
