using DCCRailway.Service.Config;

namespace DCCRailway.Web.Panels;

/// <summary>
/// The panel editor's actions. Each takes a panel and gives a new one; nothing is changed in place. "The track at a cell" is the
/// track piece whose col and row are that cell.
/// </summary>
public static class Sketch {
    /// <summary>
    /// Track along <paramref name="cells"/>, each a neighbour of the one before (a step that is not ends the stroke). A cell's
    /// legs point to the cells before and after it; an end cell with no track gets a straight in line with its one leg. The new
    /// legs join the track already in a cell (a straight and a leg beside its far end make a turnout); where no piece has the
    /// joined legs (a turn sharper than 45°, a crossing) the cell is left as it was and the stroke ends. New track takes
    /// <paramref name="line"/>; changed track keeps its own fields.
    /// </summary>
    public static PanelConfig Stroke(PanelConfig p, IReadOnlyList<(int Col, int Row)> cells, string? line) {
        var pieces = p.Pieces.ToList();
        for (var i = 0; i < cells.Count; i++) {
            if (i > 0 && Direction(cells[i], cells[i - 1]) is null) break;
            var legs = new HashSet<int>();
            if (i > 0) legs.Add(Direction(cells[i], cells[i - 1])!.Value);
            if (i < cells.Count - 1 && Direction(cells[i], cells[i + 1]) is { } next) legs.Add(next);
            var (col, row) = cells[i];
            var at = TrackAt(pieces, col, row);
            PieceConfig? made;
            if (at >= 0) {
                var had = TrackShapes.LegsOf(pieces[at]);
                var joined = had.Union(legs).ToHashSet();
                // Legs that do not change leave the piece exactly as it was: its style, opacity and every other field.
                made = joined.SetEquals(had) ? pieces[at] : TrackShapes.PieceFor(joined, col, row, pieces[at]);
            } else {
                if (legs.Count == 0) continue;
                if (legs.Count == 1) legs.Add((legs.Single() + 4) % 8);
                made = TrackShapes.PieceFor(legs, col, row) is { } fresh ? fresh with { Line = line } : null;
            }
            if (made is null) break;
            if (at >= 0) pieces[at] = made;
            else pieces.Add(made);
        }
        return p with { Pieces = pieces };
    }

    /// <summary>Removes every piece whose box holds one of the cells.</summary>
    public static PanelConfig Erase(PanelConfig p, IReadOnlyList<(int Col, int Row)> cells) =>
        p with { Pieces = [.. p.Pieces.Where(x => !cells.Any(c => Holds(x, c.Col, c.Row)))] };

    /// <summary>Sets (or, with null, clears) the block of the track at each cell.</summary>
    public static PanelConfig PaintBlock(PanelConfig p, IReadOnlyList<(int Col, int Row)> cells, string? block) =>
        OnTrack(p, cells, x => x with { Block = block });

    /// <summary>Sets (or, with null, clears) the line of the track at each cell.</summary>
    public static PanelConfig PaintLine(PanelConfig p, IReadOnlyList<(int Col, int Row)> cells, string? line) =>
        OnTrack(p, cells, x => x with { Line = line });

    /// <summary>Adds a piece: track in place of the track at its cell, anything else on top.</summary>
    public static PanelConfig Place(PanelConfig p, PieceConfig piece) {
        var pieces = p.Pieces.ToList();
        if (PanelGeometry.IsTrack(piece) && TrackAt(pieces, piece.Col, piece.Row) is var at and >= 0) pieces[at] = piece;
        else pieces.Add(piece);
        return p with { Pieces = pieces };
    }

    public static PanelConfig Replace(PanelConfig p, int index, PieceConfig piece) {
        var pieces = p.Pieces.ToList();
        pieces[index] = piece;
        return p with { Pieces = pieces };
    }

    public static PanelConfig Remove(PanelConfig p, int index) {
        var pieces = p.Pieces.ToList();
        pieces.RemoveAt(index);
        return p with { Pieces = pieces };
    }

