using DCCRailway.Service.Config;

namespace DCCRailway.Service.Topology;

/// <summary>
/// A signal piece (<paramref name="Signal"/>), the track piece it stands on (null when none) and the way it faces (0 = north, clockwise).
/// <paramref name="BothSides"/>: track that runs its way lies on both sides of it, and the one on its left was taken.
/// </summary>
public sealed record SignalPlace(TrackPlace Signal, TrackPlace? Track, int Facing, bool BothSides = false);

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
        var at = new TrackPlace(panel.Id, index);
        if (TrackIn(panel, piece.Col, piece.Row, facing) is { } own) return new SignalPlace(at, own, facing);
        var left = TrackIn(panel, piece.Col + Dx[(facing + 6) % 8], piece.Row + Dy[(facing + 6) % 8], facing);
        var right = TrackIn(panel, piece.Col + Dx[(facing + 2) % 8], piece.Row + Dy[(facing + 2) % 8], facing);
        return new SignalPlace(at, left ?? right, facing, left is not null && right is not null);
    }

    /// <summary>The first track piece in cell <paramref name="col"/>,<paramref name="row"/> with a leg pointing <paramref name="facing"/>.</summary>
    private static TrackPlace? TrackIn(PanelConfig panel, int col, int row, int facing) {
        for (var j = 0; j < panel.Pieces.Count; j++)
            if (panel.Pieces[j] is { } other && other.Col == col && other.Row == row && TrackLegs.IsTrack(other)
                && TrackLegs.Legs(other).Any(l => l.Direction == facing))
                return new TrackPlace(panel.Id, j);
        return null;
    }

    /// <summary>What signal <paramref name="signalId"/> protects, from its first placement on track (see <see cref="Placements"/>).</summary>
    public SignalProtection Protects(string signalId) {
        var problems = new List<string>();
        var placements = Placements(signalId);
        if (placements.Count == 0) return new SignalProtection(signalId, null, null, null, Problems: ["not drawn on any panel"]);
        var place = placements.FirstOrDefault(p => p.Track is not null) ?? placements[0];
        var panels = placements.Select(p => p.Signal.Panel).Distinct().Count();
        if (panels > 1) problems.Add($"drawn on {panels} panels; the first, '{place.Signal.Panel}', is used");
        if (place.BothSides) problems.Add("track on both sides; the one on its left is used");
        if (place.Track is not { } start) {
            problems.Insert(0, "the track beside it does not run the way it faces");
            return new SignalProtection(signalId, place, null, null, Problems: problems);
        }

        // Drawn beside its facing turnout, facing the way from its toe: it is that turnout's signal.
        if (PieceAt(start) is { } two && PieceTypes.TwoTurnouts.Contains(two.Type)) return NotWorkedOut(signalId, place, problems);
        if (PieceAt(start) is { } own && TrackLegs.IsTurnout(own) && TrackLegs.Legs(own).Any(l => l.Direction == place.Facing && l.Kind is LegKind.Through or LegKind.Diverging))
            return AtTurnout(signalId, place, start, own, problems);

        var visited = new HashSet<TrackPlace> { start };
        var at = start;
        var exit = place.Facing;
        for (var n = 0; n < Farthest; n++) {
            if (JoinedTo(new TrackEnd(at, exit)) is not { } next || !visited.Add(next.Place)) break;
            var piece = PieceAt(next.Place)!;
            if (PieceTypes.TwoTurnouts.Contains(piece.Type)) return NotWorkedOut(signalId, place, problems);
            if (TrackLegs.IsTurnout(piece) && TrackLegs.Legs(piece).FirstOrDefault(l => l.Direction == next.Direction)?.Kind == LegKind.Straight)
                return AtTurnout(signalId, place, next.Place, piece, problems);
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

    /// <summary>A signal reaching a 3-way or slip before any block: what it protects is not worked out yet.</summary>
    private static SignalProtection NotWorkedOut(string signalId, SignalPlace place, List<string> problems) {
        problems.Insert(0, "signals at 3-way turnouts and slips are not worked out yet");
        return new SignalProtection(signalId, place, null, null, Problems: problems);
    }

    private SignalProtection AtTurnout(string signalId, SignalPlace place, TrackPlace at, PieceConfig piece, List<string> problems) {
        var legs = TrackLegs.Legs(piece);
        var normal = Way(at, legs.First(l => l.Kind == LegKind.Through).Direction, "when normal: ", problems);
        var thrown = Way(at, legs.First(l => l.Kind == LegKind.Diverging).Direction, "when thrown: ", problems);
        if (piece.Turnout is null) problems.Add($"its turnout piece names no turnout (panel '{at.Panel}', piece {at.Piece + 1})");
        return new SignalProtection(signalId, place, normal.Block, normal.Signal, piece.Turnout ?? "", thrown.Block, thrown.Signal, problems);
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
                if (exits.Select(e => _signalsOn.GetValueOrDefault((at, e))).OfType<string>().FirstOrDefault() is { } atTurnout) return atTurnout;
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
