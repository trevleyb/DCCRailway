using DCCRailway.Service.Config;

namespace DCCRailway.Service.Import;

/// <summary>The connection imported hardware items use.</summary>
public static class ImportConnection {
    /// <summary>
    /// <paramref name="requested"/> if the layout has it; with none asked for, the default throttle connection, else the only
    /// connection.
    /// </summary>
    /// <exception cref="ImportFormatException">an unknown connection, none at all, or several and none asked for.</exception>
    public static string Resolve(RailwayConfig config, string? requested) {
        var ids = config.Connections.Select(c => c.Id).ToList();
        if (requested is not null) {
            return ids.Contains(requested, StringComparer.Ordinal) ? requested : throw new ImportFormatException($"unknown connection '{requested}'");
        }
        if (config.DefaultThrottleConnection is { } d && ids.Contains(d, StringComparer.Ordinal)) return d;
        return ids.Count switch {
            0 => throw new ImportFormatException("this layout has no connection: add one on Connections, then import"),
            1 => ids[0],
            _ => throw new ImportFormatException("choose a connection: this layout has several")
        };
    }
}
