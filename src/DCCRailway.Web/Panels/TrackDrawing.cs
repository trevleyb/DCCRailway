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
            return [new Marker(cx, cy, Math.Clamp(12 + 7 * text.Length, 26, 44), 26, text, TurnoutSlot.First)];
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

    /// <summary>
    /// A bridge's two parapets, flared out at an end only where the bridge ends: where the next cell along its track holds another
    /// bridge piece the parapets run on to the cell's edge, so pieces side by side read as one bridge (R11, as the prototype).
    /// </summary>
    public static IReadOnlyList<string> Parapets(PieceConfig piece, IReadOnlyList<PieceConfig> pieces) {
        if (piece.Type != PieceTypes.Bridge) return [];
        bool Joined(double x) {
            var (px, py) = Place(piece, x, C);
            var (col, row) = ((int)Math.Floor(px / PanelGeometry.Cell), (int)Math.Floor(py / PanelGeometry.Cell));
            return pieces.Any(p => !ReferenceEquals(p, piece) && p.Type == PieceTypes.Bridge && p.Col == col && p.Row == row);
        }
        var (west, east) = (Joined(-C), Joined(3 * C));
        (double, double)[] Side(double flare, double rail) =>
            [.. west ? [(0.0, rail)] : new[] { (1.0, flare), (7.0, rail) }, .. east ? [(48.0, rail)] : new[] { (41.0, rail), (47.0, flare) }];
        return [Path(piece, Side(6, 11)), Path(piece, Side(42, 37))];
    }

    /// <summary>A tunnel mouth's bracket, open towards the inside.</summary>
    public static string? Mouth(PieceConfig piece) => piece.Type == PieceTypes.TunnelMouth ? Path(piece, [(27, 9), (20, 9), (20, 39), (27, 39)]) : null;

    /// <summary>A block tag's height.</summary>
    public const double TagHeight = 20;

    /// <summary>
    /// A block tag's centre and width: <see cref="TagOffset"/> above the track at (<paramref name="cx"/>, <paramref name="cy"/>), below it when there is
    /// no room above, as wide as its words in the plan's face and 12 (at most 144), and moved in so it lies 2 inside the panel.
    /// </summary>
    public static (double X, double Y, double Width) TagBox(double cx, double cy, string text, double panelWidth, double panelHeight) {
        var width = Math.Min(144.0, Math.Ceiling(Svg.TextWidth(text, Svg.MinFont) + 12));
        var y = cy - TagOffset - 12 < 2 ? cy + TagOffset : cy - TagOffset;
        y = Math.Clamp(y, 2 + TagHeight / 2, Math.Max(2 + TagHeight / 2, panelHeight - 2 - TagHeight / 2));
        var x = Math.Clamp(cx, 2 + width / 2, Math.Max(2 + width / 2, panelWidth - 2 - width / 2));
        return (Math.Round(x, 2), Math.Round(y, 2), width);
    }

    /// <summary>
    /// R11: every block's tag at once, none touching another or crossing a track: each tries all its spots (track centres, best
    /// first) above its track, then all of them below, and takes the first box that is inside the panel, 2 clear of the tags already placed
    /// and crosses no track centre line in <paramref name="track"/> nor any cell in <paramref name="cells"/> (the cells of track
    /// that is not level: corners, curves, diagonals); with none free, its first spot as <see cref="TagBox"/> has it.
    /// </summary>
    public static IReadOnlyList<(double X, double Y, double Width)> TagBoxes(IReadOnlyList<(string Text, IReadOnlyList<(double X, double Y)> Spots)> tags,
        IReadOnlyList<(double X, double Y)> track, double panelWidth, double panelHeight, IReadOnlyList<(double X, double Y)>? cells = null) {
        const double half = 12, rail = 4;
        var placed = new List<(double X, double Y, double Width)>();
        foreach (var (text, spots) in tags) {
            var width = Math.Min(144.0, Math.Ceiling(Svg.TextWidth(text, Svg.MinFont) + 12));
            (double X, double Y, double Width)? Free(bool below) {
                foreach (var (sx, sy) in spots) {
                    var y = below ? sy + TagOffset : sy - TagOffset;
                    if (y - half < 2 || y + half > panelHeight - 2) continue;
                    var x = Math.Round(Math.Clamp(sx, 2 + width / 2, Math.Max(2 + width / 2, panelWidth - 2 - width / 2)), 2);
                    var clearOfTags = placed.All(p => x + width / 2 + 2 <= p.X - p.Width / 2 || p.X + p.Width / 2 + 2 <= x - width / 2
                                                      || y + half + 2 <= p.Y - half || p.Y + half + 2 <= y - half);
                    var clearOfTrack = track.All(t => Math.Abs(t.Y - y) >= half + rail || Math.Abs(t.X - x) >= width / 2 + C);
                    var clearOfCells = (cells ?? []).All(c => x + width / 2 <= c.X - C + 2 || c.X + C - 2 <= x - width / 2 || y + half <= c.Y - C + 2 || c.Y + C - 2 <= y - half);
                    if (clearOfTags && clearOfTrack && clearOfCells) return (x, Math.Round(y, 2), width);
                }
                return null;
            }
            var chosen = Free(below: false) ?? Free(below: true);
            var box = chosen ?? TagBox(spots[0].X, spots[0].Y, text, panelWidth, panelHeight);
            placed.Add(box);
        }
        return placed;
    }

    /// <summary>How far a block tag's centre is from its track's: close enough to read as its track's (R11, 22).</summary>
    public const double TagOffset = 22;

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
