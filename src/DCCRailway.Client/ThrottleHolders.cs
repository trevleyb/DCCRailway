using DCCRailway.Service.Api;

namespace DCCRailway.Client;

/// <summary>Who holds a loco, read from a snapshot's throttle sessions.</summary>
public static class ThrottleHolders {
    /// <summary>The open sessions holding the configured loco <paramref name="loco"/>, in the snapshot's order; none when nobody does.</summary>
    public static IReadOnlyList<ThrottleSessionSnapshot> Of(RailwaySnapshot snapshot, string loco) {
        ArgumentNullException.ThrowIfNull(snapshot);
        return snapshot.Throttles is { } sessions ? sessions.Where(s => s.Locos.Contains(loco, StringComparer.Ordinal)).ToList() : [];
    }
}
