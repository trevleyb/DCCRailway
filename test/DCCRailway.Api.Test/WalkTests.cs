using DCCRailway.Common.Types;
using DCCRailway.Service.Config;
using DCCRailway.Service.Topology;
using static DCCRailway.Api.Test.TopologyTests;

namespace DCCRailway.Api.Test;

/// <summary>Walking the track both ways from a piece, following the turnouts as they lie.</summary>
public class WalkTests {
    // Row 1: 0 straight, 1 left turnout t1 (toe west, through east, diverging north-east), 2 straight.
    // Row 0: 3 a corner taking the diverging leg east, 4 straight.
    private static PanelConfig Junction(string? turnout = "t1") => Panel("p",
        S(0, 1), new PieceConfig("turnout-left", 1, 1) { Turnout = turnout }, S(2, 1),
        new PieceConfig("corner", 2, 0) { Rotation = 180 }, S(3, 0));

    // A ring of 12 pieces with no turnouts: straights on each side, 45° corners between them. Piece 0 is the top straight.
    private static PanelConfig Oval() {
        static PieceConfig C(int col, int row, int rotation) => new("corner", col, row) { Rotation = rotation == 0 ? null : rotation };
        return Panel("p", S(2, 0), C(3, 0, 225), C(4, 1, 270), S(4, 2, 90), C(4, 3, 315), C(3, 4, 0), S(2, 4), C(1, 4, 45),
            C(0, 3, 90), S(0, 2, 90), C(0, 1, 135), C(1, 0, 180));
    }

    private static TrackPlace At(int piece) => new("p", piece);

    [Test] // deferred minor of the styling step 2 review: a walk stopped by the cap read as a loop
    public void A_walk_past_its_most_pieces_says_so_not_that_it_came_back() {
        var oval = TrackTopology.Of(Layout(Oval()));
        var leg = TrackLegs.Legs(Oval().Pieces[0])[0].Direction;

        Assert.Multiple(() => {
            Assert.That(oval.Walk(new TrackEnd(At(0), leg), _ => null, most: 3).End, Is.EqualTo(WalkEnd.TooFar));
            Assert.That(oval.Walk(new TrackEnd(At(0), leg), _ => null).End, Is.EqualTo(WalkEnd.Loop), "the whole ring is still a loop");
        });
    }

    private static WalkedPath Into(IReadOnlyList<WalkedPath> ways, int piece) => ways.Single(w => w.Steps.Count > 0 && w.Steps[0].Place.Piece == piece);

    [Test]
    public void The_oval_is_closed() => Assert.That(TrackTopology.Of(Layout(Oval())).LooseEnds, Is.Empty);

    [Test]
    public void A_loop_of_plain_track_comes_back() =>
        Assert.That(TrackTopology.Of(Layout(Oval())).BothWays(At(0), _ => null).Select(p => p.End), Is.EqualTo(new[] { WalkEnd.Loop, WalkEnd.Loop }));

    [Test]
    public void Plain_track_runs_to_a_loose_end_both_ways() {
        var ways = TrackTopology.Of(Layout(Panel("p", S(0, 0), S(1, 0), S(2, 0)))).BothWays(At(1), _ => null);
        Assert.That(ways.Select(w => (w.End, w.Steps.Count)), Is.EqualTo(new[] { (WalkEnd.LooseEnd, 1), (WalkEnd.LooseEnd, 1) }));
    }

    [Test]
    public void From_the_toe_it_follows_the_set_leg() {
        var t = TrackTopology.Of(Layout(Junction()));
        Assert.Multiple(() => {
            Assert.That(Into(t.BothWays(At(0), _ => DCCTurnoutState.Closed), 1).Steps.Select(s => s.Place.Piece), Is.EqualTo(new[] { 1, 2 }));
            Assert.That(Into(t.BothWays(At(0), _ => DCCTurnoutState.Thrown), 1).Steps.Select(s => s.Place.Piece), Is.EqualTo(new[] { 1, 3, 4 }));
        });
    }

    [Test]
    public void Trailing_into_a_turnout_set_against_stops_there() {
        var way = Into(TrackTopology.Of(Layout(Junction())).BothWays(At(4), _ => DCCTurnoutState.Closed), 3);
        Assert.That((way.End, way.Turnout), Is.EqualTo((WalkEnd.SetAgainst, "t1")));
    }

    [Test]
    public void Trailing_into_a_turnout_set_for_it_runs_on_out_of_the_toe() {
        var way = Into(TrackTopology.Of(Layout(Junction())).BothWays(At(4), _ => DCCTurnoutState.Thrown), 3);
        Assert.That((way.End, way.Steps.Select(s => s.Place.Piece)), Is.EqualTo((WalkEnd.LooseEnd, new[] { 3, 1, 0 })));
    }

    [Test]
    public void A_turnout_not_known_stops_the_walk() {
        var way = Into(TrackTopology.Of(Layout(Junction())).BothWays(At(0), _ => null), 1);
        Assert.That((way.End, way.Turnout), Is.EqualTo((WalkEnd.NotKnown, "t1")));
    }

