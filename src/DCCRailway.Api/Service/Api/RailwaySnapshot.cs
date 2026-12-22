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
    IReadOnlyList<RouteConfig> Routes) {
    /// <summary>
    /// The throttle looks the layout defines (the built-in ones are <see cref="ThrottleLooks.BuiltIn"/>); null, and left out of
    /// the JSON, when it defines none, so a layout without looks sends what it always sent.
    /// </summary>
    public IReadOnlyList<ThrottleConfig>? Throttles { get; init; }

    /// <summary>The lines the plan draws track in: the layout's, or the defaults when it defines none. Null only from an older server.</summary>
    public IReadOnlyList<LineConfig>? Lines { get; init; }

    /// <summary>The display settings with every default filled in. Null only from an older server.</summary>
    public DisplayConfig? Display { get; init; }

    /// <summary>The panels; null, and left out of the JSON, when the layout has none.</summary>
    public IReadOnlyList<PanelConfig>? Panels { get; init; }

    /// <summary>The rolling stock; null, and left out of the JSON, when the layout has none (or from an older server).</summary>
    public IReadOnlyList<StockConfig>? Stock { get; init; }

    /// <summary>The trains; null, and left out of the JSON, when the layout has none (or from an older server).</summary>
    public IReadOnlyList<TrainConfig>? Trains { get; init; }

    /// <summary>The layout's own styles (the built-in ones are <see cref="Styles.BuiltIn"/>); null, and left out of the JSON, when it has none.</summary>
    public IReadOnlyList<StyleConfig>? Styles { get; init; }

    /// <summary>The turntables; null, and left out of the JSON, when the layout has none (or from an older server).</summary>
    public IReadOnlyList<TurntableConfig>? Turntables { get; init; }
}

/// <summary>A turntable and the bay its bridge was last matched at (null: not known since start or since its connection was lost).</summary>
public sealed record TurntableSnapshot(string Id, int? Bay);

/// <summary>
/// A connection, its state and its power (null: not known), and its command station's version in words while it is connected
/// (null: not read, or the connection is not up).
/// </summary>
public sealed record ConnectionSnapshot(string Id, string Plugin, ConnectionState State, bool? Power, string? Reason, string? Version = null);

/// <summary>A loco; speed, direction and functions are null until the loco has been heard from.</summary>
public sealed record LocoSnapshot(string Id, string? Connection, int Address, int? Speed, DCCDirection? Direction, IReadOnlyDictionary<int, bool>? Functions);

/// <summary><paramref name="Commanded"/> is the last command sent (null: none); <paramref name="Position"/> the known position, <see cref="DCCTurnoutState.Unknown"/> when not known.</summary>
public sealed record TurnoutSnapshot(string Id, string Connection, int Address, DCCTurnoutState? Commanded, DCCTurnoutState Position);

/// <summary>A light; <paramref name="On"/> is null when not known.</summary>
public sealed record LightSnapshot(string Id, string Connection, int Address, bool? On);

/// <summary>A sensor; <paramref name="Active"/> is null when not known, and <paramref name="Invalid"/> is true when its address cannot be worked out.</summary>
public sealed record SensorSnapshot(string Id, string Connection, string Input, string Kind, bool? Active, bool Invalid);

/// <summary>A block; <paramref name="Occupied"/> is null when not known.</summary>
public sealed record BlockSnapshot(string Id, IReadOnlyList<string> Sensors, bool? Occupied) {
    /// <summary>The train tag set by hand (at most 12 characters); null, and left out of the JSON, when there is none.</summary>
    public string? Tag { get; init; }
}

/// <summary>
/// A mast: <paramref name="Aspect"/> is what <c>status</c> shows, the aspect last sent or else the one wanted (null: neither yet);
/// <paramref name="Held"/> whether it is held by hand (a mast without rules always is); <paramref name="InStep"/> whether what it
/// wants has reached the hardware; <paramref name="Wanted"/> the aspect its rules (or hold) want, as <c>signals</c> shows it;
/// <paramref name="Sent"/> the aspect last sent (null: none yet).
/// </summary>
public sealed record SignalSnapshot(string Id, string System, string? Aspect, bool Held, bool InStep, string? Wanted = null, string? Sent = null);

public sealed record RouteSnapshot(string Id, string? Name, RouteState State);

/// <summary>The layout folder running: its last path segment, and its <c>railway.json</c> name.</summary>
public sealed record LayoutSnapshot(string Folder, string? Name);

/// <summary>
/// The whole state of the railway at one moment: what the shell's <c>status</c>, <c>blocks</c>, <c>sensors</c>, <c>signals</c>
/// and <c>routes</c> print, plus the config. It is sent first on the event stream and by <c>GET /api/state</c>.
/// <see cref="ConfigVersion"/> counts the edits and restarts applied (<c>ConfigStore.Version</c>).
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

    /// <summary>The turntables and where each is; null, and left out of the JSON, when the layout has none (or from an older server).</summary>
    public IReadOnlyList<TurntableSnapshot>? Turntables { get; init; }

    /// <summary>The layout folder running (null: a single-file config, or a snapshot not from a server).</summary>
    public LayoutSnapshot? Layout { get; init; }

    /// <summary>
    /// The open throttle sessions and the locos each holds (null, and left out of the JSON, when none is open). Who holds a
    /// loco is read from here (<c>ThrottleHolders.Of</c>), not kept a second time on the loco.
    /// </summary>
    public IReadOnlyList<ThrottleSessionSnapshot>? Throttles { get; init; }

    /// <summary>
    /// Every sensor number the server has heard on each connection, set up as a sensor or not (what the AIU view shows); null,
    /// and left out of the JSON, when there are none (or from an older server).
    /// </summary>
    public IReadOnlyList<SensorReading>? Readings { get; init; }
}

/// <summary>A sensor number's last reading on a connection: on, off, or not known (null: the connection was lost since).</summary>
public sealed record SensorReading(string Connection, int Number, bool? Active);
