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
    /// <summary>A partial path: a piece, the leg it was entered by (null at the start), and the step before it with the leg that step left by.</summary>
    private sealed record Node(TrackPlace Place, int? From, Node? Parent, int? ParentTo, int Length);

    /// <summary>
    /// The paths from <paramref name="from"/> to <paramref name="to"/>, shortest first, at most <paramref name="most"/>; none when
    /// either is not track or nothing joins them. A path leaves the start by any leg and may enter the end by any leg, and
    /// passes no piece twice. A turnout entered at its toe is left by its through leg (normal) or diverging leg (thrown); entered
    /// by either, it is left by its toe, set that way. Through to diverging is never a path. A path that needs one turnout both
    /// ways (one id drawn as two pieces) is not offered.
    /// </summary>
    /// <remarks>
    /// A breadth-first search over (piece, leg entered by), each expanded at most <paramref name="most"/> times, so its cost grows
    /// with the size of the track, not with the number of ways through it: a double track with twenty crossovers has over a
    /// million ways, and the search looks at a few thousand steps.
    /// </remarks>
    public IReadOnlyList<TracedPath> Trace(TrackPlace from, TrackPlace to, int most = 4) {
        if (most < 1 || PieceAt(from) is not { } start || !TrackLegs.IsTrack(start) || PieceAt(to) is not { } end || !TrackLegs.IsTrack(end)) return [];
        if (from == to) return [Finish([new TraceStep(from, null, null)])!];

        var found = new List<TracedPath>();
        var expanded = new Dictionary<(TrackPlace, int), int>();
        var queue = new Queue<Node>();
        queue.Enqueue(new Node(from, null, null, null, 1));
        while (queue.Count > 0 && found.Count < most) {
            var node = queue.Dequeue();
            if (node.Place == to) {
                if (Finish(Steps(node)) is { } done) found.Add(done);
                continue;
            }
            var key = (node.Place, node.From ?? -1);
            var seen = expanded.GetValueOrDefault(key);
            if (seen >= most) continue;
            expanded[key] = seen + 1;

            var piece = PieceAt(node.Place)!;
            var exits = node.From is { } entered ? Exits(piece, entered) : TrackLegs.Legs(piece).Where(l => !IsBuffer(piece, l)).Select(l => l.Direction);
            foreach (var exit in exits) {
                if (JoinedTo(new TrackEnd(node.Place, exit)) is not { } next) continue;
                if (Passes(node, next.Place) || Conflicts(node, piece, exit)) continue;
                queue.Enqueue(new Node(next.Place, next.Direction, node, exit, node.Length + 1));
            }
        }
        return found;
    }

    /// <summary>Whether the path ending at <paramref name="node"/> already passes <paramref name="place"/>.</summary>
    private static bool Passes(Node? node, TrackPlace place) {
        for (; node is not null; node = node.Parent) if (node.Place == place) return true;
        return false;
    }

    /// <summary>Whether leaving <paramref name="node"/>'s turnout piece by <paramref name="exit"/> needs it the other way from an earlier piece of the same turnout.</summary>
    private bool Conflicts(Node node, PieceConfig piece, int exit) {
        if (!TrackLegs.IsTurnout(piece) || string.IsNullOrWhiteSpace(piece.Turnout) || Needs(piece, node.From, exit) is not { } state) return false;
        for (Node child = node, n = node.Parent!; n is not null; child = n, n = n.Parent!) {
            var other = PieceAt(n.Place)!;
            if (other.Turnout == piece.Turnout && TrackLegs.IsTurnout(other) && Needs(other, n.From, child.ParentTo) is { } was && was != state) return true;
        }
        return false;
    }

    private static List<TraceStep> Steps(Node last) {
        var steps = new List<TraceStep>();
        int? to = null;
        for (var n = last; n is not null; n = n.Parent) {
            steps.Add(new TraceStep(n.Place, n.From, to));
            to = n.ParentTo;
        }
        steps.Reverse();
        return steps;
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
