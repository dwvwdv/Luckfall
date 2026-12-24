using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>開房期間用 UPnP 請家用路由器把遊戲的 UDP 埠轉到這台電腦，讓外網的朋友連得進來；關房時收回。</summary>
public partial class PortMapper(int port) : Node
{
    /// <summary>有期限的轉發，遊戲沒有正常關閉時路由器也會自己收回。</summary>
    private const int LeaseSeconds = 4 * 3600;
    private readonly Lock _gate = new();
    private UpnpDevice? _router;
    private bool _closed;

    public PortMapper() : this(0) { }

    /// <summary>給房主看的說明，可以直接轉告朋友。</summary>
    public string Status { get; private set; } = "正在請路由器開放外網連線……";

    // 搜尋路由器要好幾秒，不能卡住畫面
    public override void _Ready() => Task.Run(() => Status = Open());

    private string Open()
    {
        string manual = $"請手動轉發 UDP {port}，或和朋友改用 Tailscale";
        using var upnp = new Upnp();
        const string noAddress = "你的網路沒有獨立的外網位址，朋友連不進來。可以和朋友改用 Tailscale";
        upnp.Discover();
        UpnpDevice[] found = [.. Enumerable.Range(0, upnp.GetDeviceCount()).Select(upnp.GetDevice)];
        if (found.FirstOrDefault(d => d.IsValidGateway()) is not { } router)
            // 找得到路由器但它自己拿到的不是公開位址時，Godot 會標成 Disconnected
            return found.Any(d => d.IgdStatus == UpnpDevice.IgdStatusEnum.Disconnected) ? noAddress : $"路由器不支援自動開放（UPnP）。{manual}";
        string address = router.QueryExternalAddress();
        // 上面還有一層路由器或電信商，轉發了也沒有用
        if (address != "" && !NetAddress.IsPublic(address)) return noAddress;
        lock (_gate)
        {
            if (_closed) return "";
            // 有些路由器只接受永久轉發
            if (Add(router, LeaseSeconds) != Upnp.UpnpResult.Success && Add(router, 0) != Upnp.UpnpResult.Success)
                return $"路由器拒絕自動開放。{manual}";
            _router = router;
        }
        GD.Print($"[upnp] 已轉發 UDP {port}，外網位址 {address}");
        return address == "" ? $"已開放外網連線，但查不到外網位址。請上網搜尋「我的 IP」，再告訴朋友"
            : $"外網的朋友請在「連線對戰」的位址輸入 {address}{(port == Luckfall.Server.ServerNode.DefaultPort ? "" : $":{port}")}";
    }

    private Upnp.UpnpResult Add(UpnpDevice router, int seconds) => (Upnp.UpnpResult)router.AddPortMapping(port, port, "Luckfall", "UDP", seconds);

    public override void _ExitTree()
    {
        // 等一下下讓路由器收到，遊戲關閉時才不會留著；路由器沒回應也不拖住畫面太久
        Task.Run(() =>
        {
            lock (_gate)
            {
                _closed = true;
                _router?.DeletePortMapping(port, "UDP");
                _router = null;
            }
        }).Wait(1000);
    }
}
