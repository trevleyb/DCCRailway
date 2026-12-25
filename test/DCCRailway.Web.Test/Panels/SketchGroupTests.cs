using DCCRailway.Service.Config;
using DCCRailway.Web.Panels;

namespace DCCRailway.Web.Test.Panels;

/// <summary>Several pieces at once (2026-12-26): picked with Shift or a box, moved, turned or removed together; and which piece a
/// press picks when pieces share a cell.</summary>
[TestFixture]
public class SketchGroupTests {
    private static PanelConfig Line() => new("p", 8, 4, [
        new PieceConfig("straight", 1, 1), new PieceConfig("straight", 2, 1), new PieceConfig("straight", 3, 1), new PieceConfig("text", 5, 2) { Width = 2, Text = "Yard" }
    ]);

    [Test]
    public void Pieces_move_together() {
        var moved = Sketch.MoveMany(Line(), [0, 1], 1, 2);

        Assert.That(moved!.Pieces.Select(p => (p.Col, p.Row)), Is.EqualTo(new[] { (2, 3), (3, 3), (3, 1), (5, 2) }));
    }

    [Test]
    public void A_move_along_the_line_onto_a_moving_piece_is_allowed() {
        var moved = Sketch.MoveMany(Line(), [0, 1, 2], 1, 0);

        Assert.That(moved!.Pieces.Take(3).Select(p => p.Col), Is.EqualTo(new[] { 2, 3, 4 }));
    }

    [Test]
    public void A_move_onto_track_that_stays_is_refused() {
        Assert.That(Sketch.MoveMany(Line(), [0], 1, 0), Is.Null);
    }

    [Test]
    public void A_move_off_the_grid_is_refused() {
        Assert.Multiple(() => {
            Assert.That(Sketch.MoveMany(Line(), [0, 1], -2, 0), Is.Null, "off the left");
            Assert.That(Sketch.MoveMany(Line(), [3], 2, 0), Is.Null, "two wide: its right half off the edge");
        });
    }

    [Test]
    public void A_box_picks_every_piece_it_touches() {
        Assert.Multiple(() => {
            Assert.That(Sketch.Within(Line(), (2, 0), (3, 1)), Is.EqualTo(new[] { 1, 2 }));
            Assert.That(Sketch.Within(Line(), (6, 2), (6, 3)), Is.EqualTo(new[] { 3 }), "a wide piece by its right half");
            Assert.That(Sketch.Within(Line(), (3, 3), (0, 0)), Is.EqualTo(new[] { 0, 1, 2 }), "drawn up and to the left");
            Assert.That(Sketch.Within(Line(), (0, 3), (7, 3)), Is.Empty);
        });
    }

    [Test]
    public void Pieces_are_removed_together() {
        var left = Sketch.RemoveMany(Line(), [0, 2]);

        Assert.That(left.Pieces.Select(p => (p.Col, p.Row)), Is.EqualTo(new[] { (2, 1), (5, 2) }));
    }

    [Test]
    public void Each_piece_turns_where_it_is() {
        var turned = Sketch.RotateEach(Line(), [0, 1], 1);

        Assert.That(turned.Pieces.Select(p => p.Rotation), Is.EqualTo(new int?[] { 45, 45, null, null }));
    }

    [Test]
    public void A_change_goes_to_every_piece_picked() {
        var changed = Sketch.ChangeEach(Line(), [0, 2], p => p with { Line = "main" });

        Assert.That(changed.Pieces.Select(p => p.Line), Is.EqualTo(new[] { "main", null, "main", null }));
    }

    [Test]
    public void A_press_picks_the_track_before_a_label_over_it() {
        var p = new PanelConfig("p", 4, 2, [new PieceConfig("straight", 1, 0), new PieceConfig("text", 0, 0) { Width = 3, Text = "Main" }]);

        Assert.Multiple(() => {
            Assert.That(Sketch.StackAt(p, 1, 0), Is.EqualTo(new[] { 0, 1 }), "the track first, then the words drawn over it");
            Assert.That(Sketch.StackAt(p, 0, 0), Is.EqualTo(new[] { 1 }));
            Assert.That(Sketch.StackAt(p, 3, 1), Is.Empty);
        });
    }

    [Test]
    public void Controls_come_before_track_and_scenery_last() {
        var p = new PanelConfig("p", 2, 2, [
            new PieceConfig("building", 0, 0) { Width = 2, Height = 2 }, new PieceConfig("straight", 0, 0), new PieceConfig("signal", 0, 0)
        ]);

        Assert.That(Sketch.StackAt(p, 0, 0), Is.EqualTo(new[] { 2, 1, 0 }));
    }
}
