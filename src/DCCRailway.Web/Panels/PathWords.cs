using DCCRailway.Common.Types;
using DCCRailway.Service.Api;
using DCCRailway.Service.Topology;
using DCCRailway.Web.State;

namespace DCCRailway.Web.Panels;

/// <summary>
/// Where a train on a tapped piece of track would go: each turnout's state as the server reports it, the walks put in words,
/// and the legs they run over on the panel shown, to light up.
/// </summary>
public static class PathWords {
    /// <summary>A turnout's state as the server reports it; null when not known or the link is not live.</summary>
    public static Func<string, DCCTurnoutState?> State(RailwaySnapshot? s, LinkState link) => id => {
        if (link != LinkState.Live || s is null) return null;
        return s.Turnouts.FirstOrDefault(t => t.Id == id)?.Position switch {
            DCCTurnoutState.Closed => DCCTurnoutState.Closed,
            DCCTurnoutState.Thrown => DCCTurnoutState.Thrown,
            _ => null
        };
    };

    /// <summary>The walks as one sentence: "One way, …. The other way, …."; empty when there are none.</summary>
    public static string Sentence(IReadOnlyList<WalkedPath> ways) => ways switch {
        [] => "",
        [var one] => $"One way, {Words(one)}. The other end is the end of the track.",
        [var one, var other, ..] => $"One way, {Words(one)}. The other way, {Words(other)}."
    };

    /// <summary>How one walk ends, in words.</summary>
    public static string Words(WalkedPath way) => way.End switch {
        WalkEnd.Loop => "it runs round and comes back here",
        WalkEnd.TooFar => "it runs on for more than 500 pieces",
        WalkEnd.Buffer => "it runs to the buffer stop at the end",
        WalkEnd.LooseEnd => "it runs to the end of the drawn track",
        WalkEnd.SetAgainst => $"it stops at turnout {way.Turnout}, set against it",
        _ => way.Turnout is { } id ? $"it reaches turnout {id}, whose position is not known" : "it reaches a turnout with no number"
    };

    /// <summary>
    /// The legs to light on panel <paramref name="panel"/>, by piece index: every leg the walks enter or leave by there, and the
    /// tapped piece's own legs (<paramref name="tappedLegs"/>).
    /// </summary>
    public static IReadOnlyDictionary<int, IReadOnlySet<int>> Traced(IReadOnlyList<WalkedPath> ways, string panel, int tapped, IEnumerable<int> tappedLegs) {
        var lit = new Dictionary<int, HashSet<int>> { [tapped] = [.. tappedLegs] };
        foreach (var step in ways.SelectMany(w => w.Steps).Where(s => s.Place.Panel == panel)) {
            if (!lit.TryGetValue(step.Place.Piece, out var legs)) lit[step.Place.Piece] = legs = [];
            if (step.From is { } from and not TrackLegs.Away) legs.Add(from);
            if (step.To is { } to and not TrackLegs.Away) legs.Add(to);
        }
        return lit.ToDictionary(p => p.Key, p => (IReadOnlySet<int>)p.Value);
    }
}
