using System.Collections.Concurrent;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;
using DCCRailway.Service.Rules;

namespace DCCRailway.Service;

/// <summary>
/// Last known state of everything on the layout, updated from connection events. Keyed by
/// (connection, kind, address) so equal addresses on two connections never collide; locos are keyed by
/// (connection, address number, address type) so short 3 and long 3 are different locos.
/// Connection names are matched case-insensitively. Thread-safe and lock-free for readers and writers.
/// </summary>
public sealed class StateStore : IRuleInputs {
    private readonly ConcurrentDictionary<(string Connection, string Kind, int Address), object> _accessories = new();
    private readonly ConcurrentDictionary<(string Connection, int Address, DCCAddressType Type), LocoStateChanged> _locos = new();
    private readonly ConcurrentDictionary<string, bool> _power = new();
    private readonly ConcurrentDictionary<string, ConnectionState> _connections = new();
    private readonly ConcurrentDictionary<string, string> _connectionReasons = new();
    private readonly ConcurrentDictionary<string, string> _connectionVersions = new();
    private readonly ConcurrentDictionary<string, string> _masts = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, bool> _blocks = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _tags = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DCCTurnoutState> _turnoutPositions = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, RouteState> _routeStates = new(StringComparer.Ordinal);

    private const string TurnoutKind = "turnout";
    private const string LightKind = "light";
    private const string SensorKind = "sensor";

    private static string Key(string connection) => connection.ToLowerInvariant();

    public DCCTurnoutState? Turnout(string connection, int address) =>
        _accessories.TryGetValue((Key(connection), TurnoutKind, address), out var v) ? (DCCTurnoutState)v : null;

    public bool? Light(string connection, int address) =>
        _accessories.TryGetValue((Key(connection), LightKind, address), out var v) ? (bool)v : null;

    public bool? Sensor(string connection, int number) =>
        _accessories.TryGetValue((Key(connection), SensorKind, number), out var v) ? (bool)v : null;

    /// <summary>Every sensor number's reading, on every connection (the connection name is lower case, as the store keys it).</summary>
    public IReadOnlyList<(string Connection, int Number, bool Active)> SensorReadings() =>
        _accessories.Where(e => e.Key.Kind == SensorKind).Select(e => (e.Key.Connection, e.Key.Address, (bool)e.Value)).ToList();

    /// <summary>Every loco the store knows is moving (speed above 0), on any connection: what Stop all must stop besides the roster.</summary>
    public IReadOnlyList<DCCAddress> MovingLocos() => _locos.Values.Where(l => l.Speed > 0).Select(l => l.Address).ToList();

    public LocoStateChanged? Loco(string connection, DCCAddress address) {
        ArgumentNullException.ThrowIfNull(address);
        return _locos.TryGetValue((Key(connection), address.Address, address.AddressType), out var v) ? v : null;
    }

    /// <summary>Whether any loco on <paramref name="connection"/> is known to be moving (speed above 0).</summary>
    public bool AnyMoving(string connection) {
        var key = Key(connection);
        return _locos.Any(kv => kv.Key.Connection == key && kv.Value.Speed > 0);
    }

    public bool? Power(string connection) => _power.TryGetValue(Key(connection), out var v) ? v : null;

    public string? Mast(string mastId) => _masts.TryGetValue(mastId, out var v) ? v : null;

    public bool? Block(string blockId) => _blocks.TryGetValue(blockId, out var v) ? v : null;

    /// <summary>The train tag set on a block by hand, or null. Held while the service runs; a restart clears it.</summary>
    public string? BlockTag(string blockId) => _tags.TryGetValue(blockId, out var v) ? v : null;

    /// <summary>
    /// The known position of a configured turnout (see <c>TurnoutTracker</c>): the last command, or with feedback what the
    /// sensor reports. <see cref="DCCTurnoutState.Unknown"/> when not known, e.g. before the first command, while
    /// a feedback turnout is travelling, or after its connection was lost.
    /// </summary>
    public DCCTurnoutState TurnoutPosition(string turnoutId) =>
        _turnoutPositions.TryGetValue(turnoutId, out var v) ? v : DCCTurnoutState.Unknown;

