using DCCRailway.Service.Config;
using DCCRailway.Service.Topology;

namespace DCCRailway.Web.Panels;

/// <summary>
/// Where a piece sits and where its legs go. A cell is <see cref="Cell"/> units square and north is up the screen. The legs
/// come from the shared <see cref="TrackLegs"/>, so the server reads the track as the panels draw it.
/// </summary>
public static class PanelGeometry {
    /// <summary>The size of a cell, in SVG user units.</summary>
    public const double Cell = 48;

    /// <inheritdoc cref="TrackLegs.IsTrack"/>
    public static bool IsTrack(PieceConfig piece) => TrackLegs.IsTrack(piece);

    /// <inheritdoc cref="TrackLegs.IsTurnout"/>
    public static bool IsTurnout(PieceConfig piece) => TrackLegs.IsTurnout(piece);

    /// <inheritdoc cref="TrackLegs.Legs"/>
    public static IReadOnlyList<Leg> Legs(PieceConfig piece) => TrackLegs.Legs(piece);

    /// <summary>The centre of the piece's box, in user units.</summary>
    public static (double X, double Y) Centre(PieceConfig piece) {
        var (x, y, w, h) = Box(piece);
        return (x + w / 2, y + h / 2);
    }

    /// <summary>
    /// Where a leg towards <paramref name="direction"/> ends: the middle of an edge for north, east, south and west, a corner of
    /// the box for the diagonals.
    /// </summary>
    public static (double X, double Y) Point(PieceConfig piece, int direction) {
        var (x, y, w, h) = Box(piece);
        return (((direction % 8) + 8) % 8) switch {
            0 => (x + w / 2, y),
            1 => (x + w, y),
            2 => (x + w, y + h / 2),
            3 => (x + w, y + h),
            4 => (x + w / 2, y + h),
            5 => (x, y + h),
            6 => (x, y + h / 2),
            _ => (x, y)
        };
    }

    /// <summary>The piece's box: its top-left corner and its size, in user units.</summary>
    public static (double X, double Y, double Width, double Height) Box(PieceConfig piece) =>
        (piece.Col * Cell, piece.Row * Cell, Math.Max(1, piece.Width ?? 1) * Cell, Math.Max(1, piece.Height ?? 1) * Cell);

    /// <summary>How far short of a turnout's centre its unset leg stops, in user units: the gap that shows the way it is set.</summary>
    public const double Gap = 20;

    /// <summary>The unit vector towards <paramref name="direction"/> (north is up, so north is (0, -1)).</summary>
    public static (double X, double Y) Unit(int direction) {
        var d = ((direction % 8) + 8) % 8;
        var (x, y) = d switch { 0 => (0, -1), 1 => (1, -1), 2 => (1, 0), 3 => (1, 1), 4 => (0, 1), 5 => (-1, 1), 6 => (-1, 0), _ => (-1, -1) };
        var length = Math.Sqrt(x * x + y * y);
        return (x / length, y / length);
    }

    /// <summary>
    /// Where a turnout's number sits: 20 units from its centre, across its through leg, on the side away from its diverging leg,
    /// so it is never on a line. The centre for a piece that is not a turnout.
    /// </summary>
    public static (double X, double Y) NumberAt(PieceConfig turnout) {
        var (cx, cy) = Centre(turnout);
        var legs = Legs(turnout);
        if (legs.FirstOrDefault(l => l.Kind == LegKind.Through) is not { } through || legs.FirstOrDefault(l => l.Kind == LegKind.Diverging) is not { } diverging)
            return (cx, cy);
        static int Apart(int a, int b) => Math.Min((a - b + 8) % 8, (b - a + 8) % 8);
        var (one, other) = ((through.Direction + 2) % 8, (through.Direction + 6) % 8);
        var away = Apart(one, diverging.Direction) >= Apart(other, diverging.Direction) ? one : other;
        var (ux, uy) = Unit(away);
        return (Math.Round(cx + ux * 20, 2), Math.Round(cy + uy * 20, 2));
    }

    /// <inheritdoc cref="TrackLegs.Steps"/>
    public static int Steps(PieceConfig piece) => TrackLegs.Steps(piece);
}
