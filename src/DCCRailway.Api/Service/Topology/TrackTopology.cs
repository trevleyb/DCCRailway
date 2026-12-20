using DCCRailway.Service.Config;

namespace DCCRailway.Service.Topology;

/// <summary>A track piece: its panel's id and its index in the panel's list.</summary>
public sealed record TrackPlace(string Panel, int Piece);

/// <summary>One leg of a track piece, towards <paramref name="Direction"/> (0 north, clockwise to 7 north-west).</summary>
public sealed record TrackEnd(TrackPlace Place, int Direction);

/// <summary>
/// How the track joins, worked out from the panels. Within a panel, a leg joins the leg facing it from the next cell (the
/// first such piece in list order). Across panels, a loose end that runs into a <c>link</c> to panel B joins a loose end of B
/// that runs into a link back: the k-th of one (by row, then column) with the k-th of the other. A terminator's end is a
/// buffer and joins nothing. The same turnout drawn on two panels is two pieces: only links join panels.
/// </summary>
public sealed partial class TrackTopology {
    private static readonly int[] Dx = [0, 1, 1, 1, 0, -1, -1, -1];
    private static readonly int[] Dy = [-1, -1, 0, 1, 1, 1, 0, -1];

    private readonly Dictionary<string, PanelConfig> _panels = new(StringComparer.Ordinal);
    private readonly Dictionary<TrackEnd, TrackEnd> _joins = [];
    private readonly List<TrackEnd> _loose = [], _buffers = [];
    private readonly List<string> _problems = [];

    private TrackTopology() { }

    /// <summary>The ends that join nothing and are not buffers, by panel, piece and direction.</summary>
    public IReadOnlyList<TrackEnd> LooseEnds => _loose;

    /// <summary>The terminators' ends, by panel, piece and direction.</summary>
    public IReadOnlyList<TrackEnd> Buffers => _buffers;

    /// <summary>What could not be joined cleanly, in words.</summary>
    public IReadOnlyList<string> Problems => _problems;

    /// <summary>The end that <paramref name="end"/> joins, or null.</summary>
    public TrackEnd? JoinedTo(TrackEnd end) => _joins.GetValueOrDefault(end);

    /// <summary>The piece at <paramref name="place"/>, or null when there is none.</summary>
    public PieceConfig? PieceAt(TrackPlace place) =>
        _panels.TryGetValue(place.Panel, out var p) && place.Piece >= 0 && place.Piece < p.Pieces.Count ? p.Pieces[place.Piece] : null;

    /// <summary>Every track piece, by panel and index.</summary>
    public IEnumerable<(TrackPlace Place, PieceConfig Piece)> Pieces() {
        foreach (var panel in _panels.Values)
            for (var i = 0; i < panel.Pieces.Count; i++)
                if (panel.Pieces[i] is { } piece && TrackLegs.IsTrack(piece)) yield return (new TrackPlace(panel.Id, i), piece);
    }

    /// <summary>The legs of the piece at <paramref name="place"/>; none when it is not track.</summary>
    public IReadOnlyList<Leg> LegsAt(TrackPlace place) => PieceAt(place) is { } piece ? TrackLegs.Legs(piece) : [];

    public static TrackTopology Of(RailwayConfig config) => Of(config.Panels);

    /// <summary>The topology of <paramref name="panels"/> (a snapshot's config carries them as a config does).</summary>
    public static TrackTopology Of(IReadOnlyList<PanelConfig> panels) {
        var t = new TrackTopology();
        foreach (var panel in panels) t._panels.TryAdd(panel.Id, panel);
        foreach (var panel in t._panels.Values) t.JoinWithin(panel);
        t.JoinLinks();
        foreach (var panel in t._panels.Values)
            for (var i = 0; i < panel.Pieces.Count; i++) {
                if (panel.Pieces[i] is not { } piece) continue;
                foreach (var leg in TrackLegs.Legs(piece)) {
                    var end = new TrackEnd(new TrackPlace(panel.Id, i), leg.Direction);
                    if (IsBuffer(piece, leg)) t._buffers.Add(end);
                    else if (!t._joins.ContainsKey(end)) t._loose.Add(end);
                }
            }
        return t;
    }

    private static bool IsBuffer(PieceConfig piece, Leg leg) => leg.Kind == LegKind.End && piece.Style == "terminator";

