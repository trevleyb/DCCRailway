using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;
using DCCRailway.Service.Topology;

namespace DCCRailway.Web.Panels;

/// <summary>
/// Which legs of which pieces the set routes run over, so a panel can mark them. Each turnout piece of a set route is marked on
/// its toe and its set leg. From each marked leg the plain track is walked: reaching a turnout piece of the same route, the whole
/// walk is marked; reaching anything else (an end, a buffer, another turnout), the walk is marked up to the first change of block.
/// </summary>
public static class RouteMarks {
    private static readonly IReadOnlySet<int> None = new HashSet<int>();
    private static readonly object Gate = new();
    private static (ConfigSnapshot Config, string Active, IReadOnlyDictionary<TrackPlace, IReadOnlySet<int>> Marks)? _last;

    /// <summary>The marked legs of piece <paramref name="piece"/> of panel <paramref name="panel"/> in <paramref name="s"/>; none when no set route runs over it.</summary>
    public static IReadOnlySet<int> LegsOf(RailwaySnapshot? s, string panel, int piece) {
        if (s is null) return None;
        var active = s.Routes.Where(r => r.State == RouteState.Active).Select(r => r.Id).Order(StringComparer.Ordinal).ToList();
        if (active.Count == 0) return None;
        var key = string.Join("\n", active);
        IReadOnlyDictionary<TrackPlace, IReadOnlySet<int>> marks;
        lock (Gate) {
            if (_last is { } last && ReferenceEquals(last.Config, s.Config) && last.Active == key) marks = last.Marks;
            else {
                marks = Of(Topologies.For(s.Config), s.Config.Routes, active);
                _last = (s.Config, key, marks);
            }
        }
        return marks.GetValueOrDefault(new TrackPlace(panel, piece)) ?? None;
    }

    public static IReadOnlyDictionary<TrackPlace, IReadOnlySet<int>> Of(TrackTopology t, IReadOnlyList<RouteConfig> routes, IReadOnlyCollection<string> active) {
        var marks = new Dictionary<TrackPlace, HashSet<int>>();
        void Mark(TrackPlace place, int leg) {
            if (!marks.TryGetValue(place, out var legs)) marks[place] = legs = [];
            legs.Add(leg);
        }
        foreach (var route in routes.Where(r => active.Contains(r.Id))) {
            var positions = route.Turnouts.Where(x => x.State() is not null).GroupBy(x => x.Turnout).ToDictionary(g => g.Key, g => g.First().State()!.Value);
            foreach (var (place, piece) in t.Pieces()) {
                if (!TrackLegs.IsTurnout(piece) || piece.Turnout is not { } id || !positions.TryGetValue(id, out var position)) continue;
                var set = position == Common.Types.DCCTurnoutState.Thrown ? LegKind.Diverging : LegKind.Through;
                foreach (var leg in TrackLegs.Legs(piece).Where(l => l.Kind == LegKind.Straight || l.Kind == set)) {
                    Mark(place, leg.Direction);
                    foreach (var (p, legs) in Walk(t, new TrackEnd(place, leg.Direction), positions))
                        foreach (var l in legs) Mark(p, l);
                }
            }
        }
        return marks.ToDictionary(m => m.Key, m => (IReadOnlySet<int>)m.Value);
    }

    /// <summary>The plain track walked out from <paramref name="from"/>, with the legs it uses, as far as the rule marks it.</summary>
    private static List<(TrackPlace Place, int[] Legs)> Walk(TrackTopology t, TrackEnd from, IReadOnlyDictionary<string, Common.Types.DCCTurnoutState> route) {
        var walked = new List<(TrackPlace Place, int[] Legs, string? Block)>();
        var seen = new HashSet<TrackPlace> { from.Place };
        var end = from;
        while (t.JoinedTo(end) is { } next && seen.Add(next.Place) && t.PieceAt(next.Place) is { } piece) {
            if (TrackLegs.IsTurnout(piece)) {
                if (piece.Turnout is { } id && route.ContainsKey(id)) return [.. walked.Select(w => (w.Place, w.Legs))];
                break;
            }
            var exit = TrackLegs.Legs(piece).FirstOrDefault(l => l.Direction != next.Direction);
            walked.Add((next.Place, exit is null ? [next.Direction] : [next.Direction, exit.Direction], piece.Block));
            if (exit is null) break;
            end = new TrackEnd(next.Place, exit.Direction);
        }
        if (walked.Count == 0) return [];
        var block = walked[0].Block;
        return [.. walked.TakeWhile(w => w.Block == block).Select(w => (w.Place, w.Legs))];
    }
}
