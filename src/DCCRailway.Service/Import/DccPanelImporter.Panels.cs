using System.Text.Json;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;

namespace DCCRailway.Service.Import;

/// <summary>
/// The panels of a DCCPanelController file: each entity becomes a piece that keeps its meaning (track, turnouts, buttons and what
/// they do, labels, text and shapes). The panels' own colours are not kept: the layout's lines and display settings draw them.
/// Track on the file's main line or branch line names the line <c>main</c> or <c>branch</c>, which is offered in the first panel's
/// colours when the layout has no such line. A piece keeps only references the batch can satisfy: a turnout or block that is
/// neither in the layout nor imported, or a button not on the panel, is dropped (with a notice), as is a piece outside its grid,
/// and a rotation is rounded to the nearest 45 degrees, so one odd entity never stops the whole import.
/// </summary>
public sealed partial class DccPanelImporter {
    public const string PanelColoursNotice = "the panels' own colours were not imported: the layout's lines and display settings are used";
    private const string MainLine = "main", BranchLine = "branch";

    private static void ProposePanels(JsonElement root, ImportPlanner planner, List<ImportNotice> notices,
        IReadOnlySet<string> turnouts, IReadOnlySet<string> blocks) {
        if (!root.TryGetProperty("Panels", out var list) || list.ValueKind != JsonValueKind.Array) return;
        var panels = new List<PanelConfig>();
        var lineColours = new Dictionary<string, string>(StringComparer.Ordinal); // from the first panel that gives each
        foreach (var p in list.EnumerateArray()) {
            if (p.ValueKind != JsonValueKind.Object || Text(p, "Id")?.Trim() is not { Length: > 0 } id) continue;
            if (Colour(p, "MainLineColor") is { } main) lineColours.TryAdd(MainLine, main);
            if (Colour(p, "BranchLineColor") is { } branch) lineColours.TryAdd(BranchLine, branch);

            var pieces = new List<PieceConfig>();
            var leftOut = new Dictionary<string, int>(StringComparer.Ordinal);
            if (p.TryGetProperty("Entities", out var entities) && entities.ValueKind == JsonValueKind.Array) {
                foreach (var e in entities.EnumerateArray()) {
                    if (e.ValueKind != JsonValueKind.Object) continue;
                    if (Piece(e) is { } piece) pieces.Add(piece);
                    else {
                        var type = Text(e, "Type") ?? "untyped";
                        leftOut[type] = leftOut.GetValueOrDefault(type) + 1;
                    }
                }
            }
            foreach (var (type, n) in leftOut) {
                notices.Add(new ImportNotice($"{n} {type} pieces on panel '{id}' left out: this version does not draw them", ConfigKind.Panels, [id]));
            }
            var cols = Int(p, "Cols") ?? 0;
            var rows = Int(p, "Rows") ?? 0;
            var (kept, dropped, outside) = Fit(pieces, cols, rows, turnouts, blocks);
            if (dropped > 0) {
                notices.Add(new ImportNotice($"{dropped} references on panel '{id}' to turnouts, blocks or buttons not imported were dropped", ConfigKind.Panels, [id]));
            }
            if (outside > 0) notices.Add(new ImportNotice($"{outside} pieces on panel '{id}' outside its grid left out", ConfigKind.Panels, [id]));
            panels.Add(new PanelConfig(id, cols, rows, kept) { Order = Int(p, "SortOrder") });
        }
        if (panels.Count == 0) return;

        // The lines first, so a panel's pieces name lines the batch adds.
        foreach (var (line, name, width) in new[] { (MainLine, "Main line", 6), (BranchLine, "Branch line", 4) }) {
            if (!panels.Any(x => x.Pieces.Any(piece => piece.Line == line))) continue;
            var proposed = new LineConfig(line, lineColours.GetValueOrDefault(line, line == MainLine ? "#2E7D32" : "#000000"), width) { Name = name };
            // A line the layout has is kept as the user left it.
            planner.Offer(ConfigKind.Lines, proposed, (old, _) => old, line, null, null, null);
        }
        foreach (var panel in panels) {
            // The importer sets the grid and pieces: a name or note the user gave the panel is kept.
            planner.Offer(ConfigKind.Panels, panel, (old, p) => p with { Name = old.Name, Note = old.Note }, panel.Id, null, null, null);
        }
        notices.Add(new ImportNotice(PanelColoursNotice, ConfigKind.Panels, [.. panels.Select(x => x.Id)]));
    }

