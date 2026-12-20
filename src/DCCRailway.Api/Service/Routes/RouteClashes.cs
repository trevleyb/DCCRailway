using DCCRailway.Common.Types;
using DCCRailway.Service.Config;

namespace DCCRailway.Service.Routes;

/// <summary>Another route that clashes, and the turnouts it needs the other way.</summary>
public sealed record RouteClash(string Route, IReadOnlyList<string> Turnouts);

/// <summary>
/// Routes that clash: they need one turnout in different positions, so setting one unsets the other. A yard's routes clash by
/// design; this says which, for the routes page and for a rehearsal.
/// </summary>
public static class RouteClashes {
    /// <summary>The routes among <paramref name="others"/> (not <paramref name="route"/> itself) that clash with it, in their order.</summary>
    public static IReadOnlyList<RouteClash> With(RouteConfig route, IEnumerable<RouteConfig> others) {
        var mine = new Dictionary<string, DCCTurnoutState?>(StringComparer.Ordinal);
        foreach (var t in route.Turnouts) mine.TryAdd(t.Turnout, t.State());
        var clashes = new List<RouteClash>();
        foreach (var other in others) {
            if (other.Id == route.Id) continue;
            var differ = other.Turnouts.Where(t => mine.TryGetValue(t.Turnout, out var s) && s is not null && t.State() is { } o && o != s)
                              .Select(t => t.Turnout).Distinct(StringComparer.Ordinal).ToList();
            if (differ.Count > 0) clashes.Add(new RouteClash(other.Id, differ));
        }
        return clashes;
    }

    /// <summary>Every route's clashes, by route id.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<RouteClash>> Of(IReadOnlyList<RouteConfig> routes) {
        var all = new Dictionary<string, IReadOnlyList<RouteClash>>(StringComparer.Ordinal);
        foreach (var r in routes) all.TryAdd(r.Id, With(r, routes));
        return all;
    }
}
