using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace DCCRailway.Server;

/// <summary>The addresses another device could reach the server on: what it listens on, never loopback.</summary>
public static class ServerAddresses {
    /// <summary>
    /// The base URLs (ending in <c>/</c>) a phone could open, for the URLs the server listens on (<paramref name="listening"/>):
    /// a wildcard host (<c>0.0.0.0</c>, <c>[::]</c>, <c>*</c>, <c>+</c>) is offered on each of <paramref name="machine"/>'s IPv4
    /// addresses that is not loopback; any other host as it is, unless it is loopback (<c>localhost</c> included). In the order
    /// found, each once.
    /// </summary>
    public static IReadOnlyList<string> Reachable(IEnumerable<string> listening, IEnumerable<IPAddress> machine) {
        ArgumentNullException.ThrowIfNull(listening);
        var own = machine.Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a)).ToList();
        var found = new List<string>();
        foreach (var url in listening) {
            var (scheme, host, port) = Split(url);
            if (host is null) continue;
            IEnumerable<string> hosts = host is "0.0.0.0" or "*" or "+" or "[::]" or "::" ? own.Select(a => a.ToString())
                : IsLoopback(host) ? [] : [host];
            foreach (var h in hosts) {
                var address = $"{scheme}://{h}:{port}/";
                if (!found.Contains(address)) found.Add(address);
            }
        }
        return found;
    }

    /// <summary>The machine's IPv4 addresses on interfaces that are up and not loopback.</summary>
    public static IReadOnlyList<IPAddress> Machine() {
        try {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses.Select(u => u.Address))
                .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a))
                .ToList();
        } catch (NetworkInformationException) {
            return [];
        }
    }

    /// <summary>A listening URL's scheme, host and port; host null when it cannot be read. Kestrel's <c>*</c> and <c>+</c> are no valid Uri host.</summary>
    private static (string Scheme, string? Host, string Port) Split(string url) {
        var schemeEnd = url.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd < 0) return ("http", null, "");
        var scheme = url[..schemeEnd];
        var rest = url[(schemeEnd + 3)..].TrimEnd('/');
        var slash = rest.IndexOf('/');
        if (slash >= 0) rest = rest[..slash];
        var colon = rest.LastIndexOf(':');
        if (colon < 0 || rest.EndsWith(']')) return (scheme, rest, scheme == "https" ? "443" : "80");
        return (scheme, rest[..colon], rest[(colon + 1)..]);
    }

    private static bool IsLoopback(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
        || (IPAddress.TryParse(host.Trim('[', ']'), out var ip) && IPAddress.IsLoopback(ip));
}
