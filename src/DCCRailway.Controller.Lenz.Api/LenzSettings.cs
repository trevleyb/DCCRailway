using System.Text.Json.Serialization;
using DCCRailway.Controller.Connections.Config;

namespace DCCRailway.Controller.Lenz.Api;

/// <summary>
/// A Lenz XpressNet's link: an LI-USB (57600 baud) or LI101F (19200 baud) on a port, or an LI-USB-Ethernet on the network
/// (port 5550). The LI-USB and LI-USB-Ethernet put 0xFF 0xFE before each message; the LI101F does not.
/// </summary>
public sealed record LenzSettings : LinkSettings, IConnectionSettings<LenzSettings> {
    public const string LiUsb = "LI-USB";
    public const string Li101 = "LI101F";
    public const int DefaultBaud = 57600;
    public const int DefaultNetworkPort = 5550;

    public LenzSettings() {
        Baud = DefaultBaud;
        NetworkPort = DefaultNetworkPort;
    }

    /// <summary>On a port, which interface: <see cref="LiUsb"/> or <see cref="Li101"/>. On the network it is an LI-USB-Ethernet.</summary>
    public string Interface { get; init; } = LiUsb;

    public override string Station => "XpressNet";

    /// <summary>Whether each message has the LI-USB's 0xFF 0xFE before it.</summary>
    [JsonIgnore]
    public bool HasHeader => IsNetwork || !string.Equals(Interface, Li101, StringComparison.OrdinalIgnoreCase);

    [JsonIgnore]
    public override string Summary => IsNetwork
        ? $"XpressNet through the LI-USB-Ethernet at {Host ?? "(no address)"}:{NetworkPort}"
        : $"XpressNet through the {(HasHeader ? LiUsb : Li101)} on {Port ?? "(no port)"} at {Baud} baud";

    public override IReadOnlyList<string> Problems() {
        var problems = base.Problems().ToList();
        if (!IsNetwork && !string.Equals(Interface, LiUsb, StringComparison.OrdinalIgnoreCase) && !string.Equals(Interface, Li101, StringComparison.OrdinalIgnoreCase))
            problems.Add($"unknown XpressNet interface '{Interface}' ({LiUsb} or {Li101})");
        return problems;
    }

    public static LenzSettings Read(ConnectionConfig config) => ReadAs(config, new LenzSettings());
}
