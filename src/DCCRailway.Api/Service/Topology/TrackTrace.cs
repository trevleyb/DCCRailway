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
    /// passes no piece twice. A piece entered by a leg is left by the other end of any of its ways that has that leg, and the
    /// path needs that way's turnouts set as the way says. A path that needs one turnout both ways (one id drawn as two pieces)
    /// is not offered.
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
            var exits = node.From is { } entered ? Exits(piece, entered) : StartExits(piece);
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

    /// <summary>Whether leaving <paramref name="node"/>'s piece by <paramref name="exit"/> needs a turnout the other way from an earlier piece.</summary>
    private bool Conflicts(Node node, PieceConfig piece, int exit) {
        var mine = NamedNeeds(piece, node.From, exit);
        if (mine.Count == 0) return false;
        for (Node child = node, n = node.Parent!; n is not null; child = n, n = n.Parent!)
            foreach (var (id, was) in NamedNeeds(PieceAt(n.Place)!, n.From, child.ParentTo))
                if (mine.Any(m => m.Id == id && m.State != was)) return true;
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

    /// <summary>The ends a piece entered by <paramref name="entered"/> can be left by: the other end of each of its ways with that end.</summary>
    private static IEnumerable<int> Exits(PieceConfig piece, int entered) =>
        TrackLegs.Ways(piece).SelectMany(w => w.A == entered ? [w.B] : w.B == entered ? [w.A] : Array.Empty<int>()).Distinct();

    /// <summary>The ends a path may leave its first piece by: every leg, and a link's far end.</summary>
    private static IEnumerable<int> StartExits(PieceConfig piece) =>
        TrackLegs.Legs(piece).Select(l => l.Direction).Concat(TrackLegs.Ways(piece).SelectMany(w => new[] { w.A, w.B })).Distinct();

    /// <summary>
    /// What a piece needs for a path between two of its ends (either may be null, at the start or the end): the needs of the way
    /// between them; with one end, the needs every way with that end shares. Turnouts first, then second.
    /// </summary>
    private static IReadOnlyList<WayNeed> Needs(PieceConfig piece, int? a, int? b) {
        var ways = TrackLegs.Ways(piece).Where(w => Has(w, a) && Has(w, b)).ToList();
        if (ways.Count == 0) return [];
        return [.. ways[0].Needs.Where(n => ways.All(w => w.Needs.Contains(n))).OrderBy(n => n.Slot)];

        static bool Has(TrackWay w, int? end) => end is not { } e || w.A == e || w.B == e;
    }

    /// <summary>The needs of <see cref="Needs"/> whose turnout has an id, by id.</summary>
    private static List<(string Id, DCCTurnoutState State)> NamedNeeds(PieceConfig piece, int? a, int? b) {
        var ids = TrackLegs.TurnoutIds(piece);
        return [.. Needs(piece, a, b).Select(n => (Id: ids[(int)n.Slot], n.State)).Where(n => !string.IsNullOrWhiteSpace(n.Id)).Select(n => (n.Id!, n.State))];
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
            var ids = TrackLegs.TurnoutIds(piece);
            var unnamed = false;
            foreach (var need in Needs(piece, step.From, step.To)) {
                if (ids[(int)need.Slot] is not { Length: > 0 } id || string.IsNullOrWhiteSpace(id)) {
                    unnamed = true;
                    continue;
                }
                if (states.TryGetValue(id, out var already)) {
                    if (already != need.State) return null;
                    continue;
                }
                states[id] = need.State;
                turnouts.Add(new RouteTurnout(id, need.State == DCCTurnoutState.Closed ? "normal" : "thrown"));
            }
            if (unnamed) problems.Add($"passes a turnout piece with no turnout (panel '{step.Place.Panel}', piece {step.Place.Piece + 1})");
        }
        return new TracedPath(steps, turnouts, blocks, problems);
    }
}
