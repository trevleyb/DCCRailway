using DCCRailway.Service.Topology;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.Components;

namespace DCCRailway.Web.Panels;

/// <summary>
/// One thing the plan check found: the index of the piece it is about (null for none), and the words; with the words of the
/// button that fixes it (<see cref="Fix"/>) and what that button does (<see cref="Do"/>).
/// </summary>
public sealed record PlanProblem(int? Index, string Text) {
    public string? Fix { get; init; }
    public PlanFix Do { get; init; }
}

/// <summary>What a plan check's fix button does: pick the piece (its fields show at the side), or paint blocks with it picked.</summary>
public enum PlanFix { Pick, PaintBlocks }

/// <summary>
/// The editor's plan check: advice about the drawing, never a bar to saving (the server's checker has the last word); and the
/// layout's items that no panel shows yet.
/// </summary>
public static class PlanCheck {
    private static readonly string[] Words = ["north", "north-east", "east", "south-east", "south", "south-west", "west", "north-west"];

    /// <summary>
    /// The panel's problems in piece order: a piece outside the grid, track that ends at nothing (not at an end leg, not at the
    /// grid's edge), a turnout that names no turnout, track with no line, two track pieces in one cell.
    /// </summary>
    public static IReadOnlyList<PlanProblem> Check(PanelConfig p) {
        var problems = new List<PlanProblem>();
        var seen = new HashSet<(int, int)>();
        for (var i = 0; i < p.Pieces.Count; i++) {
            var piece = p.Pieces[i];
            var (w, h) = (Math.Max(1, piece.Width ?? 1), Math.Max(1, piece.Height ?? 1));
            if (piece.Col < 0 || piece.Row < 0 || piece.Col + w > p.Cols || piece.Row + h > p.Rows) {
                problems.Add(new PlanProblem(i, $"piece {i + 1} ({piece.Type}) at {piece.Col},{piece.Row} is outside the {p.Cols} × {p.Rows} grid"));
                continue;
            }
            if (!PanelGeometry.IsTrack(piece)) continue;
            var what = $"a {Noun(piece)} at {piece.Col},{piece.Row}";
            if (!seen.Add((piece.Col, piece.Row))) problems.Add(new PlanProblem(i, $"two track pieces share {piece.Col},{piece.Row}"));
            foreach (var leg in PanelGeometry.Legs(piece).Where(l => l.Kind != LegKind.End)) {
                var (dc, dr) = Offset(leg.Direction);
                var (c, r) = (piece.Col + dc, piece.Row + dr);
                if (c < 0 || r < 0 || c >= p.Cols || r >= p.Rows) continue;
                var back = (leg.Direction + 4) % 8;
                var joined = p.Pieces.Any(x => x.Col == c && x.Row == r && PanelGeometry.IsTrack(x) && TrackShapes.LegsOf(x).Contains(back))
                             || TrackTopology.UnderTurntable(p.Pieces, c, r);
                if (!joined) problems.Add(new PlanProblem(i, $"{what} ends at nothing to the {Words[leg.Direction]}"));
            }
            if (PanelGeometry.IsTurnout(piece) && piece.Turnout is null) problems.Add(new PlanProblem(i, $"{what} names no turnout") { Fix = "Choose one" });
            if (piece.Line is null) problems.Add(new PlanProblem(i, $"{what} has no line"));
        }
        return problems;
    }

    /// <summary>
    /// Advice that the drawing runs without, but shows less: track with no block never shows a train (one line for them all, at
    /// the first), and a signal piece tied to no signal shows nothing.
    /// </summary>
    public static IReadOnlyList<PlanProblem> Advice(PanelConfig p) {
        var advice = new List<PlanProblem>();
        var blockless = p.Pieces.Select((x, i) => (x, i)).Where(t => PanelGeometry.IsTrack(t.x) && t.x.Block is null).ToList();
        if (blockless.Count > 0) {
            var (first, at) = blockless[0];
            var more = blockless.Count - 1;
            var rest = more switch { 0 => "", 1 => " 1 more piece of track has none.", _ => $" {more} more pieces of track have none." };
            advice.Add(new PlanProblem(at, $"The track at {first.Col},{first.Row} has no block, so it never shows a train.{rest}") {
                Fix = "Paint a block onto it", Do = PlanFix.PaintBlocks
            });
        }
        for (var i = 0; i < p.Pieces.Count; i++) {
            if (p.Pieces[i] is { Type: PieceTypes.Signal, Signal: null } signal)
                advice.Add(new PlanProblem(i, $"The signal at {signal.Col},{signal.Row} is not tied to a signal yet.") { Fix = "Choose one" });
        }
        return advice;
    }

    /// <summary>
    /// The layout's turnouts, blocks, signals, routes and turntables that no panel shows (as a piece's turnout, block, signal or route), by
    /// kind then id, with their labels. The draft stands in for the panel being edited, saved as <paramref name="replaces"/>
    /// (null when it is new).
    /// </summary>
    public static IReadOnlyList<(string Kind, string Id, string Label)> NotPlaced(ConfigSnapshot c, PanelConfig draft, string? replaces) {
        var panels = (c.Panels ?? []).Where(x => x.Id != replaces && x.Id != draft.Id).Append(draft).ToList();
        var shown = panels.SelectMany(x => x.Pieces).ToList();
        bool Shows(Func<PieceConfig, string?> field, string id) => shown.Any(x => field(x) == id);
        return [
            .. c.Turnouts.Where(t => !Shows(x => x.Turnout, t.Id) && !Shows(x => x.Turnout2, t.Id)).OrderBy(t => t.Id, StringComparer.Ordinal).Select(t => ("turnouts", t.Id, Chips.Label(t.Id, t.Name))),
            .. c.Blocks.Where(b => !Shows(x => x.Block, b.Id)).OrderBy(b => b.Id, StringComparer.Ordinal).Select(b => ("blocks", b.Id, Chips.Label(b.Id, b.Name))),
            .. c.Signals.Where(s => !Shows(x => x.Signal, s.Id)).OrderBy(s => s.Id, StringComparer.Ordinal).Select(s => ("signals", s.Id, Chips.Label(s.Id, s.Name))),
            .. c.Routes.Where(r => !Shows(x => x.Route, r.Id)).OrderBy(r => r.Id, StringComparer.Ordinal).Select(r => ("routes", r.Id, Chips.Label(r.Id, r.Name))),
            .. (c.Turntables ?? []).Where(t => !Shows(x => x.Turntable, t.Id)).OrderBy(t => t.Id, StringComparer.Ordinal).Select(t => ("turntables", t.Id, Chips.Label(t.Id, t.Name)))
        ];
    }

    /// <summary>The cell offset of a direction (0 north, clockwise).</summary>
    public static (int Col, int Row) Offset(int direction) => (((direction % 8) + 8) % 8) switch {
        0 => (0, -1), 1 => (1, -1), 2 => (1, 0), 3 => (1, 1), 4 => (0, 1), 5 => (-1, 1), 6 => (-1, 0), _ => (-1, -1)
    };

    private static string Noun(PieceConfig piece) => PanelGeometry.IsTurnout(piece) ? "turnout" : piece.Type;
}
