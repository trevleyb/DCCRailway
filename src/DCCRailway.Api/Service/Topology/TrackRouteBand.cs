using DCCRailway.Common.Types;
using DCCRailway.Service.Config;

namespace DCCRailway.Service.Topology;

public sealed partial class TrackTopology {
    /// <summary>
    /// The soft band a set route draws, by piece: the legs the band runs over. Each piece that is a turnout of the route is set
    /// to the route's positions, and its set way is in the band. From each end of those ways the band runs outward over pieces
    /// with no block and over the route's turnouts; from the first piece with a block it keeps on while the block stays the
    /// same. It stops at a block change, a buffer, a loose end and a turnout the route does not set (which is not in the band).
    /// Empty when none of the route's turnouts is drawn.
    /// </summary>
    public IReadOnlyDictionary<TrackPlace, IReadOnlySet<int>> RouteBand(RouteConfig route) {
        var positions = new Dictionary<string, DCCTurnoutState>(StringComparer.Ordinal);
        foreach (var t in route.Turnouts)
            if (t.State() is { } state) positions.TryAdd(t.Turnout, state);
        DCCTurnoutState? State(string id) => positions.TryGetValue(id, out var s) ? s : null;

        var band = new Dictionary<TrackPlace, HashSet<int>>();
        void Add(TrackPlace place, int direction) {
            if (direction == TrackLegs.Away) return;
            if (!band.TryGetValue(place, out var legs)) band[place] = legs = [];
            legs.Add(direction);
        }

        var visited = new HashSet<(TrackPlace, int)>();
        void Outward(TrackEnd end) {
            string? block = null;
            while (visited.Add((end.Place, end.Direction)) && JoinedTo(end) is { } next) {
                var piece = PieceAt(next.Place)!;
                TrackWay? way;
                if (TrackLegs.TurnoutIds(piece) is { Count: > 0 }) {
                    // a turnout the route does not set, wholly or in part, ends the band before it
                    if (TrackLegs.SetWays(piece, State) is not { } set) return;
                    way = set.FirstOrDefault(w => w.A == next.Direction || w.B == next.Direction);
                    if (way is null) return;
                } else {
                    if (piece.Block is { } b) {
                        if (block is null) block = b;
                        else if (b != block) return;
                    } else if (block is not null) return;
                    way = TrackLegs.Ways(piece).FirstOrDefault(w => w.A == next.Direction || w.B == next.Direction);
                }
                Add(next.Place, next.Direction);
                if (way is null) return; // an end piece: the buffer
                var exit = way.A == next.Direction ? way.B : way.A;
                Add(next.Place, exit);
                end = new TrackEnd(next.Place, exit);
            }
        }

        foreach (var (place, piece) in Pieces().ToList()) {
            if (!TrackLegs.TurnoutIds(piece).Any(id => id is not null && positions.ContainsKey(id))) continue;
            if (TrackLegs.SetWays(piece, State) is not { } ways) continue;
            foreach (var way in ways) {
                Add(place, way.A);
                Add(place, way.B);
                Outward(new TrackEnd(place, way.A));
                Outward(new TrackEnd(place, way.B));
            }
        }
        return band.ToDictionary(b => b.Key, b => (IReadOnlySet<int>)b.Value);
    }
}