    /// <summary>
    /// The pieces the checker will accept: each turnout, block or button reference the batch cannot satisfy is dropped (counted in
    /// <c>Dropped</c>), a piece outside the grid is left out (counted in <c>Outside</c>), and a rotation is rounded to 45 degrees.
    /// </summary>
    private static (List<PieceConfig> Kept, int Dropped, int Outside) Fit(List<PieceConfig> pieces, int cols, int rows,
        IReadOnlySet<string> turnouts, IReadOnlySet<string> blocks) {
        var buttons = pieces.Where(x => x.Type == PieceTypes.Button && x.Name is not null).Select(x => x.Name!).ToHashSet(StringComparer.Ordinal);
        var dropped = 0;
        var outside = 0;
        string? Known(string? id, IReadOnlySet<string> known) {
            if (id is null || known.Contains(id)) return id;
            dropped++;
            return null;
        }
        List<T>? Only<T>(IReadOnlyList<T>? actions, Func<T, string> id, IReadOnlySet<string> known) {
            if (actions is null) return null;
            var kept = actions.Where(a => known.Contains(id(a))).ToList();
            dropped += actions.Count - kept.Count;
            return kept.Count > 0 ? kept : null;
        }
        var result = new List<PieceConfig>();
        foreach (var x in pieces) {
            int width = x.Width ?? 1, height = x.Height ?? 1;
            if (x.Col < 0 || x.Row < 0 || width < 1 || height < 1 || x.Col + width > cols || x.Row + height > rows) {
                outside++;
                continue;
            }
            var rotation = x.Rotation is { } r ? ((int)Math.Round(r / 45.0) * 45 % 360 + 360) % 360 : 0;
            result.Add(x with {
                Rotation = rotation == 0 ? null : rotation,
                Turnout = Known(x.Turnout, turnouts),
                Block = Known(x.Block, blocks),
                Turnouts = Only(x.Turnouts, a => a.Turnout, turnouts),
                Buttons = Only(x.Buttons, a => a.Button, buttons),
            });
        }
        return (result, dropped, outside);
    }

