using DCCRailway.Service.Config;
using DCCRailway.Service.Topology;

namespace DCCRailway.Web.Panels;

/// <summary>
/// One SVG path of a track piece. <paramref name="Set"/> is false for a slip's way that is not set (drawn dimmed);
/// <paramref name="Inside"/> marks the inner half of a tunnel mouth (drawn faint and dashed).
/// </summary>
public sealed record TrackStroke(string D, bool Set = true, bool Inside = false);

/// <summary>A turnout's round marker on its points: its centre, size and words, and which of the piece's turnouts it is.</summary>
public sealed record Marker(double X, double Y, double Width, double Height, string Text, TurnoutSlot Slot);

/// <summary>
/// How the track plan draws each piece, as pure geometry in user units (a cell is <see cref="PanelGeometry.Cell"/>). Solid lines
/// with square ends and no centre line: a turnout shows how it lies by a break in the way it is not set, just past the points
/// (<see cref="PanelGeometry.Gap"/> from its centre), and a round marker on its points; a slip dims its unset ways. End pieces
/// draw a bar or a dot, a link an arrow, a tunnel mouth its bracket and a faint inside, a bridge its parapets. Each point is
/// worked out in the cell (0 to 48, centre 24,24), flipped and turned as the piece is, and placed in the piece's box.
/// </summary>
public static class TrackDrawing {
    private const double C = PanelGeometry.Cell / 2;

    /// <summary>
    /// The piece's track strokes. <paramref name="set"/> is the piece's <see cref="TrackLegs.SetWays"/>: null when not known
    /// (every leg past the toe broken; a slip draws all its ways), empty when set so that no way is open (likewise).
    /// </summary>
    public static IReadOnlyList<TrackStroke> Strokes(PieceConfig piece, IReadOnlyList<TrackWay>? set) {
        var ways = TrackLegs.Ways(piece);
        var (cx, cy) = PanelGeometry.Centre(piece);
        string P(double x, double y) => $"{Svg.N(Math.Round(x, 2))} {Svg.N(Math.Round(y, 2))}";
        string Edge(int d) => P(PanelGeometry.Point(piece, d).X, PanelGeometry.Point(piece, d).Y);
        string Along(int d, double distance) {
            var (ux, uy) = PanelGeometry.Unit(d);
            return P(cx + ux * distance, cy + uy * distance);
        }
        var centre = P(cx, cy);
        switch (piece.Type) {
            case PieceTypes.Corner:
                return [new($"M{Edge(ways[0].A)} L{centre} L{Edge(ways[0].B)}")];
            case PieceTypes.Curve:
                return [new($"M{Edge(ways[0].A)} Q{centre} {Edge(ways[0].B)}")];
            case PieceTypes.EndT or PieceTypes.EndDot or PieceTypes.Link: {
                // the one leg runs in from its edge to just short of the bar or dot, or to the centre for a link
                var leg = TrackLegs.Legs(piece)[0].Direction;
                var past = piece.Type switch { PieceTypes.EndT => 8.0, PieceTypes.EndDot => 5.0, _ => 0.0 };
                return [new($"M{Edge(leg)} L{Along((leg + 4) % 8, past)}")];
            }
            case PieceTypes.TunnelMouth: {
                var (outer, inner) = (ways[0].A, ways[0].B);
                return [new($"M{Edge(outer)} L{Along(outer, 4)}"), new($"M{Along(inner, 4)} L{Edge(inner)}", Inside: true)];
            }
            case PieceTypes.Slip:
                return [.. ways.Select(w => {
                    var open = set is null || set.Contains(w);
                    return (w.A - w.B + 8) % 8 == 4
                        ? new TrackStroke($"M{Edge(w.A)} L{Edge(w.B)}", open)
                        : new TrackStroke($"M{Along(w.A, 16)} Q{centre} {Along(w.B, 16)}", open);
                })];
        }
        if (TrackLegs.IsTurnout(piece)) {
            // each leg its own stroke, from the centre out; a leg no open way uses starts past the break
            var open = set?.SelectMany(w => new[] { w.A, w.B }).ToHashSet() ?? [];
            return [.. TrackLegs.Legs(piece).Select(l => {
                var whole = l.Kind == LegKind.Straight || open.Contains(l.Direction);
                return new TrackStroke($"M{(whole ? centre : Along(l.Direction, PanelGeometry.Gap))} L{Edge(l.Direction)}");
            })];
        }
        return [.. ways.Select(w => new TrackStroke($"M{Edge(w.A)} L{Edge(w.B)}"))];
    }

