namespace Luckfall.Client;

/// <summary>把一連串畫面編成會循環播放的 GIF。整段共用一組顏色，和上一格相同的像素不重寫，檔案才小。</summary>
public sealed class Gif(int width, int height)
{
    /// <summary>顏色表的最後一格留給「和上一格一樣」。</summary>
    private const int Same = 255;
    private readonly List<(ushort[] Pixels, int Hundredths)> _frames = [];

    public int Count => _frames.Count;

    /// <param name="rgb">由左上開始、每個像素三個位元組。</param>
    /// <param name="hundredths">停留百分之幾秒。</param>
    public void Add(ReadOnlySpan<byte> rgb, int hundredths)
    {
        // 存成 16 位元色，一百多格也只占幾十 MB
        var pixels = new ushort[width * height];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = (ushort)(rgb[i * 3] >> 3 << 11 | rgb[i * 3 + 1] >> 2 << 5 | rgb[i * 3 + 2] >> 3);
        _frames.Add((pixels, hundredths));
    }

    public void Write(Stream to)
    {
        (byte[] table, byte[] index) = Palette();
        using var file = new BinaryWriter(to, System.Text.Encoding.ASCII, true);
        file.Write("GIF89a"u8);
        file.Write((ushort)width);
        file.Write((ushort)height);
        file.Write([0xF7, 0, 0]);
        file.Write(table);
        // 一直循環播放
        file.Write([0x21, 0xFF, 11]);
        file.Write("NETSCAPE2.0"u8);
        file.Write([3, 1, 0, 0, 0]);
        var packer = new Packer(file);
        var shown = new byte[width * height];
        for (int f = 0; f < _frames.Count; f++)
        {
            var (pixels, wait) = _frames[f];
            (int left, int top, int right, int bottom) = f == 0 ? (0, 0, width, height) : (width, height, 0, 0);
            if (f > 0)
                for (int i = 0; i < pixels.Length; i++)
                    if (index[pixels[i]] != shown[i])
                    {
                        int x = i % width, y = i / width;
                        (left, right, top, bottom) = (Math.Min(left, x), Math.Max(right, x + 1), Math.Min(top, y), Math.Max(bottom, y + 1));
                    }
            // 完全沒變也要有一格，時間才對
            if (right <= left) (left, top, right, bottom) = (0, 0, 1, 1);
            file.Write([0x21, 0xF9, 4, (byte)(1 << 2 | (f > 0 ? 1 : 0))]);
            file.Write((ushort)wait);
            file.Write([Same, 0, 0x2C]);
            foreach (int n in (int[])[left, top, right - left, bottom - top]) file.Write((ushort)n);
            file.Write((byte)0);
            packer.Begin();
            for (int y = top; y < bottom; y++)
                for (int x = left; x < right; x++)
                {
                    int i = y * width + x;
                    byte color = index[pixels[i]];
                    packer.Put(f > 0 && color == shown[i] ? Same : color);
                    shown[i] = color;
                }
            packer.End();
        }
        file.Write((byte)0x3B);
    }

