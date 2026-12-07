using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace ChatServer.Services;

public static class NetworkInfo
{
    // The laptop's Wi-Fi/LAN addresses, so we can tell phones where to connect.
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
