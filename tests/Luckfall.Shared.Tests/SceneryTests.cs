using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.CompilerServices;

namespace Luckfall.Shared.Tests;

/// <summary>擺飾圖集（assets/props/scenery.png）：溫泉的掛飾曾經貼成別件東西的複製品，浮在空中好幾版沒人發現。</summary>
public class SceneryTests
{
    private const int Cell = 32;

    [Fact]
    public void No_two_props_share_the_same_picture()
    {
        (int width, int height, byte[] pixels) = Read(Path.Combine(Root(), "assets", "props", "scenery.png"));
        var seen = new Dictionary<string, int>();
        for (int i = 0; i < width / Cell * (height / Cell); i++)
        {
            var cell = new byte[Cell * Cell * 4];
            for (int y = 0; y < Cell; y++)
                Array.Copy(pixels, ((i / (width / Cell) * Cell + y) * width + i % (width / Cell) * Cell) * 4, cell, y * Cell * 4, Cell * 4);
            if (cell.All(b => b == 0)) continue; // 最後一列還沒用到的格子
            string key = Convert.ToHexString(cell);
            Assert.False(seen.TryGetValue(key, out int first), $"第 {i} 格和第 {first} 格是同一張圖");
            seen[key] = i;
        }
        Assert.True(seen.Count > 100);
    }

    private static string Root([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    /// <summary>只讀得懂 8 位元 RGBA、沒有交錯的 PNG，圖集就是這一種。</summary>
    private static (int Width, int Height, byte[] Pixels) Read(string path)
    {
        byte[] file = File.ReadAllBytes(path);
        int width = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(16)), height = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(20));
        Assert.Equal([8, 6, 0, 0, 0], file[24..29]);

        using var packed = new MemoryStream();
        for (int at = 8; at < file.Length;)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(at));
            if (file.AsSpan(at + 4, 4).SequenceEqual("IDAT"u8)) packed.Write(file, at + 8, length);
            at += length + 12;
        }
        packed.Position = 0;
        using var data = new ZLibStream(packed, CompressionMode.Decompress);

        int row = width * 4;
        var pixels = new byte[row * height];
        for (int y = 0; y < height; y++)
        {
            int filter = data.ReadByte();
            data.ReadExactly(pixels, y * row, row);
            for (int x = 0; x < row; x++)
            {
                int left = x >= 4 ? pixels[y * row + x - 4] : 0, up = y > 0 ? pixels[(y - 1) * row + x] : 0;
                int corner = x >= 4 && y > 0 ? pixels[(y - 1) * row + x - 4] : 0;
                pixels[y * row + x] += (byte)(filter switch { 0 => 0, 1 => left, 2 => up, 3 => (left + up) / 2, 4 => Paeth(left, up, corner), _ => throw new InvalidDataException() });
            }
        }
        // 全透明的像素不管底下存了什麼顏色
        for (int i = 0; i < pixels.Length; i += 4)
            if (pixels[i + 3] == 0) pixels.AsSpan(i, 4).Clear();
        return (width, height, pixels);
    }

    private static int Paeth(int left, int up, int corner)
    {
        int p = left + up - corner, a = Math.Abs(p - left), b = Math.Abs(p - up), c = Math.Abs(p - corner);
        return a <= b && a <= c ? left : b <= c ? up : corner;
    }
}