    /// <summary>Turns a piece by <paramref name="by"/> 45° steps clockwise; 0 is stored as no rotation.</summary>
    public static PanelConfig Rotate(PanelConfig p, int index, int by) {
        var turned = (((p.Pieces[index].Rotation ?? 0) + by * 45) % 360 + 360) % 360;
        return Replace(p, index, p.Pieces[index] with { Rotation = turned == 0 ? null : turned });
    }

    /// <summary>Sets a piece's turnout, signal, route or block (by the config kind's name) to an item from the tray.</summary>
    public static PanelConfig Assign(PanelConfig p, int index, string kind, string id) {
        var piece = p.Pieces[index];
        return Replace(p, index, kind switch {
            "turnouts" => piece with { Turnout = id },
            "blocks" => piece with { Block = id },
            "signals" => piece with { Signal = id },
            "routes" => piece with { Route = id },
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "a piece names a turnout, block, signal or route")
        });
    }

    /// <summary>The grid's new size; no piece moves.</summary>
    public static PanelConfig Resize(PanelConfig p, int cols, int rows) => p with { Cols = cols, Rows = rows };

    /// <summary>
    /// The pieces' indexes in drawing order: by layer, then turnouts and turnout buttons after the rest of their layer (so their
    /// tap targets are on top), then as listed.
    /// </summary>
    public static IEnumerable<int> DrawOrder(IReadOnlyList<PieceConfig> pieces) =>
        Enumerable.Range(0, pieces.Count)
                  .OrderBy(i => pieces[i].Layer ?? 0)
                  .ThenBy(i => pieces[i].Type is PieceTypes.TurnoutLeft or PieceTypes.TurnoutRight or PieceTypes.TurnoutButton ? 1 : 0)
                  .ThenBy(i => i);

    /// <summary>The index of the piece drawn on top at the cell; null when no piece's box holds it.</summary>
    public static int? TopmostAt(PanelConfig p, int col, int row) =>
        DrawOrder(p.Pieces).Where(i => Holds(p.Pieces[i], col, row)).Select(i => (int?)i).LastOrDefault();

    /// <summary>The cells after <paramref name="from"/> up to and including <paramref name="to"/>: diagonally while both
    /// differ, then straight on, so a fast drag still draws track a stroke can join.</summary>
    public static IReadOnlyList<(int Col, int Row)> Between((int Col, int Row) from, (int Col, int Row) to) {
        var cells = new List<(int, int)>();
        var (c, r) = from;
        while ((c, r) != to) {
            c += Math.Sign(to.Col - c);
            r += Math.Sign(to.Row - r);
            cells.Add((c, r));
        }
        return cells;
    }

    /// <summary>Whether the piece's box holds the cell.</summary>
    public static bool Holds(PieceConfig piece, int col, int row) =>
        col >= piece.Col && col < piece.Col + Math.Max(1, piece.Width ?? 1) && row >= piece.Row && row < piece.Row + Math.Max(1, piece.Height ?? 1);

    /// <summary>The index of the track at the cell; -1 when there is none.</summary>
    public static int TrackAt(IReadOnlyList<PieceConfig> pieces, int col, int row) {
        for (var i = 0; i < pieces.Count; i++) {
            if (pieces[i].Col == col && pieces[i].Row == row && PanelGeometry.IsTrack(pieces[i])) return i;
        }
        return -1;
    }

    /// <summary>The direction from one cell to a neighbour (0 north, clockwise); null when they are not neighbours.</summary>
    public static int? Direction((int Col, int Row) from, (int Col, int Row) to) => (to.Col - from.Col, to.Row - from.Row) switch {
        (0, -1) => 0, (1, -1) => 1, (1, 0) => 2, (1, 1) => 3, (0, 1) => 4, (-1, 1) => 5, (-1, 0) => 6, (-1, -1) => 7, _ => null
    };

    private static PanelConfig OnTrack(PanelConfig p, IReadOnlyList<(int Col, int Row)> cells, Func<PieceConfig, PieceConfig> change) =>
        p with { Pieces = [.. p.Pieces.Select(x => PanelGeometry.IsTrack(x) && cells.Contains((x.Col, x.Row)) ? change(x) : x)] };
}
