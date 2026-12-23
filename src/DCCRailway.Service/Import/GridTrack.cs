using DCCRailway.Service.Config;
using DCCRailway.Service.Topology;

namespace DCCRailway.Service.Import;

/// <summary>A square of a panel's grid.</summary>
public readonly record struct Square(int Col, int Row);

/// <summary>What track laid by a run carries: its line, its block and whether it is hidden.</summary>
public sealed record TrackLook(string? Line, string? Block, bool Hidden) {
    /// <summary>The run was drawn curved: its bends are laid as curves, not corners.</summary>
    public bool Curved { get; init; }
}

/// <summary>
/// The pieces a <see cref="GridTrack"/> chose, how many squares had no piece with exactly their legs, and how many turnouts fell
/// on a square another turnout had (and so are not on the panel).
/// </summary>
public sealed record GridResult(IReadOnlyList<PieceConfig> Pieces, int Approximate, int Crowded = 0);

/// <summary>
/// Track drawn freely (as JMRI's Layout Editor does) laid on a panel's squares. A run goes diagonally while it can, then straight,
/// and each step gives the square it leaves a leg towards the next and the next a leg back; so every square ends with the
/// directions its track leaves by. Each square's piece is the one whose <see cref="TrackLegs"/> legs are exactly those directions
/// (turnout pieces only, on a turnout's square); with none, the closest, counted in <see cref="GridResult.Approximate"/>. A square
/// keeps the look of the first run that reached it.
/// </summary>
public sealed class GridTrack {
    private static readonly string[] TrackOrder = [PieceTypes.Straight, PieceTypes.Diagonal, PieceTypes.Corner];
    private static readonly string[] SlipOrder = [PieceTypes.Slip];
    private static readonly string[] TurnoutOrder = [PieceTypes.TurnoutLeft, PieceTypes.TurnoutRight, PieceTypes.Wye, PieceTypes.ThreeWay];

    private readonly Dictionary<Square, SortedSet<int>> _legs = [];
    private readonly Dictionary<Square, TrackLook> _looks = [];
    private readonly Dictionary<Square, string?> _turnouts = [];
    private readonly HashSet<Square> _ends = [];
    private readonly Dictionary<Square, (string? First, string? Second, bool Double)> _slips = [];
    private int _crowded;

    /// <summary>The direction of a step: 0 north (row − 1), clockwise to 7 north-west.</summary>
    public static int Direction(int dCol, int dRow) => (Math.Sign(dCol), Math.Sign(dRow)) switch {
        (0, -1) => 0, (1, -1) => 1, (1, 0) => 2, (1, 1) => 3, (0, 1) => 4, (-1, 1) => 5, (-1, 0) => 6, (-1, -1) => 7,
        _ => throw new ArgumentException("a step goes somewhere")
    };

    /// <summary>Lays track from <paramref name="from"/> to <paramref name="to"/>; a run of no length lays nothing.</summary>
    public void Run(Square from, Square to, TrackLook look) {
        if (from == to) return;
        var at = from;
        Claim(at, look);
        while (at != to) {
            int dc = Math.Sign(to.Col - at.Col), dr = Math.Sign(to.Row - at.Row);
            var next = new Square(at.Col + dc, at.Row + dr); // diagonal while both differ, then straight
            Leg(at, Direction(dc, dr));
            Leg(next, Direction(-dc, -dr));
            Claim(next, look);
            at = next;
        }
    }

    /// <summary>
    /// Marks <paramref name="at"/> as a turnout's square, of <paramref name="turnout"/> (null: no turnout set). A square keeps the
    /// first turnout given it; another turnout on it is not on the panel, counted in <see cref="GridResult.Crowded"/>.
    /// </summary>
    public void Turnout(Square at, string? turnout) {
        if (!_turnouts.TryGetValue(at, out var had)) _turnouts[at] = turnout;
        else if (had is null) _turnouts[at] = turnout;
        else if (turnout is not null && turnout != had) _crowded++;
    }

    /// <summary>Marks <paramref name="at"/> as a slip's square, worked by <paramref name="first"/> and <paramref name="second"/>; the first slip given a square wins.</summary>
    public void Slip(Square at, string? first, string? second, bool isDouble) {
        if (!_slips.TryAdd(at, (first, second, isDouble))) _crowded++;
    }

    /// <summary>Marks <paramref name="at"/> as a buffer stop. A square with one leg ends with an end piece whether marked or not.</summary>
    public void End(Square at) => _ends.Add(at);

    public GridResult Pieces() {
        var pieces = new List<PieceConfig>();
        var approximate = 0;
        foreach (var (square, legs) in _legs.OrderBy(kv => kv.Key.Row).ThenBy(kv => kv.Key.Col)) {
            var isTurnout = _turnouts.TryGetValue(square, out var turnout);
            var isSlip = _slips.TryGetValue(square, out var slip);
            var (piece, exact) = isSlip ? Best(legs, SlipOrder)
                : isTurnout ? Best(legs, TurnoutOrder) : legs.Count == 1 ? (Terminator(legs.Min), true) : Best(legs, TrackOrder);
            if (!exact) approximate++;
            var look = _looks[square];
            if (piece.Type == PieceTypes.Corner && look.Curved) piece = piece with { Type = PieceTypes.Curve };
            pieces.Add(piece with {
                Col = square.Col, Row = square.Row, Line = look.Line, Block = look.Block, Hidden = look.Hidden ? true : null,
                Turnout = isSlip ? slip.First : isTurnout ? turnout : null,
                Turnout2 = isSlip ? slip.Second : null,
                Double = isSlip && slip.Double ? true : null
            });
        }
        return new GridResult(pieces, approximate, _crowded);
    }

    /// <summary>An end piece, a buffer stop, whose one leg is <paramref name="leg"/>.</summary>
    private static PieceConfig Terminator(int leg) => Turned(new PieceConfig(PieceTypes.EndT, 0, 0), (leg + 2) % 8);

    /// <summary>
    /// The first of <paramref name="types"/>, at the lowest rotation, whose legs are exactly <paramref name="legs"/>; else the one
    /// sharing most of them, then with fewest others, then first in that order.
    /// </summary>
    private static (PieceConfig Piece, bool Exact) Best(SortedSet<int> legs, string[] types) {
        PieceConfig? best = null;
        (int Shared, int Extra) bestScore = (-1, int.MaxValue);
        foreach (var type in types) {
            // a straight or diagonal turned 45° is the other one: each is laid only square to the grid
            var step = type is PieceTypes.Straight or PieceTypes.Diagonal ? 2 : 1;
            for (var steps = 0; steps < 8; steps += step) {
                var candidate = Turned(new PieceConfig(type, 0, 0), steps);
                var dirs = TrackLegs.Legs(candidate).Select(l => l.Direction).ToHashSet();
                if (dirs.SetEquals(legs)) return (candidate, true);
                var score = (Shared: dirs.Count(legs.Contains), Extra: dirs.Count(d => !legs.Contains(d)));
                if (score.Shared > bestScore.Shared || (score.Shared == bestScore.Shared && score.Extra < bestScore.Extra)) {
                    best = candidate;
                    bestScore = score;
                }
            }
        }
        return (best!, false);
    }

    private static PieceConfig Turned(PieceConfig piece, int steps) => piece with { Rotation = steps == 0 ? null : steps * 45 };

    private void Leg(Square at, int direction) {
        if (!_legs.TryGetValue(at, out var set)) _legs[at] = set = [];
        set.Add(direction);
    }

    private void Claim(Square at, TrackLook look) => _looks.TryAdd(at, look);
}
