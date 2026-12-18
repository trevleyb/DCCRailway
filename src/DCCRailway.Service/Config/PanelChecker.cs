using DCCRailway.Service.Api;

namespace DCCRailway.Service.Config;

/// <summary>
/// The checker's rules for panels: the grid's size, each piece's type, place, rotation and values, what it names (turnouts,
/// blocks, signals, routes, panels and lines, which must exist), button names, and the panels' file names. Every message is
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
                Colour(p.Color);
                Colour(p.Fill);
                Colour(p.BorderColor);
                Colour(p.EndColor);

                switch (p.Type) {
                    case PieceTypes.TurnoutButton:
                        // Like a drawn turnout, a turnout button may name none yet: it does nothing until it is given one.
                        Choice("litWhen", p.LitWhen, PieceTypes.LitWhen);
                        break;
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
                    case PieceTypes.Label:
                        Needs("text", p.Text);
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
                    case PieceTypes.Straight:
                        Choice("style", p.Style, PieceTypes.Styles);
                        break;
                }
                Names("turnout", p.Turnout, turnouts);
                Names("block", p.Block, blocks);
                Names("signal", p.Signal, signals);
                Names("route", p.Route, routes);
                Names("panel", p.Panel, panels);
                Names("line", p.Line, lines);
            }
        }
    }
}
