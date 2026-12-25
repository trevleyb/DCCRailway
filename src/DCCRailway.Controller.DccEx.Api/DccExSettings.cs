using DCCRailway.Controller.Connections.Config;

namespace DCCRailway.Controller.DccEx.Api;

/// <summary>
/// A DCC-EX command station's link: its USB serial port (115200 baud), or its WiFi or Ethernet address (port 2560).
/// </summary>
public sealed record DccExSettings : LinkSettings, IConnectionSettings<DccExSettings> {
    public const int DefaultBaud = 115200;
    public const int DefaultNetworkPort = 2560;

    public DccExSettings() {
        Baud = DefaultBaud;
        NetworkPort = DefaultNetworkPort;
    }

    public override string Station => "DCC-EX";

    public static DccExSettings Read(ConnectionConfig config) => ReadAs(config, new DccExSettings());
}
