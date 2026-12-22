using DCCRailway.Web.Plugins;

namespace DCCRailway.Controller.NCE.Web;

/// <summary>The NCE plugins' screens, for <see cref="ConnectionScreens"/>.</summary>
public static class NceScreens {
    public static ConnectionScreen Screen { get; } = new(["NCEPowerCab", "NCEPowerPro"], typeof(NceConnectionScreen), typeof(NceDevicesPanel));

    /// <summary>The packet analyser's screen: its port, speed and the connection it hears.</summary>
    public static ConnectionScreen Analyser { get; } = new(["NCEPacketAnalyser", "PacketAnalyser"], typeof(PacketAnalyserScreen), null);
}
