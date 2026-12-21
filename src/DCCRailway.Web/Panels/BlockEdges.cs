using DCCRailway.Service.Config;
using DCCRailway.Service.Topology;

namespace DCCRailway.Web.Panels;

/// <summary>
/// Where the plan draws a detector tick: each joint between two pieces in different blocks (no block counts as one) where at
/// least one of the two blocks has a sensor, so a train is seen crossing it.
/// </summary>
public static class BlockEdges {
    /// <summary>
    /// For each piece of panel <paramref name="panel"/>, the leg directions where it meets such a joint. A joint inside the panel
    /// is listed once, on the piece with the lower index; one that runs to another panel, on this panel's piece.
    /// </summary>
    public static IReadOnlyDictionary<int, IReadOnlySet<int>> Of(TrackTopology t, IReadOnlyList<BlockConfig> blocks, string panel) {
        var detected = blocks.Where(b => b.Sensors.Count > 0).Select(b => b.Id).ToHashSet(StringComparer.Ordinal);
        var edges = new Dictionary<int, HashSet<int>>();
        foreach (var (place, piece) in t.Pieces().Where(p => p.Place.Panel == panel)) {
            foreach (var leg in TrackLegs.Legs(piece)) {
                if (t.JoinedTo(new TrackEnd(place, leg.Direction)) is not { } other || t.PieceAt(other.Place) is not { } next) continue;
                if (next.Block == piece.Block) continue;
                if (!(piece.Block is { } a && detected.Contains(a)) && !(next.Block is { } b && detected.Contains(b))) continue;
                if (other.Place.Panel == panel && other.Place.Piece < place.Piece) continue; // the other piece draws it
                if (!edges.TryGetValue(place.Piece, out var legs)) edges[place.Piece] = legs = [];
                legs.Add(leg.Direction);
            }
        }
        return edges.ToDictionary(e => e.Key, e => (IReadOnlySet<int>)e.Value);
    }
}
