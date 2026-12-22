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
            Assert.That(Into(t.BothWays(At(0), _ => LegKind.Through), 1).Steps.Select(s => s.Place.Piece), Is.EqualTo(new[] { 1, 2 }));
            Assert.That(Into(t.BothWays(At(0), _ => LegKind.Diverging), 1).Steps.Select(s => s.Place.Piece), Is.EqualTo(new[] { 1, 3, 4 }));
        });
    }

    [Test]
    public void Trailing_into_a_turnout_set_against_stops_there() {
        var way = Into(TrackTopology.Of(Layout(Junction())).BothWays(At(4), _ => LegKind.Through), 3);
        Assert.That((way.End, way.Turnout), Is.EqualTo((WalkEnd.SetAgainst, "t1")));
    }

    [Test]
    public void Trailing_into_a_turnout_set_for_it_runs_on_out_of_the_toe() {
        var way = Into(TrackTopology.Of(Layout(Junction())).BothWays(At(4), _ => LegKind.Diverging), 3);
        Assert.That((way.End, way.Steps.Select(s => s.Place.Piece)), Is.EqualTo((WalkEnd.LooseEnd, new[] { 3, 1, 0 })));
    }

    [Test]
    public void A_turnout_not_known_stops_the_walk() {
        var way = Into(TrackTopology.Of(Layout(Junction())).BothWays(At(0), _ => null), 1);
        Assert.That((way.End, way.Turnout), Is.EqualTo((WalkEnd.NotKnown, "t1")));
    }

    [Test]
    public void A_turnout_with_no_id_is_not_known() {
        var way = Into(TrackTopology.Of(Layout(Junction(turnout: null))).BothWays(At(0), _ => LegKind.Through), 1);
        Assert.That((way.End, way.Turnout), Is.EqualTo((WalkEnd.NotKnown, (string?)null)));
    }

    [Test]
    public void A_buffer_stop_ends_the_walk() =>
        Assert.That(TrackTopology.Of(Layout(Panel("p", S(0, 0), S(1, 0) with { Style = "terminator" }))).BothWays(At(0), _ => null).Select(w => w.End),
            Does.Contain(WalkEnd.Buffer));

    [Test]
    public void Steps_say_how_each_piece_is_entered_and_left() {
        var way = Into(TrackTopology.Of(Layout(Junction())).BothWays(At(0), _ => LegKind.Through), 1);
        Assert.That(way.Steps.Select(s => (s.From, s.To)), Is.EqualTo(new (int?, int?)[] { (6, 2), (6, 2) }));
    }

    [Test]
    public void A_turnout_piece_has_no_walk() => Assert.That(TrackTopology.Of(Layout(Junction())).BothWays(At(1), _ => LegKind.Through), Is.Empty);
}
