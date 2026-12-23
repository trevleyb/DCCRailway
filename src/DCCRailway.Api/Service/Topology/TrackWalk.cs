using DCCRailway.Common.Types;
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
    /// The way a train leaving by <paramref name="from"/> would go, with the turnouts as they lie: <paramref name="state"/> gives a
    /// turnout's state, or null when it is not known. Into a piece by a leg, the walk leaves by the other end of the way set
    /// through it that has that leg (a link's far end runs on into the paired link). It stops at an end piece (a buffer), at
    /// track that joins nothing, at a turnout piece whose turnouts are not known or not named, at one set so that no way has the
    /// leg it came in by (set against it), when it comes back to a place it has been (a loop), and past <paramref name="most"/>
    /// pieces (too far).
    /// </summary>
    public WalkedPath Walk(TrackEnd from, Func<string, DCCTurnoutState?> state, int most = 500) {
        var steps = new List<TraceStep>();
        var seen = new HashSet<(TrackPlace, int)> { (from.Place, from.Direction) };
        var end = from;
        while (true) {
            if (JoinedTo(end) is not { } next) return new WalkedPath(steps, WalkEnd.LooseEnd, null);
            if (next.Place == from.Place || !seen.Add((next.Place, next.Direction))) return new WalkedPath(steps, WalkEnd.Loop, null);
            if (steps.Count >= most) return new WalkedPath(steps, WalkEnd.TooFar, null);
            var piece = PieceAt(next.Place)!;
            var ids = TrackLegs.TurnoutIds(piece);
            var ways = TrackLegs.SetWays(piece, state);
            if (ways is null) {
                var unknown = ids.FirstOrDefault(id => string.IsNullOrWhiteSpace(id) || state(id!) is null or DCCTurnoutState.Unknown);
                return Stop(WalkEnd.NotKnown, string.IsNullOrWhiteSpace(unknown) ? null : unknown);
            }
            var way = ways.FirstOrDefault(w => w.A == next.Direction || w.B == next.Direction);
            if (way is null)
                return TrackLegs.IsBuffer(piece, next.Direction) ? Stop(WalkEnd.Buffer, null)
                     : ids.Count > 0 ? Stop(WalkEnd.SetAgainst, Against(piece, ids, next.Direction, state))
                     : Stop(WalkEnd.Buffer, null);
            var exit = way.A == next.Direction ? way.B : way.A;
            steps.Add(new TraceStep(next.Place, next.Direction, exit));
            end = new TrackEnd(next.Place, exit);

            WalkedPath Stop(WalkEnd why, string? turnout) {
                steps.Add(new TraceStep(next.Place, next.Direction, null));
                return new WalkedPath(steps, why, turnout);
            }
        }
    }

    /// <summary>
    /// The turnout set against a train entering <paramref name="piece"/> at <paramref name="leg"/>: the first one a way from that leg
    /// needs set otherwise (on a 3-way's right leg with both closed, the second); the first turnout when no way starts there.
    /// </summary>
    private static string? Against(PieceConfig piece, IReadOnlyList<string?> ids, int leg, Func<string, DCCTurnoutState?> state) {
        foreach (var way in TrackLegs.Ways(piece).Where(w => w.A == leg || w.B == leg))
            foreach (var need in way.Needs)
                if (ids[(int)need.Slot] is { } id && state(id) != need.State) return id;
        return ids[0];
    }

    /// <summary>
    /// The walks out of each leg of the plain track at <paramref name="at"/>, in leg order: two for plain track, one for a piece
    /// with one leg; none for a turnout or anything that is not track.
    /// </summary>
    public IReadOnlyList<WalkedPath> BothWays(TrackPlace at, Func<string, DCCTurnoutState?> state) {
        if (PieceAt(at) is not { } piece || !TrackLegs.IsTrack(piece) || TrackLegs.IsTurnout(piece)) return [];
        return [.. TrackLegs.Legs(piece).Select(l => Walk(new TrackEnd(at, l.Direction), state))];
    }
}
