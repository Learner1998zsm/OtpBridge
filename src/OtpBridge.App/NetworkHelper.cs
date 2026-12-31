using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace OtpBridge.App;

public static class NetworkHelper
{
    public static IReadOnlyList<string> GetLanAddresses()
    {
        var results = new List<string>();
        try
        {
            foreach (var networkInterface in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (networkInterface.OperationalStatus != OperationalStatus.Up ||
                    networkInterface.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                {
                    continue;
                }

                foreach (var unicast in networkInterface.GetIPProperties().UnicastAddresses)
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

                    if (!results.Contains(ip, StringComparer.Ordinal))
                    {
                        results.Add(ip);
                    }
                }
            }
        }
        catch
        {
            // 网络枚举失败时返回空列表，由设置界面提示。
        }

        return results;
    }

    public static IReadOnlyList<string> GetLanUrls(int port) =>
        GetLanAddresses().Select(ip => $"http://{ip}:{port}/api/sms").ToArray();
}
