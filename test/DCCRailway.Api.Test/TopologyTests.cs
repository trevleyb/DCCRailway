using DCCRailway.Service.Config;
using DCCRailway.Service.Topology;

namespace DCCRailway.Api.Test;

/// <summary>How the track joins, worked out from the panels and the links between them.</summary>
public class TopologyTests {
    internal static RailwayConfig Layout(params PanelConfig[] panels) => new() { Panels = panels };
    internal static PanelConfig Panel(string id, params PieceConfig[] pieces) => new(id, 20, 20, pieces);
    internal static PieceConfig S(int col, int row, int rotation = 0) => new("straight", col, row) { Rotation = rotation == 0 ? null : rotation };
    internal static TrackEnd End(string panel, int piece, int direction) => new(new TrackPlace(panel, piece), direction);

    [Test]
    public void Two_straights_side_by_side_join() {
        var t = TrackTopology.Of(Layout(Panel("p", S(0, 0), S(1, 0))));

        Assert.Multiple(() => {
            Assert.That(t.JoinedTo(End("p", 0, 2)), Is.EqualTo(End("p", 1, 6)));
            Assert.That(t.JoinedTo(End("p", 1, 6)), Is.EqualTo(End("p", 0, 2)));
            Assert.That(t.LooseEnds, Is.EqualTo(new[] { End("p", 0, 6), End("p", 1, 2) }));
            Assert.That(t.Problems, Is.Empty);
        });
    }

    [Test]
    public void Track_against_a_turntable_is_not_loose() {
        // a 3×3 turntable at (0,0)–(2,2); a straight at (3,1) runs west into it, one at (5,5) faces nothing
        var t = TrackTopology.Of(Layout(Panel("p", new PieceConfig("turntable", 0, 0) { Width = 3, Height = 3, Turntable = "tt" }, S(3, 1), S(5, 5))));

        Assert.Multiple(() => {
            Assert.That(t.TurntableEnds, Is.EqualTo(new[] { End("p", 1, 6) }));
            Assert.That(t.LooseEnds, Is.EquivalentTo(new[] { End("p", 1, 2), End("p", 2, 6), End("p", 2, 2) }));
            Assert.That(t.Pieces().Select(x => x.Piece.Type), Has.None.EqualTo("turntable"), "the turntable itself is not track");
        });
    }

    [Test]
    public void A_diagonal_joins_through_the_corner() {
        // a straight at 45° runs north-east to south-west (3 and 7): (1,1) north-west leg meets (0,0) south-east
        var t = TrackTopology.Of(Layout(Panel("p", S(0, 0, 45), S(1, 1, 45))));

        Assert.That(t.JoinedTo(End("p", 1, 7)), Is.EqualTo(End("p", 0, 3)));
    }

    [Test]
    public void Legs_that_do_not_face_each_other_do_not_join() {
        var t = TrackTopology.Of(Layout(Panel("p", S(0, 0), S(1, 0, 90)))); // the second runs north to south

        Assert.Multiple(() => {
            Assert.That(t.JoinedTo(End("p", 0, 2)), Is.Null);
            Assert.That(t.LooseEnds, Has.Count.EqualTo(4));
        });
    }

    [Test]
    public void An_end_piece_joins_its_neighbour_and_is_a_buffer() {
        var t = TrackTopology.Of(Layout(Panel("p", S(0, 0), new PieceConfig("end-t", 1, 0))));

        Assert.Multiple(() => {
            Assert.That(t.Buffers, Is.EqualTo(new[] { End("p", 1, 6) }));
            Assert.That(t.JoinedTo(End("p", 1, 6)), Is.EqualTo(End("p", 0, 2)));
            Assert.That(t.LooseEnds, Is.EqualTo(new[] { End("p", 0, 6) }));
        });
    }

    [Test]
    public void An_end_dot_is_a_buffer_too() =>
        Assert.That(TrackTopology.Of(Layout(Panel("p", new PieceConfig("end-dot", 0, 0) { Rotation = 180 }))).Buffers, Is.EqualTo(new[] { End("p", 0, 2) }));

    private static PieceConfig Link(int col, int row, string panel, int rotation = 0) =>
        new("link", col, row) { Panel = panel, Rotation = rotation == 0 ? null : rotation };

    private static TrackEnd Away(string panel, int piece) => End(panel, piece, TrackLegs.Away);

