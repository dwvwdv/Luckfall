using System.IO.Compression;

namespace Luckfall.Shared;

/// <summary>
/// 錄下整局，之後可以從頭重看。內容就是連線時的那幾種封包加上長度，一格接一格，整份壓縮；
/// 五分鐘約 1 MB。封包格式跟著 <see cref="Wire.Version"/>，換版後讀不出來就當作沒有。
/// </summary>
public sealed class MatchTape
{
    /// <summary>最長的對局也遠低於這個數，檔案壞掉時不會一直讀下去。</summary>
    private const int MaxFrames = 20 * 60 * MatchConfig.TickRate;

    /// <summary>重看的一格。</summary>
    public sealed record Frame(MatchSnapshot State, GameEvent[] Events, Shout[] Said, PlayerCard[] Cards);

    public required MatchStartInfo Info { get; init; }
    public required Weather Sky { get; init; }
    public required IReadOnlyList<Frame> Frames { get; init; }

    /// <summary>邊打邊錄，隨錄隨壓，不佔多少記憶體。</summary>
    public sealed class Recorder
    {
        private readonly MemoryStream _file = new();
        private readonly DeflateStream _zip;
        private readonly BinaryWriter _to;
        private PlayerCard[] _cards;

        public Recorder(MatchStartInfo info, Weather sky)
        {
            _cards = info.Cards;
            _file.WriteByte(Wire.Version);
            _to = new(_zip = new(_file, CompressionLevel.Optimal, leaveOpen: true));
            _to.Write((byte)sky);
            Put(Wire.MatchStart(info));
        }

        public void Add(MatchSnapshot state, IReadOnlyList<GameEvent> events, IReadOnlyList<Shout> said, PlayerCard[] cards)
        {
            if (!cards.AsSpan().SequenceEqual(_cards)) Put(Wire.Roster(_cards = cards));
            if (events.Count > 0) Put(Wire.Events(state.Tick, events));
            foreach (Shout s in said) Put(Wire.Said(s));
            // 自己的技能冷卻寫在移動狀態裡，其他欄位重看時用不到
            Put(Wire.Snapshot(state, 0, new() { SkillCooldown = (ushort)state.SkillCooldown }));
        }

        private void Put(byte[] packet)
        {
            _to.Write7BitEncodedInt(packet.Length);
            _to.Write(packet);
        }

        /// <summary>錄完了，之後不能再加。</summary>
        public byte[] Finish()
        {
            _to.Dispose();
            return _file.ToArray();
        }
    }

    /// <returns>別的版本錄的、檔案壞掉或一格都沒有時是 null。</returns>
    public static MatchTape? Load(byte[] file)
    {
        if (file.Length == 0 || file[0] != Wire.Version) return null;
        try
        {
            using var r = new BinaryReader(new DeflateStream(new MemoryStream(file, 1, file.Length - 1), CompressionMode.Decompress));
            byte sky = r.ReadByte();
            if (!Enum.IsDefined((Weather)sky)) return null;
            var (kind, body) = Next(r);
            if (kind != MessageKind.MatchStart) return null;
            MatchStartInfo info = Wire.ReadMatchStart(body);
            PlayerCard[] cards = info.Cards;
            var frames = new List<Frame>();
            GameEvent[] events = [];
            var said = new List<Shout>();
            // 打到一半就壞掉的檔案，前面好的部分照樣看得到
            while (frames.Count < MaxFrames)
            {
                try { (kind, body) = Next(r); }
                catch (Exception e) when (e is IOException or InvalidDataException) { break; }
                switch (kind)
                {
                    case MessageKind.Roster:
                        PlayerCard[] now = Wire.ReadRoster(body);
                        if (now.Length != cards.Length) return null;
                        cards = now;
                        break;
                    case MessageKind.Events: events = Wire.ReadEvents(body).Events; break;
                    case MessageKind.Said:
                        if (Wire.ReadSaid(body) is var shout && shout.PlayerId < cards.Length) said.Add(shout);
                        break;
                    case MessageKind.Snapshot:
                        frames.Add(new(Wire.ReadSnapshot(body, cards).State, events, [.. said], cards));
                        events = [];
                        said.Clear();
                        break;
                }
            }
            return frames.Count == 0 ? null : new() { Info = info, Sky = (Weather)sky, Frames = frames };
        }
        catch (Exception e) when (e is IOException or InvalidDataException or FormatException) { return null; }
    }

    /// <summary>某個玩家在這一局裡炸中別人的每一格（不含炸到自己）。</summary>
    public int[] BlastsOf(int playerId) => [.. Enumerable.Range(0, Frames.Count)
        .Where(i => Frames[i].Events.Any(e => e.Kind == EventKind.PlayerHit && e.OtherId == playerId && e.PlayerId != playerId))];

    /// <summary>單格前後步進後的格數，超出頭尾時停在邊界。</summary>
    public static int Step(int at, int count, int delta) => count <= 0 ? 0 : Math.Clamp(at + delta, 0, count - 1);

    /// <summary>從目前這一格往後找下一次炸中前的起跳格；後面沒有時繞回第一次，完全沒炸中則回傳 -1。</summary>
    public static int NextBlast(IReadOnlyList<int> blasts, int at, int lead)
    {
        if (blasts.Count == 0) return -1;
        int from = at + lead + 1;
        foreach (int hit in blasts)
            if (hit >= from) return Math.Max(0, hit - lead);
        return Math.Max(0, blasts[0] - lead);
    }

    /// <summary>從目前這一格往前找上一次炸中前的起跳格；前面沒有時繞回最後一次，完全沒炸中則回傳 -1。</summary>
    public static int PrevBlast(IReadOnlyList<int> blasts, int at, int lead)
    {
        if (blasts.Count == 0) return -1;
        // 正在等著看的那一炸（起跳格已過、還沒炸到）不算「上一炸」；
        // 兩炸隔不到 lead 時起跳格會落在前一炸之前，所以要比起跳格，不能比炸中的那一格
        int current = -1;
        for (int i = blasts.Count - 1; i >= 0 && current < 0; i--)
            if (Math.Max(0, blasts[i] - lead) <= at && at <= blasts[i]) current = i;
        for (int i = blasts.Count - 1; i >= 0; i--)
            if (i != current && Math.Max(0, blasts[i] - lead) < at) return Math.Max(0, blasts[i] - lead);
        return Math.Max(0, blasts[^1] - lead);
    }

    private static (MessageKind Kind, BinaryReader Body) Next(BinaryReader r)
    {
        int size = r.Read7BitEncodedInt();
        if (size is <= 0 or > 64 * 1024) throw new InvalidDataException("封包長度不合法");
        byte[] packet = r.ReadBytes(size);
        if (packet.Length != size) throw new EndOfStreamException();
        return Wire.Open(packet);
    }
}