    /// <summary>The piece an entity becomes; null for an entity type this version does not draw.</summary>
    private static PieceConfig? Piece(JsonElement e) {
        var type = Text(e, "Type") switch {
            "StraightEntity"      => PieceTypes.Straight,
            "CornerEntity"        => PieceTypes.Corner,
            "LeftTurnoutEntity"   => PieceTypes.TurnoutLeft,
            "RightTurnoutEntity"  => PieceTypes.TurnoutRight,
            "TurnoutButtonEntity" => PieceTypes.TurnoutButton,
            "ActionButtonEntity"  => PieceTypes.Button,
            "CircleLabelEntity"   => PieceTypes.Label,
            "TextEntity"          => PieceTypes.Text,
            "RectangleEntity"     => PieceTypes.Rectangle,
            "CircleEntity"        => PieceTypes.Circle,
            "LineEntity"          => PieceTypes.Line,
            _                     => null
        };
        if (type is null) return null;

        var rotation = Int(e, "Rotation");
        var width = Int(e, "Width");
        var height = Int(e, "Height");
        var opacity = Number(e, "Opacity");
        var piece = new PieceConfig(type, Int(e, "Col") ?? 0, Int(e, "Row") ?? 0) {
            Rotation = rotation is 0 ? null : rotation,
            Width = width is 1 ? null : width,
            Height = height is 1 ? null : height,
            Layer = Int(e, "Layer"),
            Opacity = opacity is 1 ? null : opacity,
        };

        switch (type) {
            case PieceTypes.Straight or PieceTypes.Corner or PieceTypes.TurnoutLeft or PieceTypes.TurnoutRight:
                var style = Text(e, "TrackStyle")?.ToLowerInvariant();
                piece = piece with {
                    Line = Text(e, "TrackType") switch { "MainLine" => MainLine, "BranchLine" => BranchLine, _ => null },
                    Hidden = Text(e, "TrackAttribute") == "Dashed" ? true : null,
                    Style = type == PieceTypes.Straight && style is not null && PieceTypes.Styles.Contains(style) ? style : null,
                    Block = Text(e, "OccupancyBlock")?.Trim() is { Length: > 0 } block ? block : null,
                    Color = Colour(e, "TrackColor"),
                    BorderColor = Colour(e, "TrackBorderColor"),
                    EndColor = Colour(e, "TerminatorColor"),
                };
                if (type is PieceTypes.TurnoutLeft or PieceTypes.TurnoutRight) piece = piece with { Turnout = Id(e, "TurnoutID") };
                return piece;
            case PieceTypes.TurnoutButton:
                return piece with {
                    Turnout = Id(e, "TurnoutID"),
                    LitWhen = Text(e, "WhenNormal") == "On" ? "normal" : Text(e, "WhenThrown") == "On" ? "thrown" : null,
                    SinglePress = Bool(e, "SinglePress") == true ? true : null,
                };
            case PieceTypes.Button:
                var turnouts = Actions(e, "TurnoutPanelActions", "WhenClosed", "WhenThrown", PieceTypes.TurnoutPositions)
                    .Select(a => new PieceTurnoutAction(a.Id) { WhenOn = a.On, WhenOff = a.Off }).Distinct().ToList();
                var buttons = Actions(e, "ButtonPanelActions", "WhenOn", "WhenOff", PieceTypes.ButtonStates)
                    .Select(a => new PieceButtonAction(a.Id) { WhenOn = a.On, WhenOff = a.Off }).Distinct().ToList();
                return piece with {
                    Name = Id(e, "Id"),
                    Turnouts = turnouts.Count > 0 ? turnouts : null,
                    Buttons = buttons.Count > 0 ? buttons : null,
                    SinglePress = Bool(e, "SinglePress") == true ? true : null,
                };
            case PieceTypes.Label:
                return piece with {
                    Text = Text(e, "Label"), Color = Colour(e, "TextColor"), Fill = Colour(e, "BackgroundColor"),
                    BorderColor = Colour(e, "BorderOuterColor"), Size = Int(e, "FontSize"),
                };
            case PieceTypes.Text:
                var fill = Colour(e, "BackgroundColor");
                return piece with {
                    Text = Text(e, "Label"), Color = Colour(e, "TextColor"), Size = Int(e, "FontSize"),
                    Fill = string.Equals(fill, "#00000000", StringComparison.OrdinalIgnoreCase) ? null : fill,
                    Bold = Text(e, "FontAlias")?.Contains("Bold", StringComparison.OrdinalIgnoreCase) == true ? true : null,
                    Align = Text(e, "HorizontalJustification") switch { "Left" => "left", "Center" => "centre", "Right" => "right", _ => null },
                    Wrap = Bool(e, "WrapText") == true ? true : null,
                };
            case PieceTypes.Rectangle:
                return piece with {
                    Fill = Colour(e, "BackgroundColor"), BorderColor = Colour(e, "BorderColor"),
                    BorderWidth = Int(e, "BorderWidth"), Radius = Int(e, "BorderRadius"),
                };
            case PieceTypes.Circle:
                return piece with { Fill = Colour(e, "BackgroundColor"), BorderColor = Colour(e, "BorderColor"), BorderWidth = Int(e, "BorderWidth") };
            default: // a line
                return piece with { Color = Colour(e, "LineColor"), BorderWidth = Int(e, "LineWidth") };
        }
    }

    /// <summary>
    /// A button's actions: each <c>ActionID</c> with what it does when the button goes on (<paramref name="on"/>) and off
    /// (<paramref name="off"/>), lower-cased; a value outside <paramref name="values"/> (such as <c>Unknown</c>) does nothing.
    /// </summary>
    private static IEnumerable<(string Id, string? On, string? Off)> Actions(JsonElement e, string list, string on, string off, IReadOnlyList<string> values) {
        if (!e.TryGetProperty(list, out var actions) || actions.ValueKind != JsonValueKind.Array) yield break;
        string? Value(JsonElement a, string key) => Text(a, key)?.ToLowerInvariant() is { } v && values.Contains(v) ? v : null;
        foreach (var a in actions.EnumerateArray()) {
            if (a.ValueKind != JsonValueKind.Object || Id(a, "ActionID") is not { } id) continue;
            yield return (id, Value(a, on), Value(a, off));
        }
    }

    private static string? Text(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static string? Id(JsonElement e, string key) => Text(e, key)?.Trim() is { Length: > 0 } id ? id : null;

    /// <summary>A colour the checker accepts (<c>#RRGGBB</c> or <c>#RRGGBBAA</c>), else none.</summary>
    private static string? Colour(JsonElement e, string key) => Text(e, key) is { } c && ConfigValidator.IsColour(c) ? c : null;

    private static int? Int(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) ? (int)Math.Round(d) : null;

    private static double? Number(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    private static bool? Bool(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;
}