    [Test]
    public void Links_join_their_panels_track_through_their_far_ends() {
        // a: straight then a link east to b; b: a link (turned to face west) then a straight.
        var t = TrackTopology.Of(Layout(
            Panel("a", S(0, 0), Link(1, 0, "b")),
            Panel("b", Link(0, 3, "a", 180), S(1, 3))));

        Assert.Multiple(() => {
            Assert.That(t.JoinedTo(End("a", 0, 2)), Is.EqualTo(End("a", 1, 6)));
            Assert.That(t.JoinedTo(Away("a", 1)), Is.EqualTo(Away("b", 0)));
            Assert.That(t.JoinedTo(Away("b", 0)), Is.EqualTo(Away("a", 1)));
            Assert.That(t.JoinedTo(End("b", 0, 2)), Is.EqualTo(End("b", 1, 6)));
            Assert.That(t.LooseEnds, Is.EqualTo(new[] { End("a", 0, 6), End("b", 1, 2) }));
            Assert.That(t.Problems, Is.Empty);
        });
    }

    [Test]
    public void Links_pair_in_order_of_row_then_column() {
        var t = TrackTopology.Of(Layout(
            Panel("a", Link(1, 0, "b"), Link(1, 2, "b")),
            Panel("b", Link(0, 5, "a", 180), Link(0, 1, "a", 180))));

        Assert.Multiple(() => {
            Assert.That(t.JoinedTo(Away("a", 0)), Is.EqualTo(Away("b", 1)), "a's first (row 0) with b's first (row 1)");
            Assert.That(t.JoinedTo(Away("a", 1)), Is.EqualTo(Away("b", 0)));
        });
    }

    [Test]
    public void A_link_with_no_way_back_is_a_loose_end_and_a_problem() {
        var none = TrackTopology.Of(Layout(
            Panel("a", S(0, 0), Link(1, 0, "b")),
            Panel("b", S(1, 3)),
            Panel("c", S(0, 0), Link(1, 0, "gone"))));
        var two = TrackTopology.Of(Layout(
            Panel("a", Link(1, 0, "b"), Link(1, 2, "b")),
            Panel("b", Link(0, 1, "a", 180))));

        Assert.Multiple(() => {
            Assert.That(none.JoinedTo(Away("a", 1)), Is.Null);
            Assert.That(none.LooseEnds, Does.Contain(Away("a", 1)).And.Contain(Away("c", 1)));
            Assert.That(none.Problems, Has.Some.EqualTo("panels 'a' and 'b' have 1 and 0 links to each other"));
            Assert.That(two.JoinedTo(Away("b", 0)), Is.Null);
            Assert.That(two.LooseEnds, Does.Contain(Away("a", 0)).And.Contain(Away("a", 1)).And.Contain(Away("b", 0)));
            Assert.That(two.Problems, Is.EqualTo(new[] { "panels 'a' and 'b' have 2 and 1 links to each other" }));
        });
    }

    [Test]
    public void A_crossing_joins_its_two_lines_and_not_across() {
        // A crossing at (1,1): west–east straights at (0,1) and (2,1); a diagonal (SW–NE) through (0,2) and (2,0).
        var t = TrackTopology.Of(Layout(Panel("p",
            new PieceConfig("crossing", 1, 1), S(0, 1), S(2, 1), new PieceConfig("diagonal", 0, 2), new PieceConfig("diagonal", 2, 0))));

        Assert.Multiple(() => {
            Assert.That(t.JoinedTo(End("p", 0, 6)), Is.EqualTo(End("p", 1, 2)));
            Assert.That(t.JoinedTo(End("p", 0, 2)), Is.EqualTo(End("p", 2, 6)));
            Assert.That(t.JoinedTo(End("p", 0, 5)), Is.EqualTo(End("p", 3, 1)));
            Assert.That(t.JoinedTo(End("p", 0, 1)), Is.EqualTo(End("p", 4, 5)));
            var walk = t.Walk(new TrackEnd(new TrackPlace("p", 1), 2), _ => null);
            Assert.That(walk.Steps.Select(s => s.Place.Piece), Is.EqualTo(new[] { 0, 2 }), "west to east runs straight over");
        });
    }

    [Test]
    public void Two_pieces_in_one_cell_join_the_first_and_say_so() {
        var t = TrackTopology.Of(Layout(Panel("p", S(0, 0), S(1, 0), S(1, 0))));

        Assert.Multiple(() => {
            Assert.That(t.JoinedTo(End("p", 0, 2)), Is.EqualTo(End("p", 1, 6)));
            Assert.That(t.JoinedTo(End("p", 2, 6)), Is.Null);
            Assert.That(t.Problems, Is.EqualTo(new[] { "panel 'p': two track pieces meet at 1,0; the first is used" }));
        });
    }

    [Test]
    public void Nothing_but_scenery_has_no_ends() {
        var t = TrackTopology.Of(Layout(Panel("p", new PieceConfig("label", 0, 0) { Text = "x" })));

        Assert.That((t.LooseEnds.Count, t.Buffers.Count, t.Problems.Count), Is.EqualTo((0, 0, 0)));
    }
}
