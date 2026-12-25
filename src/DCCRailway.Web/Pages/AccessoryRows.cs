using System.Globalization;
using DCCRailway.Common.Types;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.Components;
using DCCRailway.Web.State;

namespace DCCRailway.Web.Pages;

/// <summary>
/// Each accessory kind's table columns and details (prototype §2, §2b). Every kind has the same seven columns in the same
/// order: Name, Area, how it is wired (blocks: the detector), two that fit the kind, Now, and the row's one action. A fact that
/// is not known, or does not apply, is null (the page draws a dash).
/// </summary>
internal static class AccessoryRows {
    /// <summary>A row's text cells: the name, area, wiring and the kind's two own columns.</summary>
    internal sealed record Cells(string Name, string? Area, string? Wired, string? A, string? B);

    /// <summary>The headings, the action column's empty.</summary>
    internal static string[] Headings(StateKind kind) => kind switch {
        StateKind.Turnout   => ["Name", "Area", "Wired to", "Feedback", "Routes", "Now", ""],
        StateKind.Light     => ["Name", "Area", "Wired to", "Output", "Used by", "Now", ""],
        StateKind.Sensor    => ["Name", "Area", "Wired to", "Sensor no.", "Used by", "Now", ""],
        StateKind.Signal    => ["Name", "Area", "Wired to", "Mast", "Protects", "Now", ""],
        StateKind.Block     => ["Name", "Area", "Detector", "Length", "Train", "Now", ""],
        StateKind.Turntable => ["Name", "Area", "Wired to", "Bays", "Bridge", "Now", ""],
        _                   => ["Name", "Area", "Wired to", "", "", "Now", ""]
    };

    /// <summary>"t1 Main crossover", or the id alone.</summary>
    internal static string NameOf(BoardItem item) => string.IsNullOrWhiteSpace(item.Name) ? item.Id : $"{item.Id} {item.Name}";

    internal static Cells Of(RailwaySnapshot s, BoardItem item) {
        var name = NameOf(item);
        var area = string.IsNullOrWhiteSpace(item.Area) ? null : item.Area;
        var c = s.Config;
        return item.Kind switch {
            StateKind.Turnout when c.Turnouts.FirstOrDefault(x => x.Id == item.Id) is { } t =>
                new Cells(name, area, $"{t.Connection}, accessory {t.Address}", Blank(t.Feedback), Join(RoutesOf(s, t.Id))),
            StateKind.Light when c.Lights.FirstOrDefault(x => x.Id == item.Id) is { } l =>
                new Cells(name, area, $"{l.Connection}, accessory {l.Address}", Output(l), Join(PanelsShowing(s, p => p.Light == l.Id))),
            StateKind.Sensor when c.Sensors.FirstOrDefault(x => x.Id == item.Id) is { } x =>
                new Cells(name, area, SensorWired(x), x.Number?.ToString(CultureInfo.InvariantCulture), Join(SensorUsers(s, x.Id))),
            StateKind.Signal when c.Signals.FirstOrDefault(x => x.Id == item.Id) is { } m =>
                new Cells(name, area, m.Heads.FirstOrDefault() is { Address: { } a } h ? $"{h.Connection}, accessory {a}" : null, Mast(m), null),
            StateKind.Block when c.Blocks.FirstOrDefault(x => x.Id == item.Id) is { } b =>
                new Cells(name, area, Join(b.Sensors), Length(b.Length), Blank(s.Blocks.FirstOrDefault(x => x.Id == b.Id)?.Tag)),
            StateKind.Turntable when (c.Turntables ?? []).FirstOrDefault(x => x.Id == item.Id) is { } tt =>
                new Cells(name, area, Blank(tt.Connection), tt.Bays.Count.ToString(CultureInfo.InvariantCulture), null),
            _ => new Cells(name, area, null, null, null)
        };
    }

