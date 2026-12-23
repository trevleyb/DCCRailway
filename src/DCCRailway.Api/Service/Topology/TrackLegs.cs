using DCCRailway.Common.Types;
using DCCRailway.Service.Config;

namespace DCCRailway.Service.Topology;

/// <summary>What a leg of track is to its piece: plain track, the end of a line, or a turnout's through or diverging leg.</summary>
/// <remarks>A turnout's <see cref="Straight"/> leg is its toe.</remarks>
public enum LegKind { Straight, End, Through, Diverging }

/// <summary>One leg of a track piece: a line from the piece's centre towards <paramref name="Direction"/> (0 north, clockwise to 7 north-west).</summary>
public sealed record Leg(int Direction, LegKind Kind);

/// <summary>A piece's turnout: <see cref="First"/> is its <c>turnout</c>, <see cref="Second"/> its <c>turnout2</c>.</summary>
public enum TurnoutSlot { First, Second }

/// <summary>What a way needs: the turnout in <paramref name="Slot"/> set to <paramref name="State"/>.</summary>
public sealed record WayNeed(TurnoutSlot Slot, DCCTurnoutState State);

/// <summary>
/// A way through a piece: a train entering at leg <paramref name="A"/> can leave at <paramref name="B"/> (and back), when every
/// one of <paramref name="Needs"/> is met. <paramref name="B"/> is <see cref="TrackLegs.Away"/> for a link's far end.
/// </summary>
public sealed record TrackWay(int A, int B, IReadOnlyList<WayNeed> Needs);

/// <summary>
/// Where a track piece's legs go and the ways through it, shared by the server and the browser. Each pattern is eight
/// characters from north clockwise (<c>*</c> none, <c>S</c> straight, <c>T</c> end, <c>X</c> through, <c>D</c> diverging). A
/// piece is flipped across its own west–east axis first (direction d becomes 4 − d), then turned clockwise by its rotation.
/// </summary>
public static class TrackLegs {
    /// <summary>A link's far end: the end that joins the paired link on the other panel. Never a drawn leg.</summary>
    public const int Away = 8;

    private sealed record Shape(string Pattern, IReadOnlyList<TrackWay> Ways);

    private static readonly WayNeed FC = new(TurnoutSlot.First, DCCTurnoutState.Closed), FT = new(TurnoutSlot.First, DCCTurnoutState.Thrown);
    private static readonly WayNeed SC = new(TurnoutSlot.Second, DCCTurnoutState.Closed), ST = new(TurnoutSlot.Second, DCCTurnoutState.Thrown);

    private static TrackWay W(int a, int b, params WayNeed[] needs) => new(a, b, needs);

    private static readonly Shape StraightShape = new("**S***S*", [W(6, 2)]);
    private static readonly Shape DiagonalShape = new("*S***S**", [W(5, 1)]);
    private static readonly Shape CornerShape = new("*S****S*", [W(6, 1)]);
    private static readonly Shape CrossingShape = new("*SS**SS*", [W(6, 2), W(5, 1)]);
    private static readonly Shape EndShape = new("******T*", []);
    private static readonly Shape LinkShape = new("******S*", [W(6, Away)]);
    private static readonly Shape LeftShape = new("*DX***S*", [W(6, 2, FC), W(6, 1, FT)]);
    private static readonly Shape RightShape = new("**XD**S*", [W(6, 2, FC), W(6, 3, FT)]);
    private static readonly Shape AngledRightShape = new("XD**S***", [W(4, 0, FC), W(4, 1, FT)]); // DCCPanelController's right turnout at an odd 45°
    private static readonly Shape WyeShape = new("*X*D**S*", [W(6, 1, FC), W(6, 3, FT)]);
    private static readonly Shape ThreeWayShape = new("*DXD**S*", [W(6, 2, FC, SC), W(6, 1, FT, SC), W(6, 3, FC, ST)]);
    private static readonly Shape SlipShape = new("*SS**SS*", [W(6, 2, FC, SC), W(5, 1, FC, SC), W(6, 1, FT, ST)]);
    private static readonly Shape DoubleSlipShape = new("*SS**SS*", [.. SlipShape.Ways, W(5, 2, FT, ST)]);

