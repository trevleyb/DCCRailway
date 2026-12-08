namespace DCCRailway.Service.Config;

/// <summary>The kinds of list in a config folder, one file each. Routes and logic are added by later phases.</summary>
public enum ConfigKind { Connections, Locos, Turnouts, Lights, Sensors, Blocks, SignalSystems, Signals }

public static class ConfigKinds {
    /// <summary>The settings file, <c>railway.json</c>.</summary>
    public const string RailwayFile = "railway.json";

    /// <summary>The folder (inside the config folder) that holds the rule books.</summary>
    public const string RulesFolder = "rules";

    public static string FileName(ConfigKind k) => k switch {
        ConfigKind.Connections   => "connections.json",
        ConfigKind.Locos         => "locos.json",
        ConfigKind.Turnouts      => "turnouts.json",
        ConfigKind.Lights        => "lights.json",
        ConfigKind.Sensors       => "sensors.json",
        ConfigKind.Blocks        => "blocks.json",
        ConfigKind.SignalSystems => "signal-systems.json",
        ConfigKind.Signals       => "signals.json",
        _                        => throw new ArgumentOutOfRangeException(nameof(k), k, null)
    };
}
