using DCCRailway.Common.Types;
using DCCRailway.Service.Config;

namespace DCCRailway.Service.Topology;

/// <summary>One piece on a traced path: the leg it is entered by and the leg it is left by (null at the start and the end).</summary>
public sealed record TraceStep(TrackPlace Place, int? From, int? To);

/// <summary>
/// A path along the track: its pieces in travel order; the turnouts it needs, in travel order, each once, as a route lists
/// them; the blocks it passes, in travel order, each once; and what keeps it from being a complete route, in words.
/// </summary>
public sealed record TracedPath(IReadOnlyList<TraceStep> Steps, IReadOnlyList<RouteTurnout> Turnouts, IReadOnlyList<string> Blocks,
                                IReadOnlyList<string> Problems);

public sealed partial class TrackTopology {
    /// <summary>How many partial paths a trace looks at before it gives up: enough for any panel, a bound for a huge one.</summary>
    private const int MostLooks = 50_000;

    /// <summary>
    /// The paths from <paramref name="from"/> to <paramref name="to"/>, shortest first, at most <paramref name="most"/>; none when
    /// either is not track or nothing joins them. A path leaves the start by any leg and may enter the end by any leg, and
    /// passes no piece twice. A turnout entered at its toe is left by its through leg (normal) or diverging leg (thrown); entered
    /// by either, it is left by its toe, set that way. Through to diverging is never a path. A path that needs one turnout both
    /// ways (one id drawn as two pieces) is dropped.
    /// </summary>
    public IReadOnlyList<TracedPath> Trace(TrackPlace from, TrackPlace to, int most = 4) {
        if (most < 1 || PieceAt(from) is not { } start || !TrackLegs.IsTrack(start) || PieceAt(to) is not { } end || !TrackLegs.IsTrack(end)) return [];
        if (from == to) return [Finish([new TraceStep(from, null, null)])!];

        var found = new List<TracedPath>();
        var queue = new Queue<List<TraceStep>>();
        foreach (var leg in TrackLegs.Legs(start).Where(l => !IsBuffer(start, l))) queue.Enqueue([new TraceStep(from, null, leg.Direction)]);
        var looks = 0;
        while (queue.Count > 0 && found.Count < most && looks++ < MostLooks) {
            var path = queue.Dequeue();
            var last = path[^1];
            if (JoinedTo(new TrackEnd(last.Place, last.To!.Value)) is not { } next) continue;
            if (path.Any(s => s.Place == next.Place)) continue;
            var piece = PieceAt(next.Place)!;
            if (next.Place == to) {
                if (Finish([.. path, new TraceStep(to, next.Direction, null)]) is { } done) found.Add(done);
                continue;
            }
            foreach (var exit in Exits(piece, next.Direction)) queue.Enqueue([.. path, new TraceStep(next.Place, next.Direction, exit)]);
        }
        return found;
    }

    /// <summary>The legs a piece entered by <paramref name="entered"/> can be left by.</summary>
    private static IEnumerable<int> Exits(PieceConfig piece, int entered) {
        var legs = TrackLegs.Legs(piece);
        if (legs.FirstOrDefault(l => l.Direction == entered) is not { } inLeg) return [];
        if (!TrackLegs.IsTurnout(piece)) return legs.Where(l => l.Direction != entered && !IsBuffer(piece, l)).Select(l => l.Direction);
        return inLeg.Kind == LegKind.Straight
            ? legs.Where(l => l.Kind is LegKind.Through or LegKind.Diverging).Select(l => l.Direction)
            : legs.Where(l => l.Kind == LegKind.Straight).Select(l => l.Direction);
    }

    /// <summary>The way a turnout piece must lie for a path between two of its legs (either may be null), or null when either way serves.</summary>
    private static DCCTurnoutState? Needs(PieceConfig piece, int? a, int? b) {
        var legs = TrackLegs.Legs(piece);
        foreach (var d in new[] { a, b }) {
            switch (legs.FirstOrDefault(l => l.Direction == d)?.Kind) {
                case LegKind.Through: return DCCTurnoutState.Closed;
                case LegKind.Diverging: return DCCTurnoutState.Thrown;
            }
        }
        return null;
    }

    /// <summary>The path's turnouts, blocks and problems; null when it needs one turnout both ways.</summary>
    private TracedPath? Finish(List<TraceStep> steps) {
        var turnouts = new List<RouteTurnout>();
        var states = new Dictionary<string, DCCTurnoutState>(StringComparer.Ordinal);
        var blocks = new List<string>();
        var problems = new List<string>();
        foreach (var step in steps) {
            var piece = PieceAt(step.Place)!;
            if (piece.Block is { } block && !blocks.Contains(block)) blocks.Add(block);
            if (!TrackLegs.IsTurnout(piece) || Needs(piece, step.From, step.To) is not { } state) continue;
            if (piece.Turnout is not { } id) {
                problems.Add($"passes a turnout piece with no turnout (panel '{step.Place.Panel}', piece {step.Place.Piece + 1})");
                continue;
            }
            if (states.TryGetValue(id, out var already)) {
                if (already != state) return null;
                continue;
            }
            states[id] = state;
            turnouts.Add(new RouteTurnout(id, state == DCCTurnoutState.Closed ? "normal" : "thrown"));
        }
        return new TracedPath(steps, turnouts, blocks, problems);
    }
}
