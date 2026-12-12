using DCCRailway.Common.Types;
using DCCRailway.Service.Config;

namespace DCCRailway.Service.Routes;

/// <summary>
/// Works out each route's <see cref="RouteState"/> from its turnouts' known positions (read through <c>position</c>, the
/// state store's <see cref="StateStore.TurnoutPosition"/> in the service) and whether the service is setting it. Pure: no
/// I/O and no lock of its own. Not thread-safe: the service serialises every call under its route lock, and publishes
/// the returned events after releasing it.
/// </summary>
internal sealed class RouteTracker {
    private sealed class Entry(RouteConfig config) {
        public RouteConfig Config { get; } = config;
        public bool Setting { get; set; }
        public RouteState State { get; set; }
    }

    private readonly Dictionary<string, Entry> _routes = new(StringComparer.Ordinal);
    private readonly List<Entry> _ordered = []; // config order
    private readonly Dictionary<string, List<Entry>> _byTurnout = new(StringComparer.Ordinal);
    private readonly Func<string, DCCTurnoutState> _position;

    /// <summary>A duplicate route id keeps the first. Every route starts <see cref="RouteState.Inactive"/> until <see cref="Prime"/>.</summary>
    public RouteTracker(IReadOnlyList<RouteConfig> routes, Func<string, DCCTurnoutState> position) {
        ArgumentNullException.ThrowIfNull(routes);
        ArgumentNullException.ThrowIfNull(position);
        _position = position;
        foreach (var route in routes) {
            if (!_routes.TryAdd(route.Id, new Entry(route))) continue;
            var entry = _routes[route.Id];
            _ordered.Add(entry);
            foreach (var id in route.Turnouts.Select(t => t.Turnout).Distinct(StringComparer.Ordinal)) {
                if (!_byTurnout.TryGetValue(id, out var list)) _byTurnout[id] = list = [];
                list.Add(entry);
            }
        }
    }

    /// <summary>Works out every route's state and returns it, changed or not (the starting state of each route).</summary>
    public IReadOnlyList<RouteStateChanged> Prime() {
        foreach (var entry in _ordered) entry.State = Compute(entry);
        return _ordered.Select(e => Changed(e.Config.Id, e.State)).ToList();
    }

    /// <summary>Recomputes the routes that use <paramref name="turnoutId"/> and returns those whose state changed.</summary>
    public IReadOnlyList<RouteStateChanged> TurnoutMoved(string turnoutId) {
        ArgumentNullException.ThrowIfNull(turnoutId);
        return _byTurnout.TryGetValue(turnoutId, out var entries) ? Recompute(entries) : [];
    }

    /// <summary>Marks the route as being set by the service (or no longer); returns its change, if any. An unknown id changes nothing.</summary>
    public IReadOnlyList<RouteStateChanged> SetSetting(string routeId, bool setting) {
        ArgumentNullException.ThrowIfNull(routeId);
        if (!_routes.TryGetValue(routeId, out var entry)) return [];
        entry.Setting = setting;
        return Recompute([entry]);
    }

    /// <summary>The route's state as last worked out; <see cref="RouteState.Inactive"/> for an unknown route.</summary>
    public RouteState State(string routeId) => _routes.TryGetValue(routeId, out var entry) ? entry.State : RouteState.Inactive;

    /// <summary>
    /// The tracker for the routes <paramref name="next"/> after an edit. A route the batch kept (<paramref name="identity"/>;
    /// under its new id when renamed) keeps being <see cref="RouteState.Setting"/>; every state is worked out again from
    /// <paramref name="position"/>, which must already read the turnouts under their new ids. A removed route is dropped with
    /// no event. <paramref name="changed"/> lists the routes whose state differs from their state before the edit (an added
    /// route had none: it is listed).
    /// </summary>
    public static RouteTracker Carry(RouteTracker old, IReadOnlyList<RouteConfig> next, IdentityMap identity,
                                     Func<string, DCCTurnoutState> position, out IReadOnlyList<RouteStateChanged> changed) {
        ArgumentNullException.ThrowIfNull(old);
        ArgumentNullException.ThrowIfNull(identity);
        var before = new Dictionary<string, Entry>(StringComparer.Ordinal);
        foreach (var entry in old._ordered)
            if (identity.NewId(ConfigKind.Routes, entry.Config.Id) is { } id) before[id] = entry;

        var tracker = new RouteTracker(next, position);
        var result = new List<RouteStateChanged>();
        foreach (var entry in tracker._ordered) {
            var was = before.GetValueOrDefault(entry.Config.Id);
            entry.Setting = was?.Setting ?? false;
            entry.State = tracker.Compute(entry);
            if (was is null || was.State != entry.State) result.Add(Changed(entry.Config.Id, entry.State));
        }
        changed = result;
        return tracker;
    }

    private List<RouteStateChanged> Recompute(IEnumerable<Entry> entries) {
        var result = new List<RouteStateChanged>();
        foreach (var entry in entries) {
            var state = Compute(entry);
            if (state == entry.State) continue;
            entry.State = state;
            result.Add(Changed(entry.Config.Id, state));
        }
        return result;
    }

    /// <summary>Setting while the service sends its commands; else active when every turnout is where the route wants it.</summary>
    private RouteState Compute(Entry entry) {
        if (entry.Setting) return RouteState.Setting;
        foreach (var t in entry.Config.Turnouts) {
            if (t.State() is not { } wanted || _position(t.Turnout) != wanted) return RouteState.Inactive; // unknown never matches
        }
        return RouteState.Active;
    }

    private static RouteStateChanged Changed(string id, RouteState state) => new(id, state) { EntityId = id };
}
