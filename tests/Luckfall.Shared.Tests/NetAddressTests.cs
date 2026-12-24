using Luckfall.Shared;

namespace Luckfall.Tests;

public class NetAddressTests
{
    [Theory]
    [InlineData("8.8.8.8", true, false)]
    [InlineData("172.32.0.1", true, false)]
    [InlineData("192.168.1.5", false, true)]
    [InlineData("10.0.0.2", false, true)]
    [InlineData("172.31.9.9", false, true)]
    [InlineData("100.64.0.1", false, false)]
    [InlineData("127.0.0.1", false, false)]
    [InlineData("169.254.1.1", false, false)]
    [InlineData("0.0.0.0", false, false)]
    [InlineData("::1", false, false)]
    [InlineData("8", false, false)]
    [InlineData("", false, false)]
    public void Knows_who_can_reach_an_address(string address, bool isPublic, bool isLan) =>
        Assert.Equal((isPublic, isLan), (NetAddress.IsPublic(address), NetAddress.IsLan(address)));

    [Theory]
    [InlineData("1.2.3.4", "1.2.3.4", 7777)]
    [InlineData(" 1.2.3.4:8000 ", "1.2.3.4", 8000)]
    [InlineData("1.2.3.4：8000", "1.2.3.4", 8000)]
    [InlineData("play.example.com:99999", "play.example.com:99999", 7777)]
    [InlineData("fe80::1", "fe80::1", 7777)]
    public void Reads_pasted_addresses(string text, string host, int port) =>
        Assert.Equal((host, port), NetAddress.Parse(text, 7777));
}
