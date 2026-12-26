using Luckfall.Shared;
using Xunit.Abstractions;

namespace Luckfall.Tests;

public class CloudTests(ITestOutputHelper output)
{
    /// <summary>第 8 列是先散的那一層，第 12 列是後散的。</summary>
    private const int Upper = 8, Lower = 12, Solid = Cloud.Period - Cloud.GoneTicks;
    private static readonly ArenaMap Map = new("雲",
    [
        "##########",
        .. Enumerable.Repeat("#........#", Upper - 1),
        "#********#",
        .. Enumerable.Repeat("#........#", Lower - Upper - 1),
        "#********#",
        .. Enumerable.Repeat("#........#", 4),
        "##########",
    ]);

    [Fact]
    public void Storeys_take_turns_to_vanish()
    {
        Assert.False(Cloud.Gone(-1, Upper));
        int[] beat = [.. Enumerable.Range(0, Cloud.Period * 2)];
        Assert.Equal(Cloud.GoneTicks * 2, beat.Count(t => Cloud.Gone(t, Upper)));
        Assert.Equal(Cloud.GoneTicks * 2, beat.Count(t => Cloud.Gone(t, Lower)));
        Assert.DoesNotContain(beat, t => Cloud.Gone(t, Upper) && Cloud.Gone(t, Lower));
        Assert.False(Cloud.Gone(Solid - 1, Upper));
        Assert.True(Cloud.Gone(Solid, Upper));
        Assert.False(Cloud.Gone(Cloud.Period, Upper));
        Assert.Equal(Cloud.WarnTicks * 2, beat.Count(t => Cloud.Fraying(t, Upper)));
        Assert.True(Cloud.Fraying(Solid - 1, Upper));
    }

    [Fact]
    public void People_fall_through_and_the_next_storey_catches_them()
    {
        var s = new MotionState { Pos = new(5 * 16, Upper * 16), Facing = 1, OnGround = true };
        for (int t = 0; t < Solid; t++) PlayerMotion.Step(ref s, Buttons.None, Map, t);
        Assert.Equal(Upper * 16, s.Pos.Y);
        for (int t = Solid; t < Cloud.Period; t++) PlayerMotion.Step(ref s, Buttons.None, Map, t);
        Assert.True(s.OnGround);
        Assert.Equal(Lower * 16, s.Pos.Y);
    }

