using System.Diagnostics;
using Luckfall.Shared;

// 壓測：每間房 8 名「真人」連線，各自亂按，量伺服器每個 tick 的耗時與流量。
// 只含規則、房間與編碼，不含 ENet 與真實網路。用法：dotnet run -c Release --project tools/LoadTest -- 10 20 50
// 前面加特別玩法的編號可以只量那一種，例如 -- twist=8 50
const int Seconds = 60;
Twist twist = args.FirstOrDefault(a => a.StartsWith("twist=")) is { } chosen ? Enum.Parse<Twist>(chosen[6..]) : Twist.None;
args = [.. args.Where(a => !a.StartsWith("twist="))];
if (twist != Twist.None) Console.WriteLine($"玩法：{Twists.All[(int)twist].Name}");
Console.WriteLine($"{Environment.ProcessorCount} 核心；每 tick 預算 {1000 / MatchConfig.TickRate} ms；模擬 {Seconds} 秒");
Console.WriteLine("房間  玩家   平均ms   p95ms   p99ms   最大ms  單核占用  每人下行KB/s  記憶體MB");
foreach (int rooms in args.Length > 0 ? args.Select(int.Parse) : [10, 20, 50])
{
    long bytes = 0;
    int joined = 0;
    var directory = new RoomDirectory(new() { Match = twist.Apply(new() { CountdownTicks = 1 }) }, rooms, 1)
    {
        Send = (_, packet, _) =>
        {
            bytes += packet.Length;
            if (packet[0] == (byte)MessageKind.MatchStart) joined++;
        },
        Kick = _ => { },
    };
    int players = rooms * MatchSim.MaxPlayers;
    for (int c = 0; c < players; c++)
    {
        directory.Connected(c);
        directory.Receive(c, Wire.Hello($"P{c}", 0, (Profession)(c % Professions.All.Count), $"R{c / MatchSim.MaxPlayers}"));
    }
    for (int c = 0; c < players; c++) directory.Receive(c, Wire.Ready(true));
    for (int i = 0; i < 10; i++) directory.Tick();
    if (joined != players) throw new InvalidOperationException($"只有 {joined}/{players} 人開局");

    var random = new Random(1);
    var held = new Buttons[players];
    var times = new List<double>();
    bytes = 0;
    for (uint tick = 1; tick <= Seconds * MatchConfig.TickRate; tick++)
    {
        var packets = new byte[players][];
        for (int c = 0; c < players; c++)
        {
            if (random.Next(8) == 0) held[c] = (Buttons)random.Next(128);
            packets[c] = Wire.Input(tick, [.. Enumerable.Repeat(held[c], Wire.InputRedundancy)]);
        }
        long start = Stopwatch.GetTimestamp();
        for (int c = 0; c < players; c++) directory.Receive(c, packets[c]);
        directory.Tick();
        times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
    }
    times.Sort();
    double At(double q) => times[(int)(q * (times.Count - 1))];
    Console.WriteLine($"{rooms,4} {players,5} {times.Average(),8:F2} {At(.95),7:F2} {At(.99),7:F2} {times[^1],8:F2} " +
        $"{times.Average() * MatchConfig.TickRate / 10,8:F1}% {bytes / 1024.0 / players / Seconds,12:F1} {Process.GetCurrentProcess().WorkingSet64 >> 20,9}");
}