    private void JoinWithin(PanelConfig panel) {
        var cells = new Dictionary<(int, int), List<int>>();
        for (var i = 0; i < panel.Pieces.Count; i++)
            if (panel.Pieces[i] is { } piece && TrackLegs.IsTrack(piece)) {
                if (!cells.TryGetValue((piece.Col, piece.Row), out var list)) cells[(piece.Col, piece.Row)] = list = [];
                list.Add(i);
            }
        var told = new HashSet<(int, int)>();
        for (var i = 0; i < panel.Pieces.Count; i++) {
            if (panel.Pieces[i] is not { } piece || !TrackLegs.IsTrack(piece)) continue;
            foreach (var leg in TrackLegs.Legs(piece)) {
                if (IsBuffer(piece, leg)) continue;
                var end = new TrackEnd(new TrackPlace(panel.Id, i), leg.Direction);
                if (_joins.ContainsKey(end)) continue;
                var cell = (piece.Col + Dx[leg.Direction], piece.Row + Dy[leg.Direction]);
                if (!cells.TryGetValue(cell, out var there)) continue;
                var back = (leg.Direction + 4) % 8;
                var facing = there.Where(j => TrackLegs.Legs(panel.Pieces[j]).Any(l => l.Direction == back && !IsBuffer(panel.Pieces[j], l))).ToList();
                if (facing.Count > 1 && told.Add(cell)) _problems.Add($"panel '{panel.Id}': two track pieces meet at {cell.Item1},{cell.Item2}; the first is used");
                if (facing.Count == 0) continue;
                var other = new TrackEnd(new TrackPlace(panel.Id, facing[0]), back);
                if (_joins.ContainsKey(other)) continue;
                _joins[end] = other;
                _joins[other] = end;
            }
        }
    }

    private void JoinLinks() {
        // Each panel's loose ends that run into a link, by the panel the link leads to.
        var toward = new Dictionary<(string From, string To), List<(TrackEnd End, int Row, int Col)>>();
        foreach (var panel in _panels.Values) {
            var links = panel.Pieces.Where(p => p is { Type: PieceTypes.Link, Panel: not null } && p.Panel != panel.Id).ToList();
            if (links.Count == 0) continue;
            for (var i = 0; i < panel.Pieces.Count; i++) {
                if (panel.Pieces[i] is not { } piece || !TrackLegs.IsTrack(piece)) continue;
                foreach (var leg in TrackLegs.Legs(piece)) {
                    var end = new TrackEnd(new TrackPlace(panel.Id, i), leg.Direction);
                    if (IsBuffer(piece, leg) || _joins.ContainsKey(end)) continue;
                    var (col, row) = (piece.Col + Dx[leg.Direction], piece.Row + Dy[leg.Direction]);
                    var link = links.FirstOrDefault(l => col >= l.Col && col < l.Col + Math.Max(1, l.Width ?? 1) && row >= l.Row && row < l.Row + Math.Max(1, l.Height ?? 1));
                    if (link is null) continue;
                    if (!toward.TryGetValue((panel.Id, link.Panel!), out var list)) toward[(panel.Id, link.Panel!)] = list = [];
                    list.Add((end, row, col));
                }
            }
        }
        foreach (var ((from, to), ours) in toward.OrderBy(k => k.Key.From, StringComparer.Ordinal).ThenBy(k => k.Key.To, StringComparer.Ordinal)) {
            if (string.CompareOrdinal(from, to) > 0 && toward.ContainsKey((to, from))) continue; // paired from the other side
            var theirs = toward.GetValueOrDefault((to, from)) ?? [];
            if (!_panels.ContainsKey(to)) continue; // a link to no panel: the checker says so
            if (ours.Count != theirs.Count) {
                _problems.Add($"panels '{from}' and '{to}' have {ours.Count} and {theirs.Count} links to each other");
                continue;
            }
            var a = ours.OrderBy(e => e.Row).ThenBy(e => e.Col).ThenBy(e => e.End.Direction).ToList();
            var b = theirs.OrderBy(e => e.Row).ThenBy(e => e.Col).ThenBy(e => e.End.Direction).ToList();
            for (var k = 0; k < a.Count; k++) {
                _joins[a[k].End] = b[k].End;
                _joins[b[k].End] = a[k].End;
            }
        }
    }
}
