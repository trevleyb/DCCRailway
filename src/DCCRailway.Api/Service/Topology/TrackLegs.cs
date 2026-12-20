using DCCRailway.Service.Config;

namespace DCCRailway.Service.Topology;

/// <summary>What a leg of track is to its piece: plain track, the end of a line, or a turnout's through or diverging leg.</summary>
/// <remarks>A turnout's <see cref="Straight"/> leg is its toe.</remarks>
public enum LegKind { Straight, End, Through, Diverging }

/// <summary>One leg of a track piece: a line from the piece's centre towards <paramref name="Direction"/> (0 north, clockwise to 7 north-west).</summary>
public sealed record Leg(int Direction, LegKind Kind);

/// <summary>
/// Where a track piece's legs go, shared by the server and the browser. The legs follow DCCPanelController's patterns, so an
/// imported panel keeps its shapes: each pattern is eight characters from north clockwise (<c>*</c> none, <c>S</c> straight,
/// <c>T</c> end, <c>X</c> through, <c>D</c> diverging), turned clockwise by the piece's rotation in 45° steps.
/// </summary>
public static class TrackLegs {
    private const string Straight = "**S***S*";
    private const string Terminator = "**T***S*";
    private const string Corner = "*S****S*";
    private const string LeftTurnout = "*DX***S*";
    private const string RightTurnout = "**XD**S*";
    private const string AngledRightTurnout = "XD**S***"; // DCCPanelController's right turnout at an odd 45°

    /// <summary>Whether the piece is track: straight, corner or a turnout.</summary>
    public static bool IsTrack(PieceConfig piece) => PieceTypes.Track.Contains(piece.Type);

    /// <summary>Whether the piece is a turnout (left or right).</summary>
    public static bool IsTurnout(PieceConfig piece) => piece.Type is PieceTypes.TurnoutLeft or PieceTypes.TurnoutRight;

    /// <summary>The piece's legs, turned by its rotation; none for a piece that is not track.</summary>
    public static IReadOnlyList<Leg> Legs(PieceConfig piece) {
        var pattern = Pattern(piece);
        if (pattern is null) return [];
        var turn = Steps(piece);
        var legs = new List<Leg>();
        for (var i = 0; i < 8; i++) {
            LegKind? kind = pattern[i] switch {
                'S' => LegKind.Straight, 'T' => LegKind.End, 'X' => LegKind.Through, 'D' => LegKind.Diverging, _ => null
            };
            if (kind is { } k) legs.Add(new Leg((i + turn) % 8, k));
        }
        return legs;
    }

    /// <summary>The piece's rotation in 45° steps clockwise, 0 to 7.</summary>
    public static int Steps(PieceConfig piece) => (((piece.Rotation ?? 0) / 45) % 8 + 8) % 8;

    private static string? Pattern(PieceConfig piece) => piece.Type switch {
        PieceTypes.Straight => piece.Style is "arrow" or "terminator" ? Terminator : Straight,
        PieceTypes.Corner => Corner,
        PieceTypes.TurnoutLeft => LeftTurnout,
        PieceTypes.TurnoutRight => (piece.Rotation ?? 0) % 90 != 0 ? AngledRightTurnout : RightTurnout,
        _ => null
    };
}