    /// <summary>中位切割：把用到的顏色分成 255 群，每群取平均。</summary>
    private (byte[] Table, byte[] Index) Palette()
    {
        var count = new int[1 << 16];
        foreach (var (pixels, _) in _frames) foreach (ushort p in pixels) count[p]++;
        int[] used = [.. Enumerable.Range(0, count.Length).Where(c => count[c] > 0)];
        // 開根號，面積小但顯眼的顏色（金幣、名字）才分得到格子
        double Weight(int c) => Math.Sqrt(count[c]);
        var boxes = new List<(int From, int To, double Spread, int Channel)> { Measure(0, used.Length) };
        while (boxes.Count < Same)
        {
            int most = 0;
            for (int i = 1; i < boxes.Count; i++) if (boxes[i].Spread > boxes[most].Spread) most = i;
            var (from, to, spread, channel) = boxes[most];
            if (spread <= 0) break;
            Array.Sort(used, from, to - from, Comparer<int>.Create((a, b) => Channel(a, channel) - Channel(b, channel)));
            double half = 0, sum = 0;
            for (int i = from; i < to; i++) half += Weight(used[i]) / 2;
            int cut = from;
            while (cut < to - 1 && sum < half) sum += Weight(used[cut++]);
            cut = Math.Max(cut, from + 1);
            boxes[most] = Measure(from, cut);
            boxes.Add(Measure(cut, to));
        }
        byte[] table = new byte[256 * 3], index = new byte[1 << 16];
        for (int b = 0; b < boxes.Count; b++)
        {
            double all = 0;
            var mean = new double[3];
            for (int i = boxes[b].From; i < boxes[b].To; i++)
            {
                index[used[i]] = (byte)b;
                all += Weight(used[i]);
                for (int c = 0; c < 3; c++) mean[c] += Channel(used[i], c) * Weight(used[i]);
            }
            for (int c = 0; c < 3; c++) table[b * 3 + c] = (byte)Math.Round(mean[c] / all);
        }
        return (table, index);

        (int, int, double, int) Measure(int from, int to)
        {
            double worst = 0;
            int channel = 0;
            for (int c = 0; c < 3; c++)
            {
                double sum = 0, square = 0, all = 0;
                for (int i = from; i < to; i++)
                {
                    double w = Weight(used[i]), v = Channel(used[i], c);
                    (sum, square, all) = (sum + v * w, square + v * v * w, all + w);
                }
                double spread = square - sum * sum / all;
                if (spread > worst + 1e-6) (worst, channel) = (spread, c);
            }
            return (from, to, worst, channel);
        }
    }

    /// <summary>16 位元色的紅、綠或藍，換回 0 到 255。</summary>
    private static int Channel(int color, int channel) => channel switch
    {
        0 => (color >> 11) * 255 / 31,
        1 => (color >> 5 & 63) * 255 / 63,
        _ => (color & 31) * 255 / 31,
    };

    /// <summary>GIF 用的 LZW 壓縮，碼長 9 到 12 位元。</summary>
    private sealed class Packer(BinaryWriter file)
    {
        private const int Clear = 256, Stop = 257, Limit = 4096;
        /// <summary>前綴與下一個顏色對到的碼；高位元記是第幾輪寫的，清空字典時不必整張抹掉。</summary>
        private readonly int[] _codes = new int[Limit << 8];
        private readonly byte[] _block = new byte[255];
        private int _round, _next, _size, _prefix, _bits, _held, _filled;

        public void Begin()
        {
            file.Write((byte)8);
            (_bits, _held, _filled, _prefix) = (0, 0, 0, -1);
            _size = 9;
            Restart();
        }

        public void Put(int color)
        {
            if (_prefix < 0) { _prefix = color; return; }
            ref int slot = ref _codes[_prefix << 8 | color];
            if (slot >> 12 == _round) { _prefix = slot & Limit - 1; return; }
            Emit(_prefix);
            _prefix = color;
            if (_next == Limit) { Restart(); return; }
            slot = _round << 12 | _next;
            if (_next++ == 1 << _size) _size++;
        }

        public void End()
        {
            Emit(_prefix);
            Emit(Stop);
            if (_held > 0) Byte();
            Flush();
            file.Write((byte)0);
        }

        private void Restart()
        {
            Emit(Clear);
            _round++;
            (_next, _size) = (Stop + 1, 9);
        }

        private void Emit(int code)
        {
            _bits |= code << _held;
            for (_held += _size; _held >= 8; _held -= 8) Byte();
        }

        private void Byte()
        {
            _block[_filled++] = (byte)_bits;
            _bits >>= 8;
            if (_filled == _block.Length) Flush();
        }

        private void Flush()
        {
            if (_filled == 0) return;
            file.Write((byte)_filled);
            file.Write(_block, 0, _filled);
            _filled = 0;
        }
    }
}
