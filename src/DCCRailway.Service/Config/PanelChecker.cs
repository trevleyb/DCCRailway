using DCCRailway.Service.Api;

namespace DCCRailway.Service.Config;

/// <summary>
/// The checker's rules for panels: the grid's size, each piece's type, place, size, rotation and values, what it names
/// (turnouts, blocks, signals, routes, panels, lines, lights and sensors, which must exist), button names, and the panels' file names. Every message is
/// about one panel (kind <c>panels</c>, its id), and names a piece by its 1-based place in the panel's list.
/// </summary>
internal static class PanelChecker {
    public static void Check(RailwayConfig c, Action<string, string?, string?> fail) {
        var kind = ApiJson.KindPath(ConfigKind.Panels);
        var turnouts = c.Turnouts.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        var blocks = c.Blocks.Select(b => b.Id).ToHashSet(StringComparer.Ordinal);
        var signals = c.Signals.Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
        var routes = c.Routes.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        var panels = c.Panels.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        var lines = c.EffectiveLines.Select(l => l.Id).ToHashSet(StringComparer.Ordinal);
        var lights = c.Lights.Select(l => l.Id).ToHashSet(StringComparer.Ordinal);
        var sensors = c.Sensors.Select(x => x.Id).ToHashSet(StringComparer.Ordinal);
        var turntables = c.Turntables.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var panel in c.Panels) {
            if (!seen.Add(panel.Id)) {
                fail($"duplicate panel '{panel.Id}'", kind, panel.Id);
                continue;
            }
            void Fail(string text) => fail($"panel '{panel.Id}': {text}", kind, panel.Id);

            var file = ConfigKinds.PanelFile(panel.Id);
            if (file == $"{ConfigKinds.PanelsFolder}/.json") Fail("its id gives no file name; use letters or digits");
            else if (files.TryGetValue(file, out var other)) fail($"panels '{other}' and '{panel.Id}' would share the file {file}", kind, panel.Id);
            else files[file] = panel.Id;

            if (panel.Cols is < 1 or > PanelConfig.MaxSize || panel.Rows is < 1 or > PanelConfig.MaxSize) {
                Fail($"cols and rows must be 1 to {PanelConfig.MaxSize}");
                continue;
            }

            var buttons = panel.Pieces.Where(p => p.Type == PieceTypes.Button && !string.IsNullOrEmpty(p.Name)).Select(p => p.Name!).ToList();
            foreach (var twice in buttons.GroupBy(b => b, StringComparer.Ordinal).Where(g => g.Count() > 1)) Fail($"two buttons are named '{twice.Key}'");
            var buttonNames = buttons.ToHashSet(StringComparer.Ordinal);

            for (var i = 0; i < panel.Pieces.Count; i++) {
                var p = panel.Pieces[i];
                if (p is null) {
                    Fail($"piece {i + 1} is empty");
                    continue;
                }
                if (!PieceTypes.All.Contains(p.Type, StringComparer.Ordinal)) {
                    Fail($"piece {i + 1} has an unknown type '{p.Type}'");
                    continue;
                }
                void Piece(string text) => Fail($"piece {i + 1} ({p.Type}) {text}");
                void Needs(string field, string? value) {
                    if (string.IsNullOrWhiteSpace(value)) Piece($"needs a {field}");
                }
                void Names(string noun, string? id, HashSet<string> known) {
                    if (!string.IsNullOrWhiteSpace(id) && !known.Contains(id)) Piece($"names unknown {noun} '{id}'");
                }
                void Choice(string field, string? value, IReadOnlyList<string> values) {
                    if (value is not null && !values.Contains(value, StringComparer.Ordinal))
                        Piece($"{field} must be one of {string.Join(", ", values)}, got '{value}'");
                }
                void Colour(string? value) {
                    if (value is not null && !ConfigValidator.IsColour(value)) Piece($"colour '{value}' is not #RRGGBB or #RRGGBBAA");
                }

                var width = p.Width ?? 1;
                var height = p.Height ?? 1;
                if (p.Col < 0 || p.Row < 0 || width < 1 || height < 1 || p.Col + width > panel.Cols || p.Row + height > panel.Rows)
                    Piece($"is outside the {panel.Cols} by {panel.Rows} grid");
                if (p.Rotation is { } r && (r is < 0 or > 315 || r % 45 != 0)) Piece($"rotation must be 0 to 315 in steps of 45, got {r}");
                if (p.Opacity is < 0 or > 1) Piece($"opacity must be 0 to 1, got {p.Opacity}");
                if (!PieceTypes.Resizable.Contains(p.Type) && (width != 1 || height != 1)) Piece("is always one cell");
                if (!PieceTypes.TwoTurnouts.Contains(p.Type) && p.Turnout2 is not null) Piece("only a 3-way or slip has a second turnout");
                if (p.Turnout2 is not null && p.Turnout2 == p.Turnout) Piece($"has {p.Turnout} as both its turnouts");
                if (p.Type != PieceTypes.Slip && p.Double is not null) Piece("only a slip can be double");
                Colour(p.Color);

                switch (p.Type) {
                    case PieceTypes.Button:
                        Needs("name", p.Name);
                        foreach (var a in p.Turnouts ?? []) {
                            Names("turnout", a.Turnout, turnouts);
                            Choice("whenOn", a.WhenOn, PieceTypes.TurnoutPositions);
                            Choice("whenOff", a.WhenOff, PieceTypes.TurnoutPositions);
                        }
                        foreach (var a in p.Buttons ?? []) {
                            Names("button", a.Button, buttonNames);
                            Choice("whenOn", a.WhenOn, PieceTypes.ButtonStates);
                            Choice("whenOff", a.WhenOff, PieceTypes.ButtonStates);
                        }
                        break;
                    case PieceTypes.Text:
                        Needs("text", p.Text);
                        Choice("align", p.Align, PieceTypes.Aligns);
                        break;
                    case PieceTypes.Signal:
                        Needs("signal", p.Signal);
                        break;
                    case PieceTypes.Route:
                        Needs("route", p.Route);
                        break;
                    case PieceTypes.Link:
                        Needs("panel", p.Panel);
                        break;
                    case PieceTypes.Switch:
                        Needs("light", p.Light);
                        break;
                    case PieceTypes.Turntable:
                        Needs("turntable", p.Turntable);
                        break;
                    case PieceTypes.Light:
                        var hasLight = !string.IsNullOrWhiteSpace(p.Light);
                        var hasSensor = !string.IsNullOrWhiteSpace(p.Sensor);
                        if (hasLight && hasSensor) Piece("names a light or a sensor, not both");
                        else if (!hasLight && !hasSensor) Piece("needs a light or a sensor");
                        break;
                }
                Names("turnout", p.Turnout, turnouts);
                Names("turnout", p.Turnout2, turnouts);
                Names("block", p.Block, blocks);
                Names("signal", p.Signal, signals);
                Names("route", p.Route, routes);
                Names("panel", p.Panel, panels);
                Names("line", p.Line, lines);
                Names("light", p.Light, lights);
                Names("sensor", p.Sensor, sensors);
                Names("turntable", p.Turntable, turntables);
            }
        }
    }
}
