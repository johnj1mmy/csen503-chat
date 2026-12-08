using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace ChatServer.Services;

public static class NetworkInfo
{
    public static List<string> LanIPv4Addresses() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up &&
                        n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
            .Select(a => a.Address.ToString())
            .Where(ip => !ip.StartsWith("169.254."))
            .Distinct()
            .ToList();
}
