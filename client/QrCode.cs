using System.Text;

namespace Luckfall.Client;

/// <summary>把一小段文字排成 QR 碼。只做邀請用得到的：位元組模式、容錯 L、1 到 5 版（整段放得進一個糾錯區塊）。</summary>
public static class QrCode
{
    /// <summary>各版的資料與糾錯碼字數，糾錯多項式的次數就是後者。</summary>
    private static readonly (int Data, int Ecc)[] Versions = [(19, 7), (34, 10), (55, 15), (80, 20), (108, 26)];
    private const int FormatMask = 0x5412;

    /// <returns>[y, x] 為真是深色，不含四周的留白；太長放不下時回傳 null。</returns>
    public static bool[,]? Make(string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        // 模式 4 位元加長度 8 位元，剛好讓內容整段錯開半個位元組
        int version = Array.FindIndex(Versions, v => bytes.Length + 2 <= v.Data);
        if (version < 0) return null;
        byte[] all = Encode(bytes, Versions[version]);

        int size = 21 + version * 4;
        var fixedPart = new bool[size, size];
        var dark = new bool[size, size];
        Frame(dark, fixedPart, version == 0 ? 0 : size - 7);
        Fill(dark, fixedPart, all);
        return Enumerable.Range(0, 8).Select(m => Masked(dark, fixedPart, m)).MinBy(Penalty);
    }

    private static byte[] Encode(byte[] bytes, (int Data, int Ecc) v)
    {
        var all = new byte[v.Data + v.Ecc];
        all[0] = (byte)(0x40 | bytes.Length >> 4);
        all[1] = (byte)(bytes.Length << 4);
        for (int i = 0; i < bytes.Length; i++)
        {
            all[i + 1] |= (byte)(bytes[i] >> 4);
            all[i + 2] = (byte)(bytes[i] << 4);
        }
        for (int i = bytes.Length + 2, n = 0; i < v.Data; i++, n++) all[i] = (byte)(n % 2 == 0 ? 0xEC : 0x11);

        // 里德－所羅門：生成多項式的根是 2 的 0 到 Ecc-1 次方，最高次項的係數 1 省略不存
        var generator = new byte[v.Ecc];
        generator[^1] = 1;
        for (int i = 0, root = 1; i < v.Ecc; i++, root = Times(root, 2))
            for (int j = 0; j < v.Ecc; j++) generator[j] = (byte)(Times(generator[j], root) ^ (j + 1 < v.Ecc ? generator[j + 1] : 0));
        Span<byte> rest = all.AsSpan(v.Data);
        for (int i = 0; i < v.Data; i++)
        {
            int factor = all[i] ^ rest[0];
            rest[1..].CopyTo(rest);
            rest[^1] = 0;
            for (int j = 0; j < v.Ecc; j++) rest[j] ^= Times(generator[j], factor);
        }
        return all;
    }

    /// <summary>GF(256) 的乘法，模 x^8+x^4+x^3+x^2+1。</summary>
    private static byte Times(int a, int b)
    {
        int product = 0;
        for (int i = 7; i >= 0; i--) product = product << 1 ^ (product >> 7) * 0x11D ^ (b >> i & 1) * a;
        return (byte)product;
    }

    /// <summary>三個角的定位方塊、右下的校正方塊與虛線，並保留格式資訊的位置。</summary>
    private static void Frame(bool[,] dark, bool[,] fixedPart, int align)
    {
        int size = dark.GetLength(0);
        void Put(int x, int y, bool on) => (dark[y, x], fixedPart[y, x]) = (on, true);
        void Square(int cx, int cy, int reach, Func<int, bool> on)
        {
            for (int y = Math.Max(0, cy - reach); y <= Math.Min(size - 1, cy + reach); y++)
                for (int x = Math.Max(0, cx - reach); x <= Math.Min(size - 1, cx + reach); x++) Put(x, y, on(Math.Max(Math.Abs(x - cx), Math.Abs(y - cy))));
        }
        for (int i = 0; i < size; i++) { Put(6, i, i % 2 == 0); Put(i, 6, i % 2 == 0); }
        foreach (var (x, y) in ((int, int)[])[(3, 3), (size - 4, 3), (3, size - 4)]) Square(x, y, 4, d => d is not (2 or 4));
        if (align > 0) Square(align, align, 2, d => d != 1);
        for (int i = 0; i < 9; i++) if (i != 6) { fixedPart[8, i] = fixedPart[i, 8] = true; }
        for (int i = 0; i < 8; i++) fixedPart[8, size - 1 - i] = fixedPart[size - 1 - i, 8] = true;
        dark[size - 8, 8] = true;
    }