    /// <summary>A route's state as last published (<see cref="RouteStateChanged"/>); <see cref="Routes.RouteState.Inactive"/> when unknown.</summary>
    public RouteState RouteState(string routeId) =>
        _routeStates.TryGetValue(routeId, out var v) ? v : Routes.RouteState.Inactive;

    /// <summary>The rules read a turnout's known position (<see cref="TurnoutPosition"/>).</summary>
    DCCTurnoutState IRuleInputs.Turnout(string turnoutId) => TurnoutPosition(turnoutId);

    /// <summary>Unknown connections read as <see cref="ConnectionState.Disconnected"/>.</summary>
    public ConnectionState Connection(string name) =>
        _connections.TryGetValue(Key(name), out var v) ? v : ConnectionState.Disconnected;

    /// <summary>Why the connection is in its current state (e.g. the fault or create error), or null.</summary>
    public string? ConnectionReason(string name) => _connectionReasons.TryGetValue(Key(name), out var v) ? v : null;

    /// <summary>The command station's version in words, read when the connection came up (<see cref="ConnectionVersionRead"/>), or null.</summary>
    public string? ConnectionVersion(string name) => _connectionVersions.TryGetValue(Key(name), out var v) ? v : null;

    internal void SetConnection(string name, ConnectionState state, string? reason = null) {
        var key = Key(name);
        if (state != ConnectionState.Connected) _connectionVersions.TryRemove(key, out _);
        if (reason is { Length: > 0 }) _connectionReasons[key] = reason;
        else _connectionReasons.TryRemove(key, out _);
        _connections[key] = state;
    }
    internal void SetMast(string mastId, string aspect) => _masts[mastId] = aspect;
    /// <summary>Null (unknown) removes the entry.</summary>
    internal void SetBlock(string blockId, bool? occupied) {
        if (occupied is { } v) _blocks[blockId] = v;
        else _blocks.TryRemove(blockId, out _);
    }

    /// <summary>
    /// Moves the id-keyed state (a mast's aspect, a block's occupancy and tag, a turnout's position, a route's state) of each item to
    /// the id it has after the batch of <paramref name="identity"/>, all at once so ids can swap. The state of an item the
    /// batch removed is dropped, never carried to another item given its id. An item whose id is unchanged keeps its entry
    /// untouched. Other kinds have no id-keyed state.
    /// </summary>
    public void Rekey(IdentityMap identity) {
        ArgumentNullException.ThrowIfNull(identity);
        Move(_masts, ConfigKind.Signals, identity);
        Move(_blocks, ConfigKind.Blocks, identity);
        Move(_tags, ConfigKind.Blocks, identity);
        Move(_turnoutPositions, ConfigKind.Turnouts, identity);
        Move(_routeStates, ConfigKind.Routes, identity);
    }

    /// <summary>Drops the id-keyed state of a removed entity; nothing for a kind with no id-keyed state.</summary>
    public void Forget(ConfigKind kind, string id) {
        ArgumentNullException.ThrowIfNull(id);
        switch (kind) {
            case ConfigKind.Signals: _masts.TryRemove(id, out _); break;
            case ConfigKind.Blocks:
                _blocks.TryRemove(id, out _);
                _tags.TryRemove(id, out _);
                break;
            case ConfigKind.Turnouts: _turnoutPositions.TryRemove(id, out _); break;
            case ConfigKind.Routes: _routeStates.TryRemove(id, out _); break;
        }
    }

