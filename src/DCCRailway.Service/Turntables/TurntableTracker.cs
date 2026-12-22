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
    private readonly TimeProvider _time;

    public TurntableTracker(IReadOnlyList<TurntableConfig> turntables, TimeProvider time, TurntableTracker? carried = null) {
        _turntables = turntables;
        _time = time;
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
        // A turntable kept across an edit keeps where its bridge is, while that bay is still one of its bays.
        foreach (var t in turntables) {
            if (carried.Bay(t.Id) is { } bay && t.Bays.Any(b => b.Number == bay)) _at[t.Id] = bay;
        }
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

    /// <summary>What an event moves: each turntable whose position it changes, as the event to publish.</summary>
    public IReadOnlyList<TurntableChanged> Saw(RailwayEvent e) => e switch {
        TurnoutChanged t => Matched(_byAccessory.GetValueOrDefault((t.Connection.ToLowerInvariant(), t.Address, t.State)), e.Cause),
        Routes.RouteStateChanged { State: Routes.RouteState.Active } r => Matched(_byRoute.GetValueOrDefault(r.RouteId), e.Cause),
        ConnectionStateChanged { State: Controller.Connections.ConnectionState.Faulted or Controller.Connections.ConnectionState.Disconnected } c => Lost(c.Connection),
        _ => []
    };

    private List<TurntableChanged> Matched(List<(string Id, int Bay)>? bays, EventCause? cause) {
        if (bays is null) return [];
        var changes = new List<TurntableChanged>();
        lock (_gate) {
            var now = _time.GetUtcNow();
            foreach (var group in bays.GroupBy(b => b.Id)) {
                var bay = group.First().Bay; // the lower bay number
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
                _expected.Remove(t.Id);
                changes.Add(new TurntableChanged(t.Id, null) { EntityId = t.Id });
            }
        }
        return changes;
    }
}
