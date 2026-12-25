using DCCRailway.Controller.Esu.Api;
using DCCRailway.Web.Editing;
using DCCRailway.Web.Plugins;

namespace DCCRailway.Controller.Esu.Web;

/// <summary>The ESU ECoS plugin's screen, for <see cref="ConnectionScreens"/>: its network address.</summary>
public static class EsuScreens {
    public static ConnectionScreen Screen { get; } = new(["EsuECoS", "ECoS", "ESU"], typeof(LinkConnectionScreen<EsuSettings>), null,
        Heading: "Command station", TestText: "Test the command station");
}