    /// <summary>
    /// Moves everything kept by connection (accessories, sensors, locos, power, the connection's state, reason and version) from
    /// each old connection name to its new one (any case). All are taken out before any is put back, so names can swap.
    /// </summary>
    internal void RenameConnections(IReadOnlyDictionary<string, string> renames) {
        ArgumentNullException.ThrowIfNull(renames);
        if (renames.Count == 0) return;
        var map = renames.ToDictionary(r => Key(r.Key), r => Key(r.Value));
        Rename(_accessories, k => k.Connection, (k, c) => k with { Connection = c }, map);
        Rename(_locos, k => k.Connection, (k, c) => k with { Connection = c }, map);
        Rename(_power, k => k, (_, c) => c, map);
        Rename(_connections, k => k, (_, c) => c, map);
        Rename(_connectionReasons, k => k, (_, c) => c, map);
        Rename(_connectionVersions, k => k, (_, c) => c, map);
    }

    private static void Rename<TKey, T>(ConcurrentDictionary<TKey, T> dictionary, Func<TKey, string> connectionOf, Func<TKey, string, TKey> withConnection,
                                        Dictionary<string, string> map) where TKey : notnull {
        var moving = new List<(TKey Key, T Value)>();
        foreach (var key in dictionary.Keys) {
            if (map.TryGetValue(connectionOf(key), out var to) && dictionary.TryRemove(key, out var value)) moving.Add((withConnection(key, to), value));
        }
        foreach (var (key, value) in moving) dictionary[key] = value;
    }

    /// <summary>
    /// Takes out only the entries whose item was renamed or removed, then puts the renamed ones back under their new ids. An
    /// entry whose id is unchanged is not touched, so a write to it meanwhile stands; nor is a write that reached a new id
    /// first overwritten.
    /// </summary>
    private static void Move<T>(ConcurrentDictionary<string, T> map, ConfigKind kind, IdentityMap identity) {
        var moving = new List<(string Id, T Value)>();
        foreach (var id in map.Keys) {
            var now = identity.NewId(kind, id);
            if (string.Equals(now, id, StringComparison.Ordinal)) continue;
            if (map.TryRemove(id, out var value) && now is not null) moving.Add((now, value));
        }
        foreach (var (id, value) in moving) map.TryAdd(id, value);
    }

    /// <summary>Forgets every sensor value of a connection that is no longer trustworthy (faulted or disconnected).</summary>
    internal void ForgetSensors(string connection) {
        var key = Key(connection);
        foreach (var k in _accessories.Keys)
            if (k.Kind == SensorKind && k.Connection == key) _accessories.TryRemove(k, out _);
    }

    /// <summary>Applies a connection or service event. Non-blocking.</summary>
    internal void Apply(RailwayEvent e) {
        switch (e) {
            case TurnoutChanged t:
                _accessories[(Key(t.Connection), TurnoutKind, t.Address)] = t.State;
                break;
            case LightChanged l:
                _accessories[(Key(l.Connection), LightKind, l.Address)] = l.On;
                break;
            case SensorChanged s:
                _accessories[(Key(s.Connection), SensorKind, s.Number)] = s.Active;
                break;
            case LocoStateChanged loco:
                _locos[(Key(loco.Connection), loco.Address.Address, loco.Address.AddressType)] = loco;
                break;
            case PowerChanged p:
                _power[Key(p.Connection)] = p.On;
                break;
            case ConnectionStateChanged c:
                SetConnection(c.Connection, c.State, c.Reason);
                break;
            case ConnectionVersionRead v:
                _connectionVersions[Key(v.Connection)] = v.Version;
                break;
            case BlockChanged b:
                SetBlock(b.BlockId, b.Occupied);
                break;
            case BlockTagChanged t:
                if (t.Tag is { } tag) _tags[t.BlockId] = tag;
                else _tags.TryRemove(t.BlockId, out _);
                break;
            case TurnoutPositionChanged p:
                _turnoutPositions[p.TurnoutId] = p.State;
                break;
            case SignalChanged m:
                SetMast(m.MastId, m.Aspect);
                break;
            case RouteStateChanged r:
                _routeStates[r.RouteId] = r.State;
                break;
        }
    }
}
