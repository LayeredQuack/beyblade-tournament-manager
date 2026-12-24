using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace BeybladeTournamentServer.Access;

public static class HostComputer
{
    /// <summary>
    /// True for a page opened on the computer that runs the server. The page itself must also come
    /// from this computer: any website open in that browser can reach a local WebSocket.
    /// </summary>
    public static bool IsSource(HttpContext context)
    {
        var remote = context.Connection.RemoteIpAddress;
        var local = context.Connection.LocalIpAddress;
        if (remote is null || !(IPAddress.IsLoopback(remote) || remote.Equals(local))) return false;

        var origin = context.Request.Headers.Origin.ToString();
        if (origin.Length == 0) return true;
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var page)) return false;
        return page.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
            (IPAddress.TryParse(page.Host.Trim('[', ']'), out var address) &&
             (IPAddress.IsLoopback(address) || address.Equals(local)));
    }

    /// <summary>Addresses other devices on the same network can open, most likely one first.</summary>
    public static IReadOnlyList<string> JoinUrls(int port)
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(network => network.OperationalStatus == OperationalStatus.Up &&
                    network.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .Select(network => network.GetIPProperties())
                .OrderByDescending(properties => properties.GatewayAddresses.Any(gateway =>
                    gateway.Address.AddressFamily == AddressFamily.InterNetwork))
                .SelectMany(properties => properties.UnicastAddresses)
                .Select(unicast => unicast.Address)
                .Where(address => address.AddressFamily == AddressFamily.InterNetwork &&
                    !IPAddress.IsLoopback(address) &&
                    !address.ToString().StartsWith("169.254.", StringComparison.Ordinal))
                .Select(address => $"http://{address}:{port}")
                .Distinct()
                .ToList();
        }
        catch (NetworkInformationException)
        {
            return [];
        }
    }
}
