using System.Globalization;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Events;

namespace DCCRailway.Cli.Shell;

/// <summary>One-line, human-readable text for a <see cref="RailwayEvent"/> (used by <c>watch</c>).</summary>
public static class EventFormatter {
    public static string Format(RailwayEvent e) =>
        $"{e.At.ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture)}  {Describe(e)}";

    public static string Describe(RailwayEvent e) => e switch {
        SensorChanged s          => $"sensor {Name(e, s.Number)} {(s.Active ? "active" : "inactive")}",
        TurnoutChanged t         => $"turnout {Name(e, t.Address)} {TurnoutText(t.State)}",
        LightChanged l           => $"light {Name(e, l.Address)} {(l.On ? "on" : "off")}",
        SignalAspectSent a       => $"signal {Name(e, a.Address)} aspect {a.Aspect}",
        LocoStateChanged l       => $"loco {Name(e, l.Address.Address)} speed {l.Speed} {DirectionText(l.Direction)}{FunctionsText(l.Functions)} ({l.Source.ToString().ToLowerInvariant()})",
        PowerChanged p           => $"power {p.Connection} {(p.On ? "on" : "off")}",
        ConnectionStateChanged c => $"connection {c.Connection} {c.State.ToString().ToLowerInvariant()}{(c.Reason is { Length: > 0 } r ? $": {r}" : "")}",
        CommandFailed f          => $"command failed on {f.Connection}: {f.Command}: {f.Error}",
        BlockChanged b           => $"block {b.BlockId} {(b.Occupied is null ? "unknown" : b.Occupied.Value ? "occupied" : "clear")}",
        TurnoutPositionChanged p => $"turnout {p.TurnoutId} position {TurnoutText(p.State)} ({p.Source.ToString().ToLowerInvariant()})",
        TurnoutFeedbackMismatch m => $"turnout {m.TurnoutId} feedback mismatch: commanded {TurnoutText(m.Commanded)}, sensor reports {TurnoutText(m.Reported)}",
        SignalChanged m          => $"{m.MastId} → {m.Aspect}{(m.Held ? " (held)" : m.Reason is { Length: > 0 } why ? $" ({why})" : "")}",
        _                        => e.ToString()
    };

    public static string TurnoutText(DCCTurnoutState state) => state switch {
        DCCTurnoutState.Closed => "normal",
        DCCTurnoutState.Thrown => "thrown",
        _                      => "unknown"
    };

    public static string DirectionText(DCCDirection direction) => direction switch {
        DCCDirection.Forward => "fwd",
        DCCDirection.Reverse => "rev",
        _                    => "stop"
    };

    public static string FunctionsText(IReadOnlyDictionary<int, bool> functions) {
        var on = functions.Where(f => f.Value).Select(f => f.Key).Order().ToArray();
        return on.Length == 0 ? "" : $" fn {string.Join(',', on)}";
    }

    private static string Name(RailwayEvent e, int address) =>
        e.EntityId is { } id ? $"{id} ({e.Connection}:{address})" : $"{e.Connection}:{address}";
}
