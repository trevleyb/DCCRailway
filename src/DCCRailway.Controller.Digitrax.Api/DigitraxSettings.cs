using DCCRailway.Controller.Connections.Config;

namespace DCCRailway.Controller.Digitrax.Api;

/// <summary>
/// A Digitrax LocoNet's link: a PR3, PR4 or LocoBuffer on a serial or USB port (57600 baud, with RTS/CTS flow control), or
/// an LbServer on the network (JMRI's LocoNet over TCP, port 1234).
/// </summary>
public sealed record DigitraxSettings : LinkSettings, IConnectionSettings<DigitraxSettings> {
    public const int DefaultBaud = 57600;
    public const int DefaultNetworkPort = 1234;

    public DigitraxSettings() {
        Baud = DefaultBaud;
        NetworkPort = DefaultNetworkPort;
    }

    public override string Station => "LocoNet";

    public override string Summary => IsNetwork ? $"LocoNet through the LbServer at {Host ?? "(no address)"}:{NetworkPort}" : base.Summary;

    public static DigitraxSettings Read(ConnectionConfig config) => ReadAs(config, new DigitraxSettings());
}
