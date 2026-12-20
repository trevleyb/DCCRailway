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
    public void A_terminator_is_a_buffer() {
        var t = TrackTopology.Of(Layout(Panel("p", S(0, 0), new PieceConfig("straight", 1, 0) { Style = "terminator" })));

        Assert.Multiple(() => {
            Assert.That(t.Buffers, Is.EqualTo(new[] { End("p", 1, 2) }));
            Assert.That(t.JoinedTo(End("p", 1, 6)), Is.EqualTo(End("p", 0, 2)));
            Assert.That(t.LooseEnds, Is.EqualTo(new[] { End("p", 0, 6) }));
        });
    }

    [Test]
    public void An_arrow_is_a_loose_end_not_a_buffer() {
        var t = TrackTopology.Of(Layout(Panel("p", new PieceConfig("straight", 0, 0) { Style = "arrow" })));

        Assert.Multiple(() => {
            Assert.That(t.Buffers, Is.Empty);
            Assert.That(t.LooseEnds, Has.Count.EqualTo(2));
        });
    }

    [Test]
    public void Linked_panels_join_at_their_links() {
        var t = TrackTopology.Of(Layout(
            Panel("a", S(0, 0), new PieceConfig("link", 1, 0) { Panel = "b" }),
            Panel("b", new PieceConfig("link", 0, 3) { Panel = "a" }, S(1, 3))));

        Assert.Multiple(() => {
            Assert.That(t.JoinedTo(End("a", 0, 2)), Is.EqualTo(End("b", 1, 6)));
            Assert.That(t.JoinedTo(End("b", 1, 6)), Is.EqualTo(End("a", 0, 2)));
            Assert.That(t.LooseEnds, Is.EqualTo(new[] { End("a", 0, 6), End("b", 1, 2) }));
        });
    }

    [Test]
    public void Links_pair_in_order_of_row_then_column() {
        var t = TrackTopology.Of(Layout(
            Panel("a", S(0, 0), new PieceConfig("link", 1, 0) { Panel = "b" }, S(0, 2), new PieceConfig("link", 1, 2) { Panel = "b" }),
            Panel("b", new PieceConfig("link", 0, 5) { Panel = "a" }, S(1, 5), new PieceConfig("link", 0, 1) { Panel = "a" }, S(1, 1))));

        Assert.Multiple(() => {
            Assert.That(t.JoinedTo(End("a", 0, 2)), Is.EqualTo(End("b", 3, 6)), "a's first (row 0) with b's first (row 1)");
            Assert.That(t.JoinedTo(End("a", 2, 2)), Is.EqualTo(End("b", 1, 6)));
        });
    }

    [Test]
    public void A_link_with_no_link_back_joins_nothing() {
        var t = TrackTopology.Of(Layout(
            Panel("a", S(0, 0), new PieceConfig("link", 1, 0) { Panel = "b" }),
            Panel("b", S(1, 3)),
            Panel("c", S(0, 0), new PieceConfig("link", 1, 0) { Panel = "gone" })));

        Assert.Multiple(() => {
            Assert.That(t.JoinedTo(End("a", 0, 2)), Is.Null);
            Assert.That(t.LooseEnds, Does.Contain(End("a", 0, 2)));
            Assert.That(t.Problems, Has.Some.EqualTo("panels 'a' and 'b' have 1 and 0 links to each other"));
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
