using DCCRailway.Service.Config;

namespace DCCRailway.Service.Topology;

/// <summary>A signal piece (<paramref name="Signal"/>), the track piece it stands on (null when none) and the way it faces (0 = north, clockwise).</summary>
public sealed record SignalPlace(TrackPlace Signal, TrackPlace? Track, int Facing);

/// <summary>
/// What a signal protects, worked out from the plan. A block signal has <see cref="Next"/> and <see cref="NextSignal"/>; a signal at a
/// facing turnout also has <see cref="Turnout"/>, with <see cref="Next"/>/<see cref="NextSignal"/> along its through leg (normal) and
/// <see cref="Diverging"/>/<see cref="DivSignal"/> along its diverging leg (thrown). What could not be worked out is in <see cref="Problems"/>.
/// </summary>
public sealed record SignalProtection(string SignalId, SignalPlace? Place, string? Next, string? NextSignal, string? Turnout = null,
    string? Diverging = null, string? DivSignal = null, IReadOnlyList<string>? Problems = null) {
    public bool IsTurnout => Turnout is not null;
}

public sealed partial class TrackTopology {
    private const int Farthest = 1000; // pieces walked looking for a block or the next signal

    private Dictionary<(TrackPlace, int), string>? _signalsOn;

    /// <summary>
    /// Where signal <paramref name="signalId"/> is drawn, in panel-id order then piece order. A signal piece governs trains travelling
    /// the way it faces (its rotation). It stands on the track piece in its own cell, else the one in the cell to its left of travel
    /// (the signal is drawn on the track's right), else the one to its right; that piece must have a leg pointing the way it faces.
    /// </summary>
    public IReadOnlyList<SignalPlace> Placements(string signalId) {
        var found = new List<SignalPlace>();
        foreach (var panel in _panels.Values.OrderBy(p => p.Id, StringComparer.Ordinal))
            for (var i = 0; i < panel.Pieces.Count; i++)
                if (panel.Pieces[i] is { Type: PieceTypes.Signal } piece && piece.Signal == signalId) found.Add(Place(panel, i, piece));
        return found;
    }

    private static SignalPlace Place(PanelConfig panel, int index, PieceConfig piece) {
        var facing = TrackLegs.Steps(piece);
        foreach (var side in new int?[] { null, (facing + 6) % 8, (facing + 2) % 8 }) {
            var (col, row) = side is { } d ? (piece.Col + Dx[d], piece.Row + Dy[d]) : (piece.Col, piece.Row);
            for (var j = 0; j < panel.Pieces.Count; j++)
                if (panel.Pieces[j] is { } other && other.Col == col && other.Row == row && TrackLegs.IsTrack(other)
                    && TrackLegs.Legs(other).Any(l => l.Direction == facing))
                    return new SignalPlace(new TrackPlace(panel.Id, index), new TrackPlace(panel.Id, j), facing);
        }
        return new SignalPlace(new TrackPlace(panel.Id, index), null, facing);
    }

