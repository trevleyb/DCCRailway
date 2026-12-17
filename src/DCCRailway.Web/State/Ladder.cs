using DCCRailway.Service.Config;

namespace DCCRailway.Web.State;

/// <summary>A route group as a grid: where its routes start (rows), where they end (columns), and the routes of each pair.</summary>
public sealed record LadderGrid(IReadOnlyList<string> Froms, IReadOnlyList<string> Tos,
                                IReadOnlyDictionary<(string From, string To), IReadOnlyList<string>> Cells);

/// <summary>
/// A yard ladder: a route group drawn as a from-by-to grid. Pure. Froms and tos are trimmed and compared ignoring case; the
/// spelling shown is the first met, and both keep first-seen config order. A cell's routes are in config order.
/// </summary>
public static class Ladder {
    /// <summary>The group as a grid; null unless the group has routes and every one has both a from and a to.</summary>
    public static LadderGrid? Of(IReadOnlyList<RouteConfig> group) {
        ArgumentNullException.ThrowIfNull(group);
        if (group.Count == 0 || group.Any(r => string.IsNullOrWhiteSpace(r.From) || string.IsNullOrWhiteSpace(r.To))) return null;

        var froms = new List<string>();
        var tos = new List<string>();
        var cells = new Dictionary<(string, string), List<string>>();
        foreach (var route in group) {
            var from = Spelling(froms, route.From!.Trim());
            var to = Spelling(tos, route.To!.Trim());
            if (!cells.TryGetValue((from, to), out var ids)) cells[(from, to)] = ids = [];
            ids.Add(route.Id);
        }
        return new LadderGrid(froms, tos, cells.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<string>)kv.Value));
    }

    /// <summary>The spelling already in <paramref name="seen"/> that equals <paramref name="value"/> ignoring case, else it, added.</summary>
    private static string Spelling(List<string> seen, string value) {
        var known = seen.FirstOrDefault(s => string.Equals(s, value, StringComparison.OrdinalIgnoreCase));
        if (known is not null) return known;
        seen.Add(value);
        return value;
    }
}