    /// <summary>The picked row's details: the kind's facts, in the prototype's order.</summary>
    internal static IReadOnlyList<(string, string?)> Facts(RailwaySnapshot s, BoardItem item, StateWords words) {
        var c = s.Config;
        switch (item.Kind) {
            case StateKind.Turnout when c.Turnouts.FirstOrDefault(x => x.Id == item.Id) is { } t: {
                var routes = RoutesOf(s, t.Id).Count;
                return [
                    ("Moves", $"Accessory {t.Address} on {t.Connection}"),
                    ("Position reported by", Blank(t.Feedback) ?? "Nothing yet. Shown as last commanded."),
                    ("When the layout starts", t.StartupState() is { } start ? $"Set to {Chips.Say(words.Turnout(start))}" : "Left as it is"),
                    ("Used by", routes switch { 0 => null, 1 => "1 route", _ => $"{routes} routes" })
                ];
            }
            case StateKind.Light when c.Lights.FirstOrDefault(x => x.Id == item.Id) is { } l:
                return [("Switches", $"Accessory {l.Address} on {l.Connection}"), ("Output", Output(l))];
            case StateKind.Sensor when c.Sensors.FirstOrDefault(x => x.Id == item.Id) is { } x:
                return [("Reads", SensorReads(x)), ("Used by", Join(SensorUsers(s, x.Id)))];
            case StateKind.Signal when c.Signals.FirstOrDefault(x => x.Id == item.Id) is { } m: {
                var snap = s.Signals.FirstOrDefault(x => x.Id == m.Id);
                return [
                    ("Shows", Blank(snap?.Aspect) ?? Chips.Say(words.NotKnown)),
                    ("Rule book", m.System),
                    ("Held by hand", snap is null ? null : snap.Held ? "Yes" : "No")
                ];
            }
            case StateKind.Block when c.Blocks.FirstOrDefault(x => x.Id == item.Id) is { } b:
                return [("Detected by", Join(b.Sensors)), ("Train", Blank(s.Blocks.FirstOrDefault(x => x.Id == b.Id)?.Tag))];
            case StateKind.Turntable when (c.Turntables ?? []).FirstOrDefault(x => x.Id == item.Id) is { } tt: {
                var at = (s.Turntables ?? []).FirstOrDefault(x => x.Id == tt.Id)?.Bay;
                return [
                    ("Bays", tt.Bays.Count == 0 ? null : $"{tt.Bays.Count}, numbered from the lead"),
                    ("Turns by", Blank(tt.Connection)),
                    ("Now", at is { } bay ? $"Bay {bay}" : null)
                ];
            }
            default:
                return [];
        }
    }

    // ---- the pieces

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static string? Join(IReadOnlyCollection<string> items) => items.Count == 0 ? null : string.Join(", ", items);

    private static string? Length(double? metres) =>
        metres is { } m and > 0 ? m.ToString("0.#", CultureInfo.InvariantCulture) + " m" : null;

    /// <summary>"2 heads, US".</summary>
    private static string Mast(MastConfig m) => $"{m.Heads.Count} {(m.Heads.Count == 1 ? "head" : "heads")}, {m.System}";

    /// <summary>The names of the routes that set the turnout, in config order.</summary>
    private static IReadOnlyList<string> RoutesOf(RailwaySnapshot s, string turnout) =>
        s.Config.Routes.Where(r => r.Turnouts.Any(t => t.Turnout == turnout)).Select(r => Blank(r.Name) ?? r.Id).ToList();

    /// <summary>The names of the panels with a piece the test picks.</summary>
    private static IReadOnlyList<string> PanelsShowing(RailwaySnapshot s, Func<PieceConfig, bool> shows) =>
        (s.Config.Panels ?? []).Where(p => p.Pieces.Any(shows)).Select(p => Blank(p.Name) ?? p.Id).ToList();

    /// <summary>The blocks a sensor detects, then the turnouts it reports for: "Block C, t2 feedback".</summary>
    private static IReadOnlyList<string> SensorUsers(RailwaySnapshot s, string sensor) => [
        .. s.Config.Blocks.Where(b => b.Sensors.Contains(sensor)).Select(b => Blank(b.Name) ?? b.Id),
        .. s.Config.Turnouts.Where(t => t.Feedback == sensor).Select(t => $"{t.Id} feedback")
    ];

    /// <summary>R13: what a light's output does: "Inverted" (wired the other way round) or "As wired". Lights are not set at start.</summary>
    private static string Output(LightConfig l) => l.Invert ? "Inverted" : "As wired";

    /// <summary>"sim, input 3", "cab, AIU cab 4, input 8", or "sim, no input set".</summary>
    private static string SensorWired(SensorConfig x) =>
        Aiu(x.Aiu) is var (cab, pin) ? $"{x.Connection}, AIU cab {cab}, input {pin}"
        : x.Number is { } n ? $"{x.Connection}, input {n}" : $"{x.Connection}, no input set";

    /// <summary>"Input 3 on sim", "Input 8 of the AIU at cab 4", or "No input set on sim".</summary>
    private static string SensorReads(SensorConfig x) =>
        Aiu(x.Aiu) is var (cab, pin) ? $"Input {pin} of the AIU at cab {cab}"
        : x.Number is { } n ? $"Input {n} on {x.Connection}" : $"No input set on {x.Connection}";

    /// <summary>An AIU address "4:8" as its cab and input; null when there is none or it does not read.</summary>
    private static (string Cab, string Pin)? Aiu(string? aiu) {
        if (string.IsNullOrWhiteSpace(aiu)) return null;
        var parts = aiu.Split(':', 2, StringSplitOptions.TrimEntries);
        return parts.Length == 2 && parts[0].Length > 0 && parts[1].Length > 0 ? (parts[0], parts[1]) : null;
    }
}
