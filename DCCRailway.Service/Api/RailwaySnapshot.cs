using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;

namespace DCCRailway.Service.Api;

/// <summary>The settings and lists of the running config, named as the config files name them (<c>railway.json</c> and one list per kind).</summary>
public sealed record ConfigSnapshot(
    string? Name, string? DefaultThrottleConnection, int RouteStepMs,
    IReadOnlyList<Controller.Connections.Config.ConnectionConfig> Connections, IReadOnlyList<LocoConfig> Locos,
    IReadOnlyList<TurnoutConfig> Turnouts, IReadOnlyList<LightConfig> Lights, IReadOnlyList<SensorConfig> Sensors,
    IReadOnlyList<BlockConfig> Blocks, IReadOnlyList<SignalSystemConfig> SignalSystems, IReadOnlyList<MastConfig> Signals,
    IReadOnlyList<RouteConfig> Routes);

/// <summary>A connection, its state and its power (null: not known).</summary>
public sealed record ConnectionSnapshot(string Id, string Plugin, ConnectionState State, bool? Power, string? Reason);

/// <summary>A loco; speed, direction and functions are null until the loco has been heard from.</summary>
public sealed record LocoSnapshot(string Id, string? Connection, int Address, int? Speed, DCCDirection? Direction, IReadOnlyDictionary<int, bool>? Functions);

/// <summary><paramref name="Commanded"/> is the last command sent (null: none); <paramref name="Position"/> the known position, <see cref="DCCTurnoutState.Unknown"/> when not known.</summary>
public sealed record TurnoutSnapshot(string Id, string Connection, int Address, DCCTurnoutState? Commanded, DCCTurnoutState Position);

/// <summary>A light; <paramref name="On"/> is null when not known.</summary>
public sealed record LightSnapshot(string Id, string Connection, int Address, bool? On);

/// <summary>A sensor; <paramref name="Active"/> is null when not known, and <paramref name="Invalid"/> is true when its address cannot be worked out.</summary>
public sealed record SensorSnapshot(string Id, string Connection, string Input, string Kind, bool? Active, bool Invalid);

/// <summary>A block; <paramref name="Occupied"/> is null when not known.</summary>
public sealed record BlockSnapshot(string Id, IReadOnlyList<string> Sensors, bool? Occupied);

/// <summary>
/// A mast: <paramref name="Aspect"/> is what <c>status</c> shows, the aspect last sent or else the one wanted (null: neither yet);
/// <paramref name="Held"/> whether it is held by hand (a mast without rules always is); <paramref name="InStep"/> whether what it
/// wants has reached the hardware; <paramref name="Wanted"/> the aspect its rules (or hold) want, as <c>signals</c> shows it;
/// <paramref name="Sent"/> the aspect last sent (null: none yet).
/// </summary>
public sealed record SignalSnapshot(string Id, string System, string? Aspect, bool Held, bool InStep, string? Wanted = null, string? Sent = null);

public sealed record RouteSnapshot(string Id, string? Name, RouteState State);

/// <summary>
/// The whole state of the railway at one moment: what the shell's <c>status</c>, <c>blocks</c>, <c>sensors</c>, <c>signals</c>
/// and <c>routes</c> print, plus the config. It is sent first on the event stream and by <c>GET /api/state</c>.
/// <see cref="ConfigVersion"/> counts the edits and restarts applied (<see cref="ConfigStore.Version"/>).
/// Built from lock-free reads and the service's own state reads; it calls no connection. <see cref="Seq"/> is set by the
/// server: the last event sequence number it had stamped before the state was read (0 when not set), so every event with a
/// higher number may or may not be in it, and every event with a lower or equal number is.
/// </summary>
public sealed record RailwaySnapshot(
    ConfigSnapshot Config,
    IReadOnlyList<ConnectionSnapshot> Connections,
    IReadOnlyList<LocoSnapshot> Locos,
    IReadOnlyList<TurnoutSnapshot> Turnouts,
    IReadOnlyList<LightSnapshot> Lights,
    IReadOnlyList<SensorSnapshot> Sensors,
    IReadOnlyList<BlockSnapshot> Blocks,
    IReadOnlyList<SignalSnapshot> Signals,
    IReadOnlyList<RouteSnapshot> Routes,
    long ConfigVersion) {
    /// <summary>The server's event sequence number read before this state (see the type's remarks); 0 when not set.</summary>
    public long Seq { get; init; }

    /// <summary>The snapshot of the store's running service, at the store's current config version.</summary>
    public static RailwaySnapshot Of(ConfigStore store) {
        ArgumentNullException.ThrowIfNull(store);
        // The version first: if an edit lands between the reads, the snapshot is newer than its version, never older.
        var version = store.Version;
        return Of(store.Service, version);
    }

    /// <summary>The snapshot of <paramref name="service"/> (a bare service, for a single-file config), labelled with <paramref name="version"/>.</summary>
    public static RailwaySnapshot Of(RailwayService service, long version) {
        ArgumentNullException.ThrowIfNull(service);
        var config = service.Config;
        var state = service.State;

        var connections = config.Connections
            .Select(c => new ConnectionSnapshot(c.Id, c.Plugin, state.Connection(c.Id), state.Power(c.Id), state.ConnectionReason(c.Id))).ToList();

        var locos = config.Locos.Select(l => {
            var connection = l.Connection ?? config.DefaultThrottleConnection;
            var s = connection is null ? null : state.Loco(connection, l.DccAddress());
            return new LocoSnapshot(l.Id, connection, l.Address, s?.Speed, s?.Direction, s is null ? null : new Dictionary<int, bool>(s.Functions));
        }).ToList();

        var turnouts = config.Turnouts
            .Select(t => new TurnoutSnapshot(t.Id, t.Connection, t.Address, state.Turnout(t.Connection, t.Address), state.TurnoutPosition(t.Id))).ToList();

        var lights = config.Lights.Select(l => new LightSnapshot(l.Id, l.Connection, l.Address, state.Light(l.Connection, l.Address))).ToList();

        var sensors = config.Sensors.Select(s => {
            try {
                var number = ConfigLoader.SensorNumber(s);
                return new SensorSnapshot(s.Id, s.Connection, s.Aiu ?? number.ToString(), s.Kind, state.Sensor(s.Connection, number), false);
            } catch (FormatException) {
                return new SensorSnapshot(s.Id, s.Connection, s.Aiu ?? "?", s.Kind, null, true);
            }
        }).ToList();

        var blocks = config.Blocks.Select(b => new BlockSnapshot(b.Id, b.Sensors, state.Block(b.Id))).ToList();

        var systems = config.Signals.GroupBy(m => m.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().System, StringComparer.Ordinal);
        var signals = service.Signals()
            .Select(x => {
                var sent = state.Mast(x.Mast);
                return new SignalSnapshot(x.Mast, systems.GetValueOrDefault(x.Mast, ""), sent ?? x.Aspect, x.Held, x.InStep, x.Aspect, sent);
            }).ToList();

        var routes = config.Routes.Select(r => new RouteSnapshot(r.Id, r.Name, service.RouteStateOf(r.Id))).ToList();

        var settings = new ConfigSnapshot(config.Name, config.DefaultThrottleConnection, config.RouteStepMs, config.Connections, config.Locos,
            config.Turnouts, config.Lights, config.Sensors, config.Blocks, config.SignalSystems, config.Signals, config.Routes);
        return new RailwaySnapshot(settings, connections, locos, turnouts, lights, sensors, blocks, signals, routes, version);
    }
}
