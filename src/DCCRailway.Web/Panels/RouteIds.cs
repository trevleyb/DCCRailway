using DCCRailway.Service.Api;

namespace DCCRailway.Web.Panels;

/// <summary>An id for a new route: "{from}-to-{to}" (or "route"), with -2, -3… until nothing in the layout has it.</summary>
public static class RouteIds {
    /// <param name="alsoTaken">Ids taken by routes added in the same batch.</param>
    public static string For(ConfigSnapshot c, string? from, string? to, IReadOnlySet<string>? alsoTaken = null) {
        var taken = c.Locos.Select(x => x.Id).Concat(c.Turnouts.Select(x => x.Id)).Concat(c.Lights.Select(x => x.Id))
                     .Concat(c.Sensors.Select(x => x.Id)).Concat(c.Blocks.Select(x => x.Id)).Concat(c.Signals.Select(x => x.Id))
                     .Concat(c.Routes.Select(x => x.Id)).Concat(alsoTaken ?? new HashSet<string>()).ToHashSet(StringComparer.Ordinal);
        var stem = string.IsNullOrWhiteSpace(from) || string.IsNullOrWhiteSpace(to) ? "route" : $"{from.Trim()}-to-{to.Trim()}";
        return Free(taken, stem);
    }

    /// <summary><paramref name="stem"/>, or with -2, -3… until nothing in the layout (nor <paramref name="alsoTaken"/>) has it.</summary>
    public static string Free(ConfigSnapshot c, string stem, IReadOnlySet<string>? alsoTaken = null) {
        var taken = c.Locos.Select(x => x.Id).Concat(c.Turnouts.Select(x => x.Id)).Concat(c.Lights.Select(x => x.Id))
                     .Concat(c.Sensors.Select(x => x.Id)).Concat(c.Blocks.Select(x => x.Id)).Concat(c.Signals.Select(x => x.Id))
                     .Concat(c.Routes.Select(x => x.Id)).Concat(alsoTaken ?? new HashSet<string>()).ToHashSet(StringComparer.Ordinal);
        return Free(taken, stem);
    }

    private static string Free(HashSet<string> taken, string stem) {
        if (!taken.Contains(stem)) return stem;
        for (var n = 2; ; n++)
            if (!taken.Contains($"{stem}-{n}")) return $"{stem}-{n}";
    }
}