    /// <summary>聚回來時不會把剛好在那個高度的人往上頂，也不會卡住。</summary>
    [Fact]
    public void Gathering_clouds_do_not_grab_anyone()
    {
        for (int above = -20; above <= 30; above++)
        {
            var s = new MotionState { Pos = new(5 * 16, Upper * 16 + above), Facing = 1 };
            float last = s.Pos.Y;
            for (int t = Cloud.Period - 2; t < Cloud.Period + 40; t++)
            {
                PlayerMotion.Step(ref s, Buttons.None, Map, t);
                Assert.True(s.Pos.Y >= last - .01f, $"從 {above} 開始，第 {t} 格被往上推");
                last = s.Pos.Y;
            }
            Assert.True(s.OnGround);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Firecrackers_and_luck_fall_too(bool floats)
    {
        var b = new Body { Pos = new(5 * 16, Upper * 16 - 5) };
        for (int t = 0; t < Solid; t++) b.Step(Map, 5, .3f, floats, t);
        Assert.InRange(b.Pos.Y, Upper * 16 - 6, Upper * 16);
        for (int t = Solid; t < Cloud.Period; t++) b.Step(Map, 5, .3f, floats, t);
        Assert.InRange(b.Pos.Y, Lower * 16 - 6, Lower * 16);
    }

    [Fact]
    public void Nobody_starts_on_a_cloud()
    {
        ArenaDraft draft = ArenaDraft.Blank("雲");
        draft.Paint(6, 16, 12, 16, '*');
        Assert.Empty(ArenaCheck.Run(draft));
        Assert.Equal(draft.Rows, ArenaDraft.FromCode(draft.ToCode())!.Rows);
        draft.Paint(8, 15, 8, 15, 'P');
        Assert.Contains(ArenaCheck.Run(draft), p => p.Text.Contains("雲台"));
    }

    /// <summary>電腦在雲台多的場地不會站著發呆：等雲聚回來最多兩秒半，不該連續更久不動。</summary>
    [Theory]
    [InlineData(4)]
    [InlineData(8)]
    public void Bots_keep_moving(int players)
    {
        ArenaMap map = Maps.CloudSea;
        int worst = 0;
        for (ulong seed = 1; seed <= 6; seed++)
        {
            var sim = new MatchSim(map, [.. Enumerable.Range(0, players).Select(i => $"{i}")], seed, new() { MatchTicks = 120 * MatchConfig.TickRate });
            var nav = new NavGraph(sim.Map);
            BotBrain[] bots = [.. Enumerable.Range(0, players).Select(i => new BotBrain(i, nav, seed * 31 + (ulong)i))];
            var still = new int[players];
            var last = new Vec2[players];
            while (sim.Phase != MatchPhase.Finished)
            {
                sim.Step([.. bots.Select(b => b.Think(sim))]);
                if (sim.Phase != MatchPhase.Playing) continue;
                for (int i = 0; i < players; i++)
                {
                    still[i] = sim.Players[i].Motion.Pos.DistanceTo(last[i]) < 1 ? still[i] + 1 : 0;
                    last[i] = sim.Players[i].Motion.Pos;
                    worst = Math.Max(worst, still[i]);
                }
            }
        }
        output.WriteLine($"{players} 人最久 {worst / (double)MatchConfig.TickRate:F1} 秒沒動");
        Assert.True(worst < 8 * MatchConfig.TickRate, $"{worst}");
    }

    /// <summary>弱網下站在雲台上：散開的時間客戶端算得出來，不能一直被拉回。</summary>
    [Theory]
    [InlineData(1, 0, 0f, .001)]
    [InlineData(6, 2, .10f, .03)] // 單程約 200ms、10% 掉包
    public void Falling_is_predicted_on_a_bad_line(int delay, int jitter, float loss, double limit)
    {
        int index = Maps.All.IndexOf(Maps.CloudSea);
        var net = new FakeNetwork(new()
        {
            FillTo = 2, MapIndex = index, LobbyTicks = 5, Match = new() { CountdownTicks = 5, MatchTicks = 90 * MatchConfig.TickRate, BagTicksPerPlayer = 0 },
        });
        NetClient[] clients = [net.Join("甲").Client, net.Join("乙").Client];
        for (int i = 0; i < 60 && net.Host.Sim == null; i++) { net.Tick(); foreach (NetClient c in clients) c.Step(Buttons.None); }
        (net.Delay, net.Jitter, net.Loss) = (delay, jitter, loss);
        int samples = 0, off = 0, falls = 0;
        float worst = 0;
        var stood = new bool[2];
        while (net.Host.Sim is { Phase: not MatchPhase.Finished } sim)
        {
            net.Tick();
            foreach (NetClient me in clients)
            {
                MotionState at = sim.Players[me.LocalId].Motion;
                // 走到最近的雲台中間等，掉到地上就再跳上去
                float to = new[] { 11, 33 }.Select(x => x * 16f - at.Pos.X).MinBy(MathF.Abs);
                bool under = (at.Pos.Y > 21 * 16 || at.Vel.Y < 0) && MathF.Abs(to) < 24 && sim.Tick % 40 < 30;
                me.Step((to > 6 ? Buttons.Right : to < -6 ? Buttons.Left : Buttons.None) | (under ? Buttons.Jump : Buttons.None));
                bool cloud = at.OnGround && sim.Map.CloudAt(ArenaMap.ToTile(at.Pos.X), ArenaMap.ToTile(at.Pos.Y + 1));
                if (stood[me.LocalId] && !at.OnGround && at.Vel.Y > 0 && Cloud.Gone(sim.Tick, ArenaMap.ToTile(at.Pos.Y - 1) + 1)) falls++;
                stood[me.LocalId] = cloud;
                if (sim.Tick < 90 || me.Current is not { Phase: MatchPhase.Playing } || sim.Players[me.LocalId].Stunned) continue;
                samples++;
                if (me.LastCorrection > 2) off++;
                worst = MathF.Max(worst, me.LastCorrection);
            }
        }
        output.WriteLine($"延遲 {delay} 掉包 {loss:P0}：{samples} 格裡修正超過 2px 的 {off} 格（{off / (double)samples:P2}），最大 {worst:F1}px，從雲台掉下 {falls} 次");
        Assert.True(falls > 5, $"沒什麼人掉下去：{falls}");
        Assert.True(off / (double)samples <= limit, $"{off}/{samples}");
    }
}
