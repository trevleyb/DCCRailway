using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;
using DCCRailway.Web.Components;

namespace DCCRailway.Web.State;

/// <summary>
/// One line of the live log: the event's number, when it happened, its connection (null for one the service raised), what
/// happened in plain words, and what caused it (null when not known).
/// </summary>
public sealed record LogLine(long Seq, DateTimeOffset At, string? Connection, string What, string? Cause);

/// <summary>Events as lines of the live log, in plain words and with the names the layout's config gives.</summary>
public static class LogLines {
    /// <summary>The name a client gives itself in the web app (see the client's <c>clientName</c>).</summary>
    public const string WebAppClient = "web app";

    /// <summary>Event <paramref name="seq"/> as a log line, naming items as <paramref name="c"/> does.</summary>
    public static LogLine Describe(long seq, RailwayEvent e, ConfigSnapshot c) {
        ArgumentNullException.ThrowIfNull(e);
        ArgumentNullException.ThrowIfNull(c);
        return new LogLine(seq, e.At, string.IsNullOrEmpty(e.Connection) ? null : e.Connection, What(e, c), Cause(e.Cause));
    }

    private static string CvVerb(CvProgress p) => p.Write ? "written" : "read";

    private static string CvDone(CvProgress p) => CvVerb(p) + (p.Track == CvProgress.Main ? " on the main" : "");

    private static string What(RailwayEvent e, ConfigSnapshot c) => e switch {
        TurnoutPositionChanged t => $"Turnout {Turnout(c, t.TurnoutId)} {Position(t.State)}",
        TurnoutChanged t => $"Turnout {Addressed(c.Turnouts.FirstOrDefault(x => Same(x.Connection, t.Connection) && x.Address == t.Address), t.Connection, t.Address)} {Position(t.State)}",
        LightChanged l => $"Light {Addressed(c.Lights.FirstOrDefault(x => Same(x.Connection, l.Connection) && x.Address == l.Address), l.Connection, l.Address)} {(l.On ? "on" : "off")}",
        SensorChanged s => $"Sensor {Sensor(c, s)} {(s.Active ? "active" : "clear")}",
        BlockChanged b => $"Block {Chips.Label(b.BlockId, c.Blocks.FirstOrDefault(x => x.Id == b.BlockId)?.Name)} {b.Occupied switch { true => "occupied", false => "clear", null => "not known" }}",
        SignalChanged s => $"Signal {Chips.Label(s.MastId, c.Signals.FirstOrDefault(x => x.Id == s.MastId)?.Name)} shows {s.Aspect}" + (s.Held ? ", held" : ""),
        RouteStateChanged r => $"Route {Chips.Label(r.RouteId, c.Routes.FirstOrDefault(x => x.Id == r.RouteId)?.Name)} {r.State switch { RouteState.Active => "set", RouteState.Setting => "setting", _ => "not set" }}",
        LocoStateChanged l => $"Loco {Loco(c, l)} speed {l.Speed} {l.Direction.ToString().ToLowerInvariant()}",
        TurntableChanged t => $"Turntable {Chips.Label(t.TurntableId, (c.Turntables ?? []).FirstOrDefault(x => x.Id == t.TurntableId)?.Name)} " +
                              (t.Bay is { } bay ? $"at bay {bay}" : "position not known"),
        PowerChanged p => p.On ? "Power on" : "Power off",
        ConnectionStateChanged s => s.State == ConnectionState.Connected
            ? $"Connection {s.Connection} connected"
            : $"Connection {s.Connection} lost" + (string.IsNullOrWhiteSpace(s.Reason) ? "" : $": {s.Reason}"),
        ConnectionVersionRead v => $"Connection {v.Connection}: command station {v.Version}",
        CommandFailed f => $"Command failed: {f.Command}: {f.Error}",
        ConfigChanged => "The layout's config changed",
        CvProgress p => $"CV {p.Cv} {(p.Value is { } v && p.Error is null ? $"{CvDone(p)}: {v}" : $"not {CvVerb(p)}: {p.Error}")}",
        ThrottleSessionChanged t => $"Throttle {t.Name} " + (t.Open, t.Reason) switch {
            (true, ThrottleSessionChanged.Opened) => "opened",
            (true, _) => t.Locos.Count == 0 ? "holds no loco" : "holds " + string.Join(", ", t.Locos.Select(id => Chips.Label(id, c.Locos.FirstOrDefault(l => l.Id == id)?.Name))),
            (false, ThrottleSessionChanged.Lapsed) => "stopped answering",
            (false, ThrottleSessionChanged.Switched) => "ended: layout switched",
            (false, _) => "ended"
        },
        _ => e.GetType().Name
    };

    private static string? Cause(EventCause? cause) => cause switch {
        { Kind: EventCause.Route, Id: { } route } => $"by route {route}",
        { Kind: EventCause.Client, Id: WebAppClient } => "by the web app",
        { Kind: EventCause.Client, Id: { Length: > 0 } client } => $"by {client}",
        { Kind: EventCause.Client } => "by a client",
        { Kind: EventCause.Session, Id: { Length: > 0 } name } => $"by throttle {name}",
        { Kind: EventCause.Startup } => "at start-up",
        { Kind: EventCause.Hardware } => "from the layout",
        _ => null
    };

    private static string Position(DCCTurnoutState state) => state switch {
        DCCTurnoutState.Thrown => "thrown",
        DCCTurnoutState.Closed => "normal",
        _ => "not known"
    };

    private static string Turnout(ConfigSnapshot c, string id) => Chips.Label(id, c.Turnouts.FirstOrDefault(x => x.Id == id)?.Name);

    /// <summary>The configured item's label, or <c>connection:address</c> when the config has none there.</summary>
    private static string Addressed(AddressedConfig? item, string connection, int address) =>
        item is null ? $"{connection}:{address}" : Chips.Label(item.Id, item.Name);

    private static string Sensor(ConfigSnapshot c, SensorChanged s) =>
        c.Sensors.FirstOrDefault(x => Same(x.Connection, s.Connection) && x.Number == s.Number) is { } sensor
            ? Chips.Label(sensor.Id, sensor.Name)
            : $"{s.Connection}:{s.Number}";

    /// <summary>The loco configured on the event's connection (its own, or the default throttle connection) at its address; else the address.</summary>
    private static string Loco(ConfigSnapshot c, LocoStateChanged e) =>
        c.Locos.FirstOrDefault(l => Same(l.Connection ?? c.DefaultThrottleConnection ?? "", e.Connection)
                                    && l.DccAddress().Address == e.Address.Address && l.DccAddress().AddressType == e.Address.AddressType) is { } loco
            ? Chips.Label(loco.Id, loco.Name)
            : e.Address.Address.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