    [Test]
    public void A_turnout_with_no_id_is_not_known() {
        var way = Into(TrackTopology.Of(Layout(Junction(turnout: null))).BothWays(At(0), _ => DCCTurnoutState.Closed), 1);
        Assert.That((way.End, way.Turnout), Is.EqualTo((WalkEnd.NotKnown, (string?)null)));
    }

    [Test]
    public void A_buffer_stop_ends_the_walk() =>
        Assert.That(TrackTopology.Of(Layout(Panel("p", S(0, 0), S(1, 0) with { Type = "end-t" }))).BothWays(At(0), _ => null).Select(w => w.End),
            Does.Contain(WalkEnd.Buffer));

    [Test]
    public void Steps_say_how_each_piece_is_entered_and_left() {
        var way = Into(TrackTopology.Of(Layout(Junction())).BothWays(At(0), _ => DCCTurnoutState.Closed), 1);
        Assert.That(way.Steps.Select(s => (s.From, s.To)), Is.EqualTo(new (int?, int?)[] { (6, 2), (6, 2) }));
    }

    [Test]
    public void A_turnout_piece_has_no_walk() => Assert.That(TrackTopology.Of(Layout(Junction())).BothWays(At(1), _ => DCCTurnoutState.Closed), Is.Empty);

    private static Func<string, DCCTurnoutState?> Set(params (string Id, DCCTurnoutState State)[] states) =>
        id => states.Where(s => s.Id == id).Select(s => (DCCTurnoutState?)s.State).FirstOrDefault();

    // 0 straight, 1 three-way (t1, t2) toe west, then straights on its three legs: 2 east (through), 3 north-east, 4 south-east.
    private static PanelConfig ThreeWay() => Panel("p",
        S(0, 1), new PieceConfig("three-way", 1, 1) { Turnout = "t1", Turnout2 = "t2" }, S(2, 1), S(2, 0, 135), S(2, 2, 45));

    [Test]
    public void A_three_way_with_both_thrown_is_set_against() {
        var t = TrackTopology.Of(Layout(ThreeWay()));
        var way = t.Walk(new TrackEnd(At(0), 2), Set(("t1", DCCTurnoutState.Thrown), ("t2", DCCTurnoutState.Thrown)));
        Assert.Multiple(() => {
            Assert.That((way.End, way.Turnout), Is.EqualTo((WalkEnd.SetAgainst, "t1")));
            Assert.That(t.Walk(new TrackEnd(At(0), 2), Set(("t1", DCCTurnoutState.Closed), ("t2", DCCTurnoutState.Thrown))).Steps.Select(s => s.Place.Piece),
                Is.EqualTo(new[] { 1, 4 }), "second thrown: right");
            Assert.That(t.Walk(new TrackEnd(At(0), 2), Set(("t1", DCCTurnoutState.Thrown), ("t2", DCCTurnoutState.Closed))).Steps.Select(s => s.Place.Piece),
                Is.EqualTo(new[] { 1, 3 }), "first thrown: left");
            Assert.That(t.Walk(new TrackEnd(At(0), 2), Set(("t1", DCCTurnoutState.Closed))).End, Is.EqualTo(WalkEnd.NotKnown), "t2 not known");
        });
    }

    [Test]
    public void A_walk_into_a_three_ways_right_leg_with_both_closed_names_the_second_turnout() {
        var t = TrackTopology.Of(Layout(ThreeWay()));
        var way = t.Walk(new TrackEnd(At(4), 7), Set(("t1", DCCTurnoutState.Closed), ("t2", DCCTurnoutState.Closed)));
        Assert.That((way.End, way.Turnout), Is.EqualTo((WalkEnd.SetAgainst, "t2")), "t2 is the one set against the right leg");
    }

    [Test]
    public void A_walk_into_an_end_piece_stops_at_the_buffer() {
        var way = TrackTopology.Of(Layout(Panel("p", S(0, 0), new PieceConfig("end-t", 1, 0)))).Walk(new TrackEnd(At(0), 2), _ => null);
        Assert.That((way.End, way.Steps.Select(s => (s.Place.Piece, s.From, s.To))), Is.EqualTo((WalkEnd.Buffer, new[] { (1, (int?)6, (int?)null) })));
    }

    [Test]
    public void A_wye_set_thrown_leaves_by_its_right_leg() {
        // 0 straight, 1 wye toe west: closed takes the north-east leg (to 2), thrown the south-east leg (to 3).
        var t = TrackTopology.Of(Layout(Panel("p", S(0, 1), new PieceConfig("wye", 1, 1) { Turnout = "w" }, S(2, 0, 135), S(2, 2, 45))));
        Assert.Multiple(() => {
            Assert.That(t.Walk(new TrackEnd(At(0), 2), Set(("w", DCCTurnoutState.Thrown))).Steps.Select(s => s.Place.Piece), Is.EqualTo(new[] { 1, 3 }));
            Assert.That(t.Walk(new TrackEnd(At(0), 2), Set(("w", DCCTurnoutState.Closed))).Steps.Select(s => s.Place.Piece), Is.EqualTo(new[] { 1, 2 }));
        });
    }
}
