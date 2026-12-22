using DCCRailway.Service.Config;

namespace DCCRailway.Service.Topology;

/// <summary>How a walk along the track ended.</summary>
public enum WalkEnd { Loop, Buffer, LooseEnd, SetAgainst, NotKnown, TooFar }

/// <summary>
/// A walk out from a piece: the pieces it ran over (the starting piece not among them), how it ended, and the turnout it
/// stopped at (set against it, or not known); null when it stopped at no turnout.
/// </summary>
public sealed record WalkedPath(IReadOnlyList<TraceStep> Steps, WalkEnd End, string? Turnout);

public sealed partial class TrackTopology {
    /// <summary>
    /// The way a train leaving by <paramref name="from"/> would go, with the turnouts as they lie: <paramref name="setLeg"/> gives a
    /// turnout's set leg (through when closed, diverging when thrown) or null when it is not known. Into a turnout by its toe the
    /// walk takes the set leg; into it by a leg, it runs on out of the toe when that leg is set, and stops when it is set against
    /// it. It stops at a buffer, at track that joins nothing, at a turnout not known (or with no id), and when it comes back to a
    /// place it has been (a loop), or passes <paramref name="most"/> pieces (too far).
    /// </summary>
    public WalkedPath Walk(TrackEnd from, Func<string, LegKind?> setLeg, int most = 500) {
        var buffers = _buffers.ToHashSet();
        var steps = new List<TraceStep>();
        var seen = new HashSet<(TrackPlace, int)> { (from.Place, from.Direction) };
        var end = from;
        while (true) {
            if (JoinedTo(end) is not { } next) return new WalkedPath(steps, buffers.Contains(end) ? WalkEnd.Buffer : WalkEnd.LooseEnd, null);
            if (next.Place == from.Place || !seen.Add((next.Place, next.Direction))) return new WalkedPath(steps, WalkEnd.Loop, null);
            if (steps.Count >= most) return new WalkedPath(steps, WalkEnd.TooFar, null);
            var piece = PieceAt(next.Place)!;
            var legs = TrackLegs.Legs(piece);
            int? exit;
            if (TrackLegs.IsTurnout(piece)) {
                var id = string.IsNullOrWhiteSpace(piece.Turnout) ? null : piece.Turnout;
                var set = id is null ? null : setLeg(id);
                var entered = legs.FirstOrDefault(l => l.Direction == next.Direction)?.Kind;
                if (set is null) return Stop(WalkEnd.NotKnown);
                if (entered == LegKind.Straight) exit = legs.FirstOrDefault(l => l.Kind == set)?.Direction;
                else if (entered == set) exit = legs.FirstOrDefault(l => l.Kind == LegKind.Straight)?.Direction;
                else return Stop(WalkEnd.SetAgainst);

                WalkedPath Stop(WalkEnd why) {
                    steps.Add(new TraceStep(next.Place, next.Direction, null));
                    return new WalkedPath(steps, why, id);
                }
            } else {
                exit = legs.FirstOrDefault(l => l.Direction != next.Direction)?.Direction;
            }
            steps.Add(new TraceStep(next.Place, next.Direction, exit));
            if (exit is not { } e) return new WalkedPath(steps, WalkEnd.Buffer, null); // a piece with one leg: the end of the line
            end = new TrackEnd(next.Place, e);
        }
    }

    /// <summary>
    /// The walks out of each leg of the plain track at <paramref name="at"/>, in leg order: two for plain track, one for a piece
    /// with one leg; none for a turnout or anything that is not track.
    /// </summary>
    public IReadOnlyList<WalkedPath> BothWays(TrackPlace at, Func<string, LegKind?> setLeg) {
        if (PieceAt(at) is not { } piece || !TrackLegs.IsTrack(piece) || TrackLegs.IsTurnout(piece)) return [];
        return [.. TrackLegs.Legs(piece).Select(l => Walk(new TrackEnd(at, l.Direction), setLeg))];
    }

}