    /// <summary>
    /// The turnout markers: one on the points of a turnout or wye; a 3-way's and a slip's two (first, second) 12 either side of
    /// the centre along the toe's line. A marker is 26 high and as wide as its words (26 to 44); words over 4 characters are cut
    /// to 3 and "…". A two-turnout piece's markers are smaller (22 round, words of 2) so the two never overlap.
    /// </summary>
    public static IReadOnlyList<Marker> Markers(PieceConfig piece, Func<TurnoutSlot, string?> label) {
        if (!TrackLegs.IsTurnout(piece)) return [];
        var (cx, cy) = PanelGeometry.Centre(piece);
        if (!PieceTypes.TwoTurnouts.Contains(piece.Type)) {
            var text = Cut(label(TurnoutSlot.First) ?? "", 4);
            return [new Marker(cx, cy, Math.Clamp(10 + 9 * text.Length, 26, 44), 26, text, TurnoutSlot.First)];
        }
        var toe = Turn(piece, 6);
        Marker At(TurnoutSlot slot, int direction) {
            var (ux, uy) = PanelGeometry.Unit(direction);
            return new Marker(Math.Round(cx + ux * 12, 2), Math.Round(cy + uy * 12, 2), 22, 22, Cut(label(slot) ?? "", 2), slot);
        }
        return [At(TurnoutSlot.First, toe), At(TurnoutSlot.Second, (toe + 4) % 8)];
    }

    /// <summary>An end-t's bar, across the line just past where it stops.</summary>
    public static string? Bar(PieceConfig piece) => piece.Type == PieceTypes.EndT ? Path(piece, [(33, 11), (33, 37)]) : null;

    /// <summary>An end-dot's dot: its centre and radius.</summary>
    public static (double X, double Y, double R)? Dot(PieceConfig piece) {
        if (piece.Type != PieceTypes.EndDot) return null;
        var (x, y) = Place(piece, 35, 24);
        return (x, y, 8);
    }

    /// <summary>A link's arrow: a triangle pointing out of the panel.</summary>
    public static string? Arrow(PieceConfig piece) => piece.Type == PieceTypes.Link ? Path(piece, [(24, 11), (45, 24), (24, 37)]) + " Z" : null;

    /// <summary>A bridge's two parapets.</summary>
    public static IReadOnlyList<string> Parapets(PieceConfig piece) => piece.Type != PieceTypes.Bridge ? [] : [
        Path(piece, [(1, 6), (7, 11), (41, 11), (47, 6)]),
        Path(piece, [(1, 42), (7, 37), (41, 37), (47, 42)])
    ];

    /// <summary>A tunnel mouth's bracket, open towards the inside.</summary>
    public static string? Mouth(PieceConfig piece) => piece.Type == PieceTypes.TunnelMouth ? Path(piece, [(27, 9), (20, 9), (20, 39), (27, 39)]) : null;

    /// <summary>A block tag's height.</summary>
    public const double TagHeight = 20;

    /// <summary>
    /// A block tag's centre and width: 26 above the track at (<paramref name="cx"/>, <paramref name="cy"/>), below it when there is
    /// no room above, as wide as its words (12 + 9 a character, at most 144), and moved in so it lies 2 inside the panel.
    /// </summary>
    public static (double X, double Y, double Width) TagBox(double cx, double cy, string text, double panelWidth, double panelHeight) {
        var width = Math.Min(144.0, 12 + 9 * text.Length);
        var y = cy - 26 - TagHeight / 2 < 2 ? cy + 26 : cy - 26;
        y = Math.Clamp(y, 2 + TagHeight / 2, Math.Max(2 + TagHeight / 2, panelHeight - 2 - TagHeight / 2));
        var x = Math.Clamp(cx, 2 + width / 2, Math.Max(2 + width / 2, panelWidth - 2 - width / 2));
        return (Math.Round(x, 2), Math.Round(y, 2), width);
    }

    /// <summary>A block's name for its tag: cut to 13 characters and "…" when longer than 14.</summary>
    public static string TagText(string name) => name.Length > 14 ? name[..13] + "…" : name;

    private static string Cut(string text, int most) => text.Length > most ? text[..(most - 1)] + "…" : text;

    /// <summary>The direction <paramref name="direction"/> (at rotation 0, not flipped) has on the piece.</summary>
    private static int Turn(PieceConfig piece, int direction) {
        var d = piece.Flip == true ? (4 - direction + 8) % 8 : direction;
        return (d + PanelGeometry.Steps(piece)) % 8;
    }

    /// <summary>A point of the cell, flipped and turned about its centre as the piece is, in the piece's box.</summary>
    private static (double X, double Y) Place(PieceConfig piece, double x, double y) {
        var (dx, dy) = (x - C, y - C);
        if (piece.Flip == true) dy = -dy;
        var θ = PanelGeometry.Steps(piece) * Math.PI / 4;
        var (rx, ry) = (dx * Math.Cos(θ) - dy * Math.Sin(θ), dx * Math.Sin(θ) + dy * Math.Cos(θ));
        var (cx, cy) = PanelGeometry.Centre(piece);
        return (Math.Round(cx + rx, 2), Math.Round(cy + ry, 2));
    }

    private static string Path(PieceConfig piece, (double X, double Y)[] points) =>
        string.Join(" ", points.Select((p, i) => {
            var (x, y) = Place(piece, p.X, p.Y);
            return $"{(i == 0 ? "M" : "L")}{Svg.N(x)} {Svg.N(y)}";
        }));
}
