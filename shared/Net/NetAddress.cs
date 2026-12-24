using System.Net;
using System.Net.Sockets;

namespace Luckfall.Shared;

/// <summary>判斷位址誰連得到，以及解析玩家輸入的位址。</summary>
public static class NetAddress
{
    private static byte[]? V4(string text) =>
        IPAddress.TryParse(text, out IPAddress? ip) && ip.AddressFamily == AddressFamily.InterNetwork && text.Count(c => c == '.') == 3 ? ip.GetAddressBytes() : null;

    /// <summary>家用網路的內部位址。</summary>
    public static bool IsLan(string address) => V4(address) is { } b &&
        (b[0] == 10 || b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] is >= 16 and < 32);

    /// <summary>100.64.0.0/10：電信商共用位址，也是 Tailscale 給每台電腦的位址。</summary>
    public static bool IsShared(string address) => V4(address) is { } b && b[0] == 100 && b[1] is >= 64 and < 128;

    /// <summary>網際網路上的人連得到。</summary>
    public static bool IsPublic(string address) => V4(address) is { } b && !IsLan(address) && !IsShared(address) &&
        b[0] is not (0 or 127 or >= 224) && !(b[0] == 169 && b[1] == 254) && !(b[0] == 192 && b[1] == 0 && b[2] == 0);

    /// <summary>玩家輸入「位址」或「位址:埠」；埠不合理時視為整段都是位址。</summary>
    public static (string Host, int Port) Parse(string text, int defaultPort)
    {
        // 從聊天軟體貼上常會帶到空白與全形冒號
        text = text.Trim().Replace('：', ':');
        int colon = text.IndexOf(':');
        return colon > 0 && colon == text.LastIndexOf(':') && int.TryParse(text[(colon + 1)..], out int port) && port is > 0 and < 65536
            ? (text[..colon].Trim(), port) : (text, defaultPort);
    }
}