    /// <summary>What signal <paramref name="signalId"/> protects, from its first placement on track (see <see cref="Placements"/>).</summary>
    public SignalProtection Protects(string signalId) {
        var problems = new List<string>();
        var placements = Placements(signalId);
        if (placements.Count == 0) return new SignalProtection(signalId, null, null, null, Problems: ["not drawn on any panel"]);
        var place = placements.FirstOrDefault(p => p.Track is not null) ?? placements[0];
        var panels = placements.Select(p => p.Signal.Panel).Distinct().Count();
        if (panels > 1) problems.Add($"drawn on {panels} panels; the first, '{place.Signal.Panel}', is used");
        if (place.Track is not { } start) {
            problems.Insert(0, "the track beside it does not run the way it faces");
            return new SignalProtection(signalId, place, null, null, Problems: problems);
        }

        var visited = new HashSet<TrackPlace> { start };
        var at = start;
        var exit = place.Facing;
        for (var n = 0; n < Farthest; n++) {
            if (JoinedTo(new TrackEnd(at, exit)) is not { } next || !visited.Add(next.Place)) break;
            var piece = PieceAt(next.Place)!;
            if (TrackLegs.IsTurnout(piece) && TrackLegs.Legs(piece).FirstOrDefault(l => l.Direction == next.Direction)?.Kind == LegKind.Straight) {
                var legs = TrackLegs.Legs(piece);
                var normal = Way(next.Place, legs.First(l => l.Kind == LegKind.Through).Direction, "when normal: ", problems);
                var thrown = Way(next.Place, legs.First(l => l.Kind == LegKind.Diverging).Direction, "when thrown: ", problems);
                if (piece.Turnout is null) problems.Add($"its turnout piece names no turnout (panel '{next.Place.Panel}', piece {next.Place.Piece + 1})");
                return new SignalProtection(signalId, place, normal.Block, normal.Signal, piece.Turnout ?? "", thrown.Block, thrown.Signal, problems);
            }
            if (piece.Block is { } block) {
                var signal = NextSignal(next.Place, next.Direction, visited, "", problems);
                return new SignalProtection(signalId, place, block, signal, Problems: problems);
            }
            if (Exits(piece, next.Direction).ToList() is not [var only]) break;
            (at, exit) = (next.Place, only);
        }
        problems.Insert(0, "the track ends before any block");
        return new SignalProtection(signalId, place, null, null, Problems: problems);
    }

    /// <summary>The first block, and the next signal after it, leaving <paramref name="turnout"/> by <paramref name="leg"/>.</summary>
    private (string? Block, string? Signal) Way(TrackPlace turnout, int leg, string prefix, List<string> problems) {
        var visited = new HashSet<TrackPlace> { turnout };
        var (at, exit) = (turnout, leg);
        for (var n = 0; n < Farthest; n++) {
            if (JoinedTo(new TrackEnd(at, exit)) is not { } next || !visited.Add(next.Place)) break;
            var piece = PieceAt(next.Place)!;
            if (piece.Block is { } block) return (block, NextSignal(next.Place, next.Direction, visited, prefix, problems));
            var exits = Exits(piece, next.Direction).ToList();
            if (exits.Count > 1) {
                problems.Add(prefix + "another facing turnout before any block");
                return (null, null);
            }
            if (exits is not [var only]) break;
            (at, exit) = (next.Place, only);
        }
        problems.Add(prefix + "the track ends before any block");
        return (null, null);
    }

    /// <summary>The first signal standing on a piece the walk passes, from <paramref name="from"/> on, facing the way the walk leaves it.</summary>
    private string? NextSignal(TrackPlace from, int entered, HashSet<TrackPlace> visited, string prefix, List<string> problems) {
        _signalsOn ??= SignalsOn();
        var (at, into) = (from, entered);
        for (var n = 0; n < Farthest; n++) {
            var exits = Exits(PieceAt(at)!, into).ToList();
            if (exits.Count > 1) {
                problems.Add(prefix + "a turnout before the next signal");
                return null;
            }
            if (exits.Count == 0) break;
            if (_signalsOn.GetValueOrDefault((at, exits[0])) is { } signal) return signal;
            if (JoinedTo(new TrackEnd(at, exits[0])) is not { } next || !visited.Add(next.Place)) break;
            (at, into) = (next.Place, next.Direction);
        }
        problems.Add(prefix + "no next signal found");
        return null;
    }

    /// <summary>Each signal by the track piece it stands on and the way it faces; the first drawn (panel id, then piece) wins.</summary>
    private Dictionary<(TrackPlace, int), string> SignalsOn() {
        var on = new Dictionary<(TrackPlace, int), string>();
        foreach (var panel in _panels.Values.OrderBy(p => p.Id, StringComparer.Ordinal))
            for (var i = 0; i < panel.Pieces.Count; i++)
                if (panel.Pieces[i] is { Type: PieceTypes.Signal, Signal: { } id } piece && Place(panel, i, piece) is { Track: { } track } place)
                    on.TryAdd((track, place.Facing), id);
        return on;
    }
}
