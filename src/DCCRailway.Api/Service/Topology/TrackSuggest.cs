using DCCRailway.Service.Config;

namespace DCCRailway.Service.Topology;

/// <summary>A route the plan suggests: from one end of track to another, the path, and the end pieces' block ids (or null).</summary>
public sealed record RouteSuggestion(TrackPlace From, TrackPlace To, TracedPath Path, string? FromName, string? ToName);

public sealed partial class TrackTopology {
    /// <summary>
    /// Routes suggested from the plan. On each panel, the ends are the pieces with a buffer, a loose end or an end run into a turntable; for every two ends,
    /// the shortest path between them that passes at least one turnout and has no problems. One set of turnout positions is
    /// offered once (the first panel by id wins), and not at all when a route in <paramref name="existing"/> sets the same.
    /// A route runs from an open end towards a buffer. Ordered by panel, then by the ends (row, then column).
    /// </summary>
    public IReadOnlyList<RouteSuggestion> Suggest(IReadOnlyList<RouteConfig> existing) {
        var taken = existing.Select(r => Key(r.Turnouts)).ToHashSet(StringComparer.Ordinal);
        var found = new List<RouteSuggestion>();
        var buffered = _buffers.Select(e => e.Place).Except(_loose.Select(e => e.Place)).ToHashSet();
        foreach (var panel in _panels.Values.OrderBy(p => p.Id, StringComparer.Ordinal)) {
            var ends = _loose.Concat(_buffers).Concat(_turntableEnds).Concat(LinkedEnds()).Where(e => e.Place.Panel == panel.Id).Select(e => e.Place).Distinct()
                             .OrderBy(p => panel.Pieces[p.Piece].Row).ThenBy(p => panel.Pieces[p.Piece].Col).ThenBy(p => p.Piece).ToList();
            for (var a = 0; a < ends.Count; a++)
                for (var b = a + 1; b < ends.Count; b++) {
                    // from an open end towards a buffer, as a train would go into a siding
                    var (from, to) = buffered.Contains(ends[a]) && !buffered.Contains(ends[b]) ? (ends[b], ends[a]) : (ends[a], ends[b]);
                    if (Trace(from, to, most: 1) is not [{ Turnouts.Count: > 0, Problems.Count: 0 } path]) continue;
                    if (!taken.Add(Key(path.Turnouts))) continue;
                    found.Add(new RouteSuggestion(from, to, path, panel.Pieces[from.Piece].Block, panel.Pieces[to.Piece].Block));
                }
        }
        return found;
    }

    /// <summary>The ends joined to an end on another panel.</summary>
    private IEnumerable<TrackEnd> LinkedEnds() => _joins.Where(j => j.Key.Place.Panel != j.Value.Place.Panel).Select(j => j.Key);

    /// <summary>A set of turnout positions as one string, in turnout id order, so two routes setting the same compare equal.</summary>
    private static string Key(IEnumerable<RouteTurnout> turnouts) =>
        string.Join("\n", turnouts.Select(t => $"{t.Turnout}={t.State()}").Order(StringComparer.Ordinal));
}
