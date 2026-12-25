using DCCRailway.Web.Plugins;

namespace DCCRailway.Controller.Lenz.Web;

/// <summary>The Lenz XpressNet plugin's screen, for <see cref="ConnectionScreens"/>.</summary>
public static class LenzScreens {
    public static ConnectionScreen Screen { get; } = new(["LenzXpressNet", "XpressNet", "Lenz"], typeof(LenzConnectionScreen), null,
        Heading: "XpressNet", TestText: "Test the command station");
}
