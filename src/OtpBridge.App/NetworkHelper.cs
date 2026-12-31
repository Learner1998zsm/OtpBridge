using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace OtpBridge.App;

public static class NetworkHelper
{
    private static readonly string[] VirtualAdapterKeywords =
    [
        "virtual", "hyper-v", "vmware", "vbox", "virtualbox", "wsl",
        "tailscale", "zerotier", "vpn", "tunnel", "bluetooth", "docker",
        "loopback", "tap", "safelink"
    ];

    public static IReadOnlyList<string> GetLanAddresses()
    {
        var candidates = new List<(string Ip, int Priority)>();
        try
        {
            foreach (var networkInterface in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (networkInterface.OperationalStatus != OperationalStatus.Up ||
                    networkInterface.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                {
                    continue;
                }

                var description = $"{networkInterface.Name} {networkInterface.Description}";
                if (VirtualAdapterKeywords.Any(keyword =>
                        description.Contains(keyword, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                var properties = networkInterface.GetIPProperties();
                var hasGateway = properties.GatewayAddresses.Any(gateway =>
                    gateway.Address.AddressFamily == AddressFamily.InterNetwork &&
                    !gateway.Address.Equals(IPAddress.Any));
                if (!hasGateway)
                {
                    continue;
                }

                var priority = networkInterface.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? 0 : 1;
                foreach (var unicast in properties.UnicastAddresses)
                {
                    if (unicast.Address.AddressFamily != AddressFamily.InterNetwork)
                    {
                        continue;
                    }

                    var ip = unicast.Address.ToString();
                    if (IPAddress.IsLoopback(unicast.Address) ||
                        ip.StartsWith("169.254.", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    candidates.Add((ip, priority));
                }
            }
        }
        catch
        {
            // 网络枚举失败时返回空列表，由设置界面提示。
        }

        return candidates
            .OrderBy(candidate => candidate.Priority)
            .Select(candidate => candidate.Ip)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    public static IReadOnlyList<string> GetLanUrls(int port) =>
        GetLanAddresses().Select(ip => $"http://{ip}:{port}/api/sms").ToArray();
}
