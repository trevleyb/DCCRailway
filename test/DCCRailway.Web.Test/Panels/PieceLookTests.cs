using DCCRailway.Service.Topology;
using DCCRailway.Common.Types;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;
using DCCRailway.Web.Panels;
using DCCRailway.Web.State;
using static DCCRailway.Web.Test.Panels.PanelFixtures;

namespace DCCRailway.Web.Test.Panels;

/// <summary>How each piece looks, from the snapshot alone: never a state the server has not reported.</summary>
[TestFixture]
public class PieceLookTests {
    private static readonly RailwaySnapshot S = Railway([]);

    [Test]
    public void Track_takes_the_piece_colour_then_the_line_then_ink() {
        Assert.That(PieceLook.Track(S, LinkState.Live, new PieceConfig("straight", 0, 0) { Line = "main", Color = "#941100" }) is
            { Stroke: "#941100", Width: 6 });
        Assert.That(PieceLook.Track(S, LinkState.Live, new PieceConfig("straight", 0, 0) { Line = "yard" }) is { Stroke: "var(--dcc-plan-other, #6D4C41)", Width: 4 });
        Assert.That(PieceLook.Track(S, LinkState.Live, new PieceConfig("straight", 0, 0) { Line = "gone" }) is { Stroke: "var(--dcc-text)", Width: 4 });
        Assert.That(PieceLook.Track(S, LinkState.Live, new PieceConfig("straight", 0, 0) { Hidden = true }).Dashed, Is.True);
        Assert.That(PieceLook.Track(S, LinkState.Live, new PieceConfig("straight", 0, 0) { BorderColor = "#000000" }).Border, Is.EqualTo("#000000"));
    }

    [Test]
    public void Hidden_track_and_tunnels_are_dashed_and_faint() {
        Assert.Multiple(() => {
            Assert.That(PieceLook.Track(S, LinkState.Live, new PieceConfig("straight", 0, 0) { Hidden = true }) is { Dashed: true, Faint: true });
            Assert.That(PieceLook.Track(S, LinkState.Live, new PieceConfig("straight", 0, 0) { Style = "tunnel" }) is { Dashed: true, Faint: true });
            Assert.That(PieceLook.Track(S, LinkState.Live, new PieceConfig("straight", 0, 0) { Style = "bridge" }) is { Dashed: false, Faint: false });
            Assert.That(PieceLook.Out(new PieceConfig("straight", 0, 0) { Style = "tunnel" }), Is.EqualTo("in a tunnel"));
            Assert.That(PieceLook.Out(new PieceConfig("straight", 0, 0) { Hidden = true }), Is.EqualTo("on hidden track"));
            Assert.That(PieceLook.Out(new PieceConfig("straight", 0, 0)), Is.Null);
        });
    }

    [Test]
    public void An_occupied_block_is_occupied_and_carries_its_tag() {
        Assert.That(PieceLook.Track(S, LinkState.Live, new PieceConfig("straight", 0, 0) { Block = "A" }) is
            { Occupied: Occupancy.Occupied, Tag: "4472" });
        Assert.That(PieceLook.Track(S, LinkState.Live, new PieceConfig("straight", 0, 0) { Block = "B" }) is
            { Occupied: Occupancy.Clear, Tag: null });
        Assert.That(PieceLook.Track(S, LinkState.Live, new PieceConfig("straight", 0, 0)).Occupied, Is.EqualTo(Occupancy.None));
    }

    [Test]
    public void An_unknown_block_or_a_dead_link_is_not_known() {
        var unknown = S with { Blocks = [new BlockSnapshot("A", [], null)] };
        Assert.That(PieceLook.Track(unknown, LinkState.Live, new PieceConfig("straight", 0, 0) { Block = "A" }).Occupied, Is.EqualTo(Occupancy.NotKnown));
        Assert.That(PieceLook.Track(S, LinkState.Live, new PieceConfig("straight", 0, 0) { Block = "Gone" }).Occupied, Is.EqualTo(Occupancy.NotKnown));
        Assert.That(PieceLook.Track(S, LinkState.Lost, new PieceConfig("straight", 0, 0) { Block = "A" }) is { Occupied: Occupancy.NotKnown, Tag: null });
    }

