using DCCRailway.Web.Plugins;

namespace DCCRailway.Controller.Virtual.Web;

/// <summary>The simulator's screens, for <see cref="ConnectionScreens"/>.</summary>
public static class SimulatorScreens {
    public static ConnectionScreen Screen { get; } = new(["Simulator", "Virtual"], typeof(SimulatorConnectionScreen), typeof(SimulatorDevicesPanel),
        Heading: "Simulator");
}
