using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Config;

namespace DCCRailway.Service.Turntables;

/// <summary>
/// Where each turntable's bridge is: the bay whose command was last seen, null until then and again once its connection is lost.
/// A bay's command is an accessory (connection, address, state) or a route turning active. Two bays with the same command
/// match the lower bay number, unless the server has just turned to one of them (<see cref="Expect"/>). Thread-safe.
/// </summary>
internal sealed class TurntableTracker {
    /// <summary>How long a turn the server sent waits for its command to be seen, to name the bay it asked for.</summary>
    public static readonly TimeSpan ExpectFor = TimeSpan.FromSeconds(10);

    private readonly Lock _gate = new();
    private readonly IReadOnlyList<TurntableConfig> _turntables;
    private readonly Dictionary<(string Connection, int Address, DCCTurnoutState State), List<(string Id, int Bay)>> _byAccessory = new();
    private readonly Dictionary<string, List<(string Id, int Bay)>> _byRoute = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int?> _at = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (int Bay, EventCause? Cause, DateTimeOffset Until)> _expected = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _moves = new(StringComparer.Ordinal); // per turntable: how often its position was set
    private readonly Dictionary<string, int> _routeTurnouts = new(StringComparer.Ordinal);
    private readonly Func<string, Routes.RouteState> _routeState;
    private readonly TimeProvider _time;
    private readonly TurntableTracker? _carried;
    private readonly Dictionary<string, (string OldId, long Moves)> _carriedFrom = new(StringComparer.Ordinal);

    /// <param name="turntables">the turntables of the config.</param>
    /// <param name="time">the clock for <see cref="Expect"/>.</param>
    /// <param name="carried">the tracker of the config before an edit: a turntable kept across it keeps where its bridge is (by
    /// <paramref name="identity"/>, so a renamed one keeps it too), unless the edit gives it another connection, reopens its
    /// connection (<paramref name="reopened"/>), or removes the bay it was at.</param>
    /// <param name="identity">which turntable is which across the edit; null: the same ids.</param>
    /// <param name="reopened">the connections the edit opens afresh (a reopened one's commands were not seen meanwhile).</param>
    /// <param name="routes">the config's routes, to know which of two route bays set together has more turnouts.</param>
    /// <param name="routeState">a route's state now, to see which route bays are set together.</param>
    public TurntableTracker(IReadOnlyList<TurntableConfig> turntables, TimeProvider time, TurntableTracker? carried = null, IdentityMap? identity = null,
                            IReadOnlySet<string>? reopened = null, IReadOnlyList<RouteConfig>? routes = null, Func<string, Routes.RouteState>? routeState = null) {
        _turntables = turntables;
        _time = time;
        _routeState = routeState ?? (_ => Routes.RouteState.Inactive);
        foreach (var r in routes ?? []) _routeTurnouts[r.Id] = r.Turnouts.Count;
        foreach (var t in turntables) {
            _at[t.Id] = null;
            foreach (var b in t.Bays.OrderBy(b => b.Number)) {
                if (b.Address is { } address && t.Connection is { } conn) {
                    var key = (conn.ToLowerInvariant(), address, b.State);
                    if (!_byAccessory.TryGetValue(key, out var list)) _byAccessory[key] = list = [];
                    list.Add((t.Id, b.Number));
                } else if (b.Route is { } route) {
                    if (!_byRoute.TryGetValue(route, out var list)) _byRoute[route] = list = [];
                    list.Add((t.Id, b.Number));
                }
            }
        }
        if (carried is null) return;
        _carried = carried;
        foreach (var t in turntables) {
            var oldId = identity is null ? t.Id : identity.OldId(ConfigKind.Turntables, t.Id);
            if (oldId is null || carried._turntables.FirstOrDefault(o => o.Id == oldId) is not { } was) continue;
            var conn = was.Connection is { } c && identity is not null ? identity.NewId(ConfigKind.Connections, c) ?? c : was.Connection;
            if (!string.Equals(conn, t.Connection, StringComparison.OrdinalIgnoreCase)) continue;
            if (t.Connection is { } now && reopened is not null && reopened.Contains(now)) continue;
            lock (carried._gate) _carriedFrom[t.Id] = (oldId, carried._moves.GetValueOrDefault(oldId));
            if (carried.Bay(oldId) is { } bay && t.Bays.Any(b => b.Number == bay)) _at[t.Id] = bay;
        }
    }

    /// <summary>
    /// After the edit's swap: a turntable whose bridge the old tracker saw move since this one was built (an event published
    /// between the build and the swap) takes where it is now. Returns each change, under the turntable's id now, to publish: the
    /// old tracker published the move under its old id after the store was rekeyed, so the store and the pages still show the bay
    /// from before it.
    /// </summary>
    public IReadOnlyList<TurntableChanged> CatchUp() {
        if (_carried is null) return [];
        var changes = new List<TurntableChanged>();
        foreach (var (id, (oldId, moves)) in _carriedFrom) {
            int? bay;
            lock (_carried._gate) {
                if (_carried._moves.GetValueOrDefault(oldId) == moves) continue;
                bay = _carried._at.GetValueOrDefault(oldId);
            }
            lock (_gate) {
                if (_moves.GetValueOrDefault(id) != 0) continue; // this tracker has seen it move itself since: that is newer
                var now = bay is { } b && _turntables.First(t => t.Id == id).Bays.Any(x => x.Number == b) ? bay : null;
                if (_at.GetValueOrDefault(id) == now) continue;
                _at[id] = now;
                changes.Add(new TurntableChanged(id, now) { EntityId = id });
            }
        }
        return changes;
    }