    [Test]
    public void A_closed_turnout_sets_its_through_leg_and_a_thrown_one_its_diverging_leg() {
        Assert.That(PieceLook.Turnout(S, LinkState.Live, new PieceConfig("turnout-left", 0, 0) { Turnout = "t1" }, false) is
            { Shown: TurnoutShown.Closed, Set: LegKind.Through, Words: "closed" });
        Assert.That(PieceLook.Turnout(S, LinkState.Live, new PieceConfig("turnout-left", 0, 0) { Turnout = "t2" }, false) is
            { Shown: TurnoutShown.Thrown, Set: LegKind.Diverging, Words: "thrown" });
        Assert.That(PieceLook.Turnout(S, LinkState.Live, new PieceConfig("turnout-left", 0, 0) { Turnout = "t1" }, true) is
            { Shown: TurnoutShown.Changing, Set: null, Words: "changing" });
        Assert.That(PieceLook.Turnout(S, LinkState.Lost, new PieceConfig("turnout-left", 0, 0) { Turnout = "t1" }, false) is
            { Shown: TurnoutShown.NotKnown, Set: null, Words: "not known" });
    }

    [Test]
    public void A_missing_turnout_is_not_known() {
        Assert.That(PieceLook.Turnout(S, LinkState.Live, new PieceConfig("turnout-left", 0, 0) { Turnout = "gone" }, false).Shown, Is.EqualTo(TurnoutShown.NotKnown));
        Assert.That(PieceLook.Turnout(S, LinkState.Live, new PieceConfig("turnout-left", 0, 0), false).Shown, Is.EqualTo(TurnoutShown.NotKnown));
        var unknown = S with { Turnouts = [S.Turnouts[0] with { Position = DCCTurnoutState.Unknown }] };
        Assert.That(PieceLook.Turnout(unknown, LinkState.Live, new PieceConfig("turnout-left", 0, 0) { Turnout = "t1" }, false).Shown, Is.EqualTo(TurnoutShown.NotKnown));
    }

    [Test]
    public void An_active_route_marks_the_leg_it_sets() {
        Assert.That(PieceLook.Turnout(S, LinkState.Live, new PieceConfig("turnout-left", 0, 0) { Turnout = "t1" }, false).RouteLeg, Is.EqualTo(LegKind.Through));
        Assert.That(PieceLook.Turnout(S, LinkState.Live, new PieceConfig("turnout-left", 0, 0) { Turnout = "t2" }, false).RouteLeg, Is.EqualTo(LegKind.Diverging));
        var notSet = Railway([], route: RouteState.Inactive);
        Assert.That(PieceLook.Turnout(notSet, LinkState.Live, new PieceConfig("turnout-left", 0, 0) { Turnout = "t1" }, false).RouteLeg, Is.Null);
    }

    [Test]
    public void A_button_is_on_when_every_whenOn_turnout_is_there() {
        PieceConfig Button(params PieceTurnoutAction[] actions) => new("button", 0, 0) { Name = "go", Turnouts = actions };

        Assert.That(PieceLook.Button(S, LinkState.Live, Button(new PieceTurnoutAction("t1") { WhenOn = "closed" }, new("t2") { WhenOn = "thrown" })), Is.EqualTo(ButtonShown.On));
        Assert.That(PieceLook.Button(S, LinkState.Live, Button(new PieceTurnoutAction("t1") { WhenOn = "thrown" })), Is.EqualTo(ButtonShown.Off));
        Assert.That(PieceLook.Button(S, LinkState.Live, Button(new PieceTurnoutAction("t1") { WhenOff = "thrown" })), Is.EqualTo(ButtonShown.Off), "no whenOn: off");
        Assert.That(PieceLook.Button(S, LinkState.Live, Button()), Is.EqualTo(ButtonShown.Off));
        Assert.That(PieceLook.Button(S, LinkState.Live, Button(new PieceTurnoutAction("gone") { WhenOn = "thrown" })), Is.EqualTo(ButtonShown.NotKnown));
        Assert.That(PieceLook.Button(S, LinkState.Lost, Button(new PieceTurnoutAction("t1") { WhenOn = "closed" })), Is.EqualTo(ButtonShown.NotKnown));
    }

