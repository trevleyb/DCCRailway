using DCCRailway.Common.Types;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;
using DCCRailway.Web.Test.Fakes;

namespace DCCRailway.Web.Test.Panels;

/// <summary>Small railways for panel tests: turnouts t1 and t2 on "sim", blocks A and B, a route, lines and the given panels.</summary>
internal static class PanelFixtures {
    public static readonly LineConfig Main = new("main", "#4F8F00", 6) { Name = "Main line" };
    public static readonly LineConfig Yard = new("yard", "#6D4C41", 4);

    /// <summary>
    /// t1 closed and t2 thrown; block A occupied with tag 4472, block B clear; route r1 (t1 normal, t2 thrown) active; the display
    /// is <paramref name="display"/> resolved, or the defaults.
    /// </summary>
    public static RailwaySnapshot Railway(IReadOnlyList<PanelConfig> panels, DisplayConfig? display = null,
                                          RouteState route = RouteState.Active) {
        var s = FakeControl.SnapshotOf(turnouts: [new TurnoutConfig("t1", "sim", 1), new TurnoutConfig("t2", "sim", 2)]);
        var config = s.Config with {
            Blocks = [new BlockConfig("A", []), new BlockConfig("B", [])],
            Routes = [new RouteConfig("r1", [new RouteTurnout("t1", "normal"), new RouteTurnout("t2", "thrown")])],
            Lines = [Main, Yard],
            Display = (display ?? new DisplayConfig()).Resolved(),
            Panels = panels.Count > 0 ? panels : null,
        };
        return s with {
            Config = config,
            Turnouts = [s.Turnouts[0] with { Position = DCCTurnoutState.Closed }, s.Turnouts[1] with { Position = DCCTurnoutState.Thrown }],
            Blocks = [new BlockSnapshot("A", [], true) { Tag = "4472" }, new BlockSnapshot("B", [], false)],
            Routes = [new RouteSnapshot("r1", null, route)],
        };
    }

    public static PanelConfig Panel(string id, params PieceConfig[] pieces) => new(id, 4, 3, pieces);
}