    /// <summary>Whether the piece is track: anything with legs, turnouts and links included.</summary>
    public static bool IsTrack(PieceConfig piece) => PieceTypes.Track.Contains(piece.Type);

    /// <summary>Whether the piece is one of the five turnout types.</summary>
    public static bool IsTurnout(PieceConfig piece) => PieceTypes.Turnouts.Contains(piece.Type);

    /// <summary>Whether <paramref name="direction"/> is the buffer of an end piece (<c>end-t</c> or <c>end-dot</c>).</summary>
    public static bool IsBuffer(PieceConfig piece, int direction) =>
        piece.Type is PieceTypes.EndT or PieceTypes.EndDot && Legs(piece).Any(l => l.Direction == direction);

    /// <summary>The piece's turnouts by slot: one for a turnout, two for a 3-way or slip, none for anything else.</summary>
    public static IReadOnlyList<string?> TurnoutIds(PieceConfig piece) =>
        PieceTypes.TwoTurnouts.Contains(piece.Type) ? [piece.Turnout, piece.Turnout2] : IsTurnout(piece) ? [piece.Turnout] : [];

    /// <summary>The piece's drawn legs, flipped and turned; none for a piece that is not track.</summary>
    public static IReadOnlyList<Leg> Legs(PieceConfig piece) {
        if (ShapeOf(piece) is not { } shape) return [];
        var legs = new List<Leg>();
        for (var i = 0; i < 8; i++) {
            LegKind? kind = shape.Pattern[i] switch {
                'S' => LegKind.Straight, 'T' => LegKind.End, 'X' => LegKind.Through, 'D' => LegKind.Diverging, _ => null
            };
            if (kind is { } k) legs.Add(new Leg(Turn(piece, i), k));
        }
        return legs;
    }

    /// <summary>The ways through the piece, flipped and turned; none for a piece that is not track.</summary>
    public static IReadOnlyList<TrackWay> Ways(PieceConfig piece) =>
        ShapeOf(piece) is { } shape ? [.. shape.Ways.Select(w => w with { A = Turn(piece, w.A), B = Turn(piece, w.B) })] : [];

    /// <summary>
    /// The ways whose needs are all met by the turnouts' states. Null when a turnout the piece needs is unnamed or its state
    /// is not known; an empty list when the turnouts are set in a way no way uses (a 3-way with both thrown).
    /// </summary>
    public static IReadOnlyList<TrackWay>? SetWays(PieceConfig piece, Func<string, DCCTurnoutState?> state) {
        var ids = TurnoutIds(piece);
        var states = new DCCTurnoutState[ids.Count];
        for (var i = 0; i < ids.Count; i++) {
            if (ids[i] is not { } id || state(id) is not ({ } s and not DCCTurnoutState.Unknown)) return null;
            states[i] = s;
        }
        return [.. Ways(piece).Where(w => w.Needs.All(n => states[(int)n.Slot] == n.State))];
    }

    /// <summary>The piece's rotation in 45° steps clockwise, 0 to 7.</summary>
    public static int Steps(PieceConfig piece) => (((piece.Rotation ?? 0) / 45) % 8 + 8) % 8;

    private static int Turn(PieceConfig piece, int direction) {
        if (direction == Away) return Away;
        var d = piece.Flip == true ? (4 - direction + 8) % 8 : direction;
        return (d + Steps(piece)) % 8;
    }

    private static Shape? ShapeOf(PieceConfig piece) => piece.Type switch {
        PieceTypes.Straight or PieceTypes.Bridge or PieceTypes.TunnelMouth => StraightShape,
        PieceTypes.Diagonal => DiagonalShape,
        PieceTypes.Corner or PieceTypes.Curve => CornerShape,
        PieceTypes.Crossing => CrossingShape,
        PieceTypes.EndT or PieceTypes.EndDot => EndShape,
        PieceTypes.Link => LinkShape,
        PieceTypes.TurnoutLeft => LeftShape,
        PieceTypes.TurnoutRight => (piece.Rotation ?? 0) % 90 != 0 && piece.Flip != true ? AngledRightShape : RightShape,
        PieceTypes.Wye => WyeShape,
        PieceTypes.ThreeWay => ThreeWayShape,
        PieceTypes.Slip => piece.Double == true ? DoubleSlipShape : SlipShape,
        _ => null
    };
}