    [TestCase(TurnoutShown.Closed, null, true)]
    [TestCase(TurnoutShown.Closed, "normal", true)]
    [TestCase(TurnoutShown.Thrown, "normal", false)]
    [TestCase(TurnoutShown.Thrown, "thrown", true)]
    [TestCase(TurnoutShown.Closed, "thrown", false)]
    [TestCase(TurnoutShown.NotKnown, null, false)]
    public void A_turnout_button_is_lit_by_litWhen(TurnoutShown shown, string? litWhen, bool lit) =>
        Assert.That(PieceLook.Lit(shown, litWhen), Is.EqualTo(lit));

    [Test]
    public void The_whole_layout_panel_is_the_first_tab() {
        var s = Railway([Panel("Zed") with { Order = 1 }, Panel("Whole") with { Order = 9 }, Panel("Alpha")], new DisplayConfig { WholeLayout = "Whole" });

        Assert.That(PanelList.Ordered(s).Select(p => p.Id), Is.EqualTo(new[] { "Whole", "Zed", "Alpha" }));
        Assert.That(PanelList.Find(s, null)!.Id, Is.EqualTo("Whole"), "Run trains opens on it");
    }

    [Test]
    public void Panels_are_ordered_by_order_then_id_and_an_unknown_id_finds_the_first() {
        var s = Railway([Panel("Zed") with { Order = 1 }, Panel("Beta"), Panel("Alpha"), Panel("Yard") with { Order = 2 }]);

        Assert.That(PanelList.Ordered(s).Select(p => p.Id), Is.EqualTo(new[] { "Zed", "Yard", "Alpha", "Beta" }));
        Assert.That(PanelList.Find(s, "Alpha")!.Id, Is.EqualTo("Alpha"));
        Assert.That(PanelList.Find(s, "Gone")!.Id, Is.EqualTo("Zed"));
        Assert.That(PanelList.Find(s, null)!.Id, Is.EqualTo("Zed"));
        Assert.That(PanelList.Find(Railway([]), "Zed"), Is.Null);
        Assert.That(PanelList.Ordered(Railway([])), Is.Empty);
    }

    [Test] // RF1: a metro style still knows a layout's own main-1 is westbound
    public void A_layouts_own_main_1_keeps_its_slot() {
        var s = S with { Config = S.Config with { Lines = [new LineConfig("main-1", "#123456", 6), new LineConfig("club", "#654321", 5)] } };
        Assert.That(PieceLook.Track(s, LinkState.Live, new PieceConfig("straight", 0, 0) { Line = "main-1" }).Stroke, Is.EqualTo("var(--dcc-plan-main-1, #123456)"));
        Assert.That(PieceLook.Track(s, LinkState.Live, new PieceConfig("straight", 0, 0) { Line = "club" }).Stroke, Is.EqualTo("var(--dcc-plan-other, #654321)"));
    }

    [Test]
    public void A_piece_on_a_built_in_line_draws_in_its_colour_when_the_layout_has_own_lines() =>
        Assert.That(PieceLook.Track(S, LinkState.Live, new PieceConfig("straight", 0, 0) { Line = "main-2" }) is { Stroke: "var(--dcc-plan-main-2, #1565C0)", Width: 6 },
            "the layout's own lines are main and yard; main-2 is built in");
}