    public IReadOnlyList<TurntableConfig> Turntables => _turntables;

    /// <summary>The bay the bridge is at; null when not known or not a turntable.</summary>
    public int? Bay(string id) {
        lock (_gate) return _at.GetValueOrDefault(id);
    }

    /// <summary>The server is turning <paramref name="id"/> to <paramref name="bay"/>: when that bay's command is seen, it names it, with this cause.</summary>
    public void Expect(string id, int bay, EventCause? cause) {
        lock (_gate) _expected[id] = (bay, cause, _time.GetUtcNow() + ExpectFor);
    }

    /// <summary>The turn to <paramref name="bay"/> was not sent after all: it no longer names that bay (unless a newer turn asked for it).</summary>
    public void Unexpect(string id, int bay) {
        lock (_gate) {
            if (_expected.TryGetValue(id, out var e) && e.Bay == bay) _expected.Remove(id);
        }
    }

    /// <summary>What an event moves: each turntable whose position it changes, as the event to publish.</summary>
    public IReadOnlyList<TurntableChanged> Saw(RailwayEvent e) => e switch {
        TurnoutChanged t => Matched(_byAccessory.GetValueOrDefault((t.Connection.ToLowerInvariant(), t.Address, t.State)), e.Cause),
        Routes.RouteStateChanged { State: Routes.RouteState.Active } r => Matched(SetTogether(_byRoute.GetValueOrDefault(r.RouteId)), e.Cause),
        ConnectionStateChanged { State: Controller.Connections.ConnectionState.Faulted or Controller.Connections.ConnectionState.Disconnected } c => Lost(c.Connection),
        _ => []
    };

    /// <summary>
    /// The route bays a route turning active matches, with every other route bay of those turntables whose route is set now, the
    /// one with the most turnouts first (it is the more particular: a route within another is set whenever the other is), then by
    /// bay number. <see cref="Matched"/> takes the first, unless the server asked for one of them.
    /// </summary>
    private List<(string Id, int Bay)>? SetTogether(List<(string Id, int Bay)>? seen) {
        if (seen is null) return null;
        var ids = seen.Select(b => b.Id).ToHashSet(StringComparer.Ordinal);
        var set = new List<(string Id, int Bay, int Turnouts)>();
        foreach (var t in _turntables.Where(t => ids.Contains(t.Id))) {
            foreach (var b in t.Bays) {
                if (b.Route is not { } route) continue;
                if (seen.Contains((t.Id, b.Number)) || _routeState(route) == Routes.RouteState.Active) set.Add((t.Id, b.Number, _routeTurnouts.GetValueOrDefault(route)));
            }
        }
        return set.OrderBy(b => b.Id, StringComparer.Ordinal).ThenByDescending(b => b.Turnouts).ThenBy(b => b.Bay).Select(b => (b.Id, b.Bay)).ToList();
    }

    private List<TurntableChanged> Matched(List<(string Id, int Bay)>? bays, EventCause? cause) {
        if (bays is null) return [];
        var changes = new List<TurntableChanged>();
        lock (_gate) {
            var now = _time.GetUtcNow();
            foreach (var group in bays.GroupBy(b => b.Id)) {
                var bay = group.First().Bay; // the lower bay number (of route bays set together, the one with the most turnouts)
                var why = cause;
                if (_expected.TryGetValue(group.Key, out var expected)) {
                    if (expected.Until < now) {
                        _expected.Remove(group.Key);
                    } else if (group.Any(b => b.Bay == expected.Bay)) {
                        bay = expected.Bay;
                        why = expected.Cause ?? cause;
                        _expected.Remove(group.Key);
                    }
                }
                if (_at.GetValueOrDefault(group.Key) == bay) continue;
                _at[group.Key] = bay;
                _moves[group.Key] = _moves.GetValueOrDefault(group.Key) + 1;
                changes.Add(new TurntableChanged(group.Key, bay) { EntityId = group.Key, Cause = why });
            }
        }
        return changes;
    }

    private List<TurntableChanged> Lost(string connection) {
        var changes = new List<TurntableChanged>();
        lock (_gate) {
            foreach (var t in _turntables) {
                if (!string.Equals(t.Connection, connection, StringComparison.OrdinalIgnoreCase) || _at.GetValueOrDefault(t.Id) is null) continue;
                _at[t.Id] = null;
                _moves[t.Id] = _moves.GetValueOrDefault(t.Id) + 1;
                _expected.Remove(t.Id);
                changes.Add(new TurntableChanged(t.Id, null) { EntityId = t.Id });
            }
        }
        return changes;
    }
}