    /// <summary>從右下角開始，兩欄一組上下來回填。</summary>
    private static void Fill(bool[,] dark, bool[,] fixedPart, byte[] all)
    {
        int size = dark.GetLength(0), bit = 0;
        for (int right = size - 1; right > 0; right -= 2)
        {
            if (right == 6) right--;
            bool up = (right + 1 & 2) == 0;
            for (int step = 0; step < size; step++)
                for (int x = right; x > right - 2; x--)
                {
                    int y = up ? size - 1 - step : step;
                    if (fixedPart[y, x]) continue;
                    dark[y, x] = bit < all.Length * 8 && (all[bit >> 3] >> 7 - (bit & 7) & 1) != 0;
                    bit++;
                }
        }
    }

    private static bool[,] Masked(bool[,] dark, bool[,] fixedPart, int mask)
    {
        int size = dark.GetLength(0);
        var result = (bool[,])dark.Clone();
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                if (!fixedPart[y, x]) result[y, x] ^= mask switch
                {
                    0 => (x + y) % 2,
                    1 => y % 2,
                    2 => x % 3,
                    3 => (x + y) % 3,
                    4 => (x / 3 + y / 2) % 2,
                    5 => x * y % 2 + x * y % 3,
                    6 => (x * y % 2 + x * y % 3) % 2,
                    _ => ((x + y) % 2 + x * y % 3) % 2,
                } == 0;

        // 容錯 L 的代號是 1，後面接 BCH 糾錯
        int info = 1 << 3 | mask, rest = info;
        for (int i = 0; i < 10; i++) rest = rest << 1 ^ (rest >> 9) * 0x537;
        int bits = (info << 10 | rest) ^ FormatMask;
        for (int i = 0; i < 15; i++)
        {
            bool on = (bits >> i & 1) != 0;
            result[i < 6 ? i : i < 8 ? i + 1 : size - 15 + i, 8] = on;
            result[8, i < 8 ? size - 1 - i : i == 8 ? 7 : 14 - i] = on;
        }
        return result;
    }

    /// <summary>規格的扣分方式，挑出最不會讓相機看錯的遮罩：連續同色、2x2 同色、像定位方塊的花樣、深淺不均。</summary>
    private static int Penalty(bool[,] q)
    {
        int size = q.GetLength(0), score = 0, count = 0;
        foreach (bool turned in (bool[])[false, true])
            for (int a = 0; a < size; a++)
            {
                int run = 0, last = 0;
                for (int b = 0; b < size; b++)
                {
                    bool on = turned ? q[b, a] : q[a, b];
                    run = b > 0 && on == ((last & 1) != 0) ? run + 1 : 1;
                    if (run == 5) score += 3; else if (run > 5) score++;
                    last = (last << 1 | (on ? 1 : 0)) & 0x7FF;
                    if (b >= 10 && last is 0b10111010000 or 0b00001011101) score += 40;
                }
            }
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                if (q[y, x]) count++;
                if (x > 0 && y > 0 && q[y, x] == q[y - 1, x] && q[y, x] == q[y, x - 1] && q[y, x] == q[y - 1, x - 1]) score += 3;
            }
        return score + Math.Abs(count * 20 - size * size * 10) / (size * size) * 10;
    }
}
