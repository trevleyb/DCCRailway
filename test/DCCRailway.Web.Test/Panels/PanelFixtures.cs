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

    /// <summary>
    /// Panel "main": blocks A and B either side of t1 (right) and t2 (left), joined by piece 3, with D beyond t2's through leg
    /// and C off t1's diverging leg; a route t1 normal, t2 thrown runs A → t1 → 3 → t2 → B. <paramref name="more"/> go after.
    /// </summary>
    public static PanelConfig RoutePanel(params PieceConfig[] more) => new("main", 12, 4, [
        Straight(0, 1, "A"), Straight(1, 1, "A"), new PieceConfig("turnout-right", 2, 1) { Turnout = "t1" }, Straight(3, 1),
        new PieceConfig("turnout-left", 4, 1) { Turnout = "t2" }, Straight(5, 1, "D"), Straight(6, 1, "D"),
        new PieceConfig("corner", 5, 0) { Rotation = 180, Block = "B" }, Straight(6, 0, "B"),
        new PieceConfig("corner", 3, 2) { Rotation = 45, Block = "C" }, Straight(4, 2, "C"), .. more]);

    public static PieceConfig Straight(int col, int row, string? block = null) => new("straight", col, row) { Block = block };
}
