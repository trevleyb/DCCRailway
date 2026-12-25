using DCCRailway.Web.Plugins;

namespace DCCRailway.Controller.Marklin.Web;

/// <summary>The Märklin Central Station plugin's screen, for <see cref="ConnectionScreens"/>.</summary>
public static class MarklinScreens {
    public static ConnectionScreen Screen { get; } = new(["MarklinCS", "CS2", "CS3", "Marklin"], typeof(MarklinConnectionScreen), null,
        Heading: "Central Station", TestText: "Test the Central Station");
}
