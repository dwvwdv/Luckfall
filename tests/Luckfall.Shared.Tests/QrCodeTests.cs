using Luckfall.Client;

namespace Luckfall.Shared.Tests;

public class QrCodeTests
{
    // 正確答案由 Python 的 qrcode 8 產生，一列一個十六進位數，最左邊是最高位
    [Theory]
    [InlineData("https://play.example.com/#AB3D", "1FDE87F/1055141/174DE5D/1741E5D/175545D/105C541/1FD557F/1A000/1CDB3F3/1EB136B/1FFEB3D/1014408/E4F441/A15B63/19CA2CD/4AA1B8/1AD33F2/1A111/1FC6551/1053711/17453F0/174A996/175603B/1059570/1FD9349")]
    [InlineData("來玩奪運：福運@http://203.0.113.5:7350", "1FCE947F/10431441/174E645D/1756C95D/1755415D/104C8141/1FD5557F/97600/18ED8A18/F34F12C/136BE36D/159604C5/1AEC63BD/71D60CC/1AF06777/9352550/18718ED5/1214EB87/1F496496/168A274C/17EBBFF4/193D1C/1FD5E959/10594116/174665F8/17436DC9/1744AAEA/105030C1/1FD4BD44")]
    public void Matches_a_known_encoder(string text, string rows)
    {
        bool[,] q = QrCode.Make(text)!;
        Assert.Equal(rows, string.Join('/', Enumerable.Range(0, q.GetLength(0)).Select(y =>
            Enumerable.Range(0, q.GetLength(1)).Aggregate(0L, (n, x) => n << 1 | (q[y, x] ? 1L : 0)).ToString("X"))));
    }

    [Theory]
    [InlineData(17, 21)]
    [InlineData(18, 25)]
    [InlineData(106, 37)]
    public void Uses_the_smallest_size_that_fits(int length, int size) => Assert.Equal(size, QrCode.Make(new string('a', length))!.GetLength(0));

    [Fact]
    public void Too_long_gives_nothing() => Assert.Null(QrCode.Make(new string('a', 107)));
}
