using System.Globalization;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;
using DCCRailway.Service.Rules;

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
        ConnectionVersionRead v  => $"connection {v.Connection} command station {v.Version}",
        CommandFailed f          => $"command failed on {f.Connection}: {f.Command}: {f.Error}",
        BlockChanged b           => $"block {b.BlockId} {(b.Occupied is null ? "unknown" : b.Occupied.Value ? "occupied" : "clear")}",
        BlockTagChanged t        => t.Tag is null ? $"block {t.BlockId} tag cleared" : $"block {t.BlockId} tagged {t.Tag}",
        TurnoutPositionChanged p => $"turnout {p.TurnoutId} position {TurnoutText(p.State)} ({p.Source.ToString().ToLowerInvariant()})",
        TurnoutFeedbackMismatch m => $"turnout {m.TurnoutId} feedback mismatch: commanded {TurnoutText(m.Commanded)}, sensor reports {TurnoutText(m.Reported)}",
        SignalChanged m          => $"{m.MastId} → {m.Aspect}{(m.Held ? " (held)" : m.Reason is { Length: > 0 } why ? $" ({why})" : "")}",
        RouteStateChanged r      => $"route {r.RouteId} {r.State.ToString().ToLowerInvariant()}",
        TurntableChanged t       => t.Bay is { } bay ? $"turntable {t.TurntableId} at bay {bay}" : $"turntable {t.TurntableId} position not known",
        SignalStateChanged m     => $"{m.MastId} wants {m.Wanted ?? "nothing"}{(m.Held ? " (held)" : "")}, {(m.InStep ? "in step" : "not in step")}",
        ConfigChanged c          => ConfigChangedText(c),
        CvProgress p             => $"cv {p.Cv} {(p.Value is { } v && p.Error is null ? "" : "not ")}{(p.Write ? "written" : "read")}{(p.Track == CvProgress.Main ? " on the main" : "")} on {p.Connection}: {(p.Error ?? p.Value?.ToString())}",
        ServiceRestarted         => "service restarted",
        RestartRequired r        => $"restart required: {r.Reason}; run restart",
        _                        => e.ToString()
    };

    /// <summary>Kinds in file order (the lists, then railway and rules, then anything else by name), each followed by its renames.</summary>
    private static string ConfigChangedText(ConfigChanged c) {
        var order = Enum.GetValues<ConfigKind>().Select(ConfigKindName).Concat(["railway", "rules"]).ToList();
        var parts = c.Kinds.OrderBy(k => order.IndexOf(k) is var i and >= 0 ? i : order.Count).ThenBy(k => k, StringComparer.Ordinal).Select(kind => {
            var renames = c.Renames.Where(r => ConfigKindName(r.Kind) == kind).Select(r => $"{r.OldId} → {r.NewId}").ToList();
            return renames.Count == 0 ? kind : $"{kind} ({string.Join(", ", renames)})";
        });
        return $"config changed: {string.Join(", ", parts)}";
    }

    private static string ConfigKindName(ConfigKind kind) => ConfigKinds.PathName(kind);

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
