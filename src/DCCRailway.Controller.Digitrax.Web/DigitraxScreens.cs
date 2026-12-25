using DCCRailway.Controller.Digitrax.Api;
using DCCRailway.Web.Editing;
using DCCRailway.Web.Plugins;

namespace DCCRailway.Controller.Digitrax.Web;

/// <summary>The Digitrax LocoNet plugin's screen, for <see cref="ConnectionScreens"/>: its link (a PR3, PR4 or LocoBuffer, or an LbServer).</summary>
public static class DigitraxScreens {
    public static ConnectionScreen Screen { get; } = new(["DigitraxLocoNet", "LocoNet", "Digitrax"], typeof(DigitraxConnectionScreen), null,
        Heading: "LocoNet", TestText: "Test LocoNet");
}
