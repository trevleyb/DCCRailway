namespace DCCRailway.Service.Config;

/// <summary>The kinds of list in a config folder: one file each, except panels, which are a folder of one file per panel.</summary>
public enum ConfigKind { Connections, Locos, Turnouts, Lights, Sensors, Blocks, SignalSystems, Signals, Routes, Throttles, Lines, Panels, Stock, Trains, Styles, Turntables }

public static class ConfigKinds {
    /// <summary>The settings file, <c>railway.json</c>.</summary>
    public const string RailwayFile = "railway.json";

    /// <summary>The folder (inside the config folder) that holds the rule books.</summary>
    public const string RulesFolder = "rules";

    /// <summary>The folder (inside the config folder) that holds the panels, one file each.</summary>
    public const string PanelsFolder = "panels";

    /// <summary>True for a kind kept as a folder of files (panels) rather than one list file.</summary>
    public static bool IsFolder(ConfigKind k) => k == ConfigKind.Panels;

    /// <summary>The kinds kept as one list file each: every kind but <see cref="ConfigKind.Panels"/>.</summary>
    public static IEnumerable<ConfigKind> ListKinds => Enum.GetValues<ConfigKind>().Where(k => !IsFolder(k));

    /// <summary>The kind's name in paths and messages: its file name without <c>.json</c>, or <c>panels</c>.</summary>
    public static string PathName(ConfigKind k) => IsFolder(k) ? PanelsFolder : FileName(k)[..^".json".Length];

    /// <summary>
    /// The file a panel is kept in, relative to the config folder: <c>panels/</c>, then the id lower-cased with each run of
    /// characters other than a-z and 0-9 made one <c>-</c> and the ends trimmed of <c>-</c>, then <c>.json</c>. An id with no
    /// letter or digit gives <c>panels/.json</c>, which the checker refuses.
    /// </summary>
    public static string PanelFile(string id) {
        ArgumentNullException.ThrowIfNull(id);
        var slug = new System.Text.StringBuilder();
        foreach (var ch in id.ToLowerInvariant()) {
            if (ch is >= 'a' and <= 'z' or >= '0' and <= '9') slug.Append(ch);
            else if (slug.Length > 0 && slug[^1] != '-') slug.Append('-');
        }
        return $"{PanelsFolder}/{slug.ToString().TrimEnd('-')}.json";
    }

    /// <exception cref="InvalidOperationException">for <see cref="ConfigKind.Panels"/>, a folder: use <see cref="PanelFile"/>.</exception>
    public static string FileName(ConfigKind k) => k switch {
        ConfigKind.Connections   => "connections.json",
        ConfigKind.Locos         => "locos.json",
        ConfigKind.Turnouts      => "turnouts.json",
        ConfigKind.Lights        => "lights.json",
        ConfigKind.Sensors       => "sensors.json",
        ConfigKind.Blocks        => "blocks.json",
        ConfigKind.SignalSystems => "signal-systems.json",
        ConfigKind.Signals       => "signals.json",
        ConfigKind.Routes        => "routes.json",
        ConfigKind.Throttles     => "throttles.json",
        ConfigKind.Lines         => "lines.json",
        ConfigKind.Stock         => "stock.json",
        ConfigKind.Trains        => "trains.json",
        ConfigKind.Styles        => "styles.json",
        ConfigKind.Turntables    => "turntables.json",
        ConfigKind.Panels        => throw new InvalidOperationException("panels are a folder of files: use PanelFile"),
        _                        => throw new ArgumentOutOfRangeException(nameof(k), k, null)
    };
}
