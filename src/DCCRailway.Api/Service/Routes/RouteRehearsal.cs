using DCCRailway.Common.Types;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;

namespace DCCRailway.Service.Routes;

/// <summary>A turnout in a rehearsal: how it lies now (null when not known) and how the route sets it.</summary>
public sealed record RehearsedTurnout(string Turnout, DCCTurnoutState? Now, DCCTurnoutState To);

/// <summary>
/// What setting a route would do, without moving anything: the turnouts that would move (a turnout not known counts as moving),
/// the turnouts already set its way, and the routes now set or setting that it would unset.
/// </summary>
public sealed record RouteRehearsal(string Route, IReadOnlyList<RehearsedTurnout> Moves, IReadOnlyList<RehearsedTurnout> Stays,
                                   IReadOnlyList<RouteClash> Unsets) {
    /// <summary>The rehearsal of route <paramref name="routeId"/> against a snapshot.</summary>
    /// <exception cref="KeyNotFoundException">the snapshot has no such route.</exception>
    public static RouteRehearsal Of(RailwaySnapshot s, string routeId) {
        var turnouts = s.Turnouts.ToDictionary(t => t.Id, t => t.Position, StringComparer.Ordinal);
        var routes = s.Routes.ToDictionary(r => r.Id, r => r.State, StringComparer.Ordinal);
        return Of(s.Config.Routes, routeId, id => turnouts.TryGetValue(id, out var p) ? p : null, id => routes.GetValueOrDefault(id));
    }

    /// <summary>The rehearsal of route <paramref name="routeId"/> among <paramref name="routes"/>, given how each turnout lies and each route stands.</summary>
    /// <exception cref="KeyNotFoundException">no route has that id.</exception>
    public static RouteRehearsal Of(IReadOnlyList<RouteConfig> routes, string routeId, Func<string, DCCTurnoutState?> position, Func<string, RouteState> state) {
        var route = routes.FirstOrDefault(r => r.Id == routeId) ?? throw new KeyNotFoundException($"unknown route '{routeId}'");
        var moves = new List<RehearsedTurnout>();
        var stays = new List<RehearsedTurnout>();
        foreach (var t in route.Turnouts) {
            if (t.State() is not { } to) continue; // the checker refuses such a route
            var now = position(t.Turnout) is { } p and not DCCTurnoutState.Unknown ? p : (DCCTurnoutState?)null;
            (now == to ? stays : moves).Add(new RehearsedTurnout(t.Turnout, now, to));
        }
        var unsets = RouteClashes.With(route, routes.Where(r => state(r.Id) is RouteState.Active or RouteState.Setting));
        return new RouteRehearsal(route.Id, moves, stays, unsets);
    }
}
