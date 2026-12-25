using DCCRailway.Controller.DccEx.Api;
using DCCRailway.Web.Editing;
using DCCRailway.Web.Plugins;

namespace DCCRailway.Controller.DccEx.Web;

/// <summary>The DCC-EX plugin's screen, for <see cref="ConnectionScreens"/>: its link (USB, or WiFi or Ethernet).</summary>
public static class DccExScreens {
    public static ConnectionScreen Screen { get; } = new(["DCCEX", "DCC-EX"], typeof(LinkConnectionScreen<DccExSettings>), null,
        Heading: "Command station", TestText: "Test the command station");
}
