using DCCRailway.Service.Config;
using DCCRailway.Web.Panels;

namespace DCCRailway.Web.Test.Panels;

/// <summary>Each editing action takes a panel and gives a new one.</summary>
[TestFixture]
public class SketchTests {
    private static PanelConfig Empty() => new("p", 8, 4, []);

    private static PieceConfig? At(PanelConfig p, int col, int row) =>
        p.Pieces.SingleOrDefault(x => x.Col == col && x.Row == row && PanelGeometry.IsTrack(x));

    private static int[] LegsAt(PanelConfig p, int col, int row) => [.. TrackShapes.LegsOf(At(p, col, row)!).Order()];

    private static (int, int)[] Row(int row, int from, int to) => [.. Enumerable.Range(from, to - from + 1).Select(c => (c, row))];

    [Test]
    public void A_stroke_west_to_east_draws_straights() {
        var p = Sketch.Stroke(Empty(), Row(1, 0, 3), "main");

        Assert.Multiple(() => {
            Assert.That(p.Pieces, Has.Count.EqualTo(4));
            for (var c = 0; c <= 3; c++) Assert.That(LegsAt(p, c, 1), Is.EqualTo(new[] { 2, 6 }), $"cell {c}");
        });
    }

    [Test]
    public void A_stroke_that_bends_45_draws_a_corner() {
        var p = Sketch.Stroke(Empty(), [(0, 1), (1, 1), (2, 0), (3, 0)], null);

        Assert.Multiple(() => {
            Assert.That(At(p, 1, 1)!.Type, Is.EqualTo("corner"));
            Assert.That(LegsAt(p, 1, 1), Is.EqualTo(new[] { 1, 6 }));
            Assert.That(LegsAt(p, 2, 0), Is.EqualTo(new[] { 2, 5 }));
            Assert.That(LegsAt(p, 3, 0), Is.EqualTo(new[] { 2, 6 }));
        });
    }

    [Test]
    public void A_sharp_turn_ends_the_stroke() {
        var p = Sketch.Stroke(Empty(), [(0, 1), (1, 1), (1, 0)], null);

        Assert.Multiple(() => {
            Assert.That(LegsAt(p, 0, 1), Is.EqualTo(new[] { 2, 6 }));
            Assert.That(At(p, 1, 1), Is.Null);
            Assert.That(At(p, 1, 0), Is.Null);
        });
    }

    [Test]
    public void A_step_that_is_not_to_a_neighbour_ends_the_stroke() {
        var p = Sketch.Stroke(Empty(), [(0, 1), (1, 1), (3, 1)], null);

        Assert.Multiple(() => {
            Assert.That(At(p, 0, 1), Is.Not.Null);
            Assert.That(At(p, 1, 1), Is.Not.Null);
            Assert.That(At(p, 3, 1), Is.Null);
        });
    }

    [Test]
    public void A_stroke_that_leaves_a_straight_makes_a_turnout() {
        var line = Sketch.PaintBlock(Sketch.Stroke(Empty(), Row(1, 0, 4), "main"), Row(1, 0, 4), "A");

        var p = Sketch.Stroke(line, [(2, 1), (3, 0)], "yard");

        var turnout = At(p, 2, 1)!;
        Assert.Multiple(() => {
            Assert.That(turnout.Type, Is.EqualTo("turnout-left"));
            Assert.That(LegsAt(p, 2, 1), Is.EqualTo(new[] { 1, 2, 6 }));
            Assert.That((turnout.Line, turnout.Block), Is.EqualTo(("main", "A")), "the piece keeps its own fields");
            Assert.That(At(p, 3, 0)!.Line, Is.EqualTo("yard"));
        });
    }

    [Test]
    public void Crossing_track_it_cannot_join_leaves_it_alone() {
        var line = Sketch.Stroke(Empty(), Row(1, 0, 4), "main");

        var p = Sketch.Stroke(line, [(2, 0), (2, 1), (2, 2)], null);

        Assert.Multiple(() => {
            Assert.That(LegsAt(p, 2, 1), Is.EqualTo(new[] { 2, 6 }));
            Assert.That(At(p, 2, 2), Is.Null, "the stroke ended at the track it could not join");
        });
    }

    [Test]
    public void A_stroke_takes_the_line_given() =>
        Assert.That(Sketch.Stroke(Empty(), Row(0, 0, 2), "yard").Pieces.Select(x => x.Line), Is.All.EqualTo("yard"));

    [Test]
    public void Erase_removes_every_piece_whose_box_holds_a_cell() {
        var p = Sketch.Stroke(Empty(), Row(1, 0, 3), null);
        p = Sketch.Place(p, new PieceConfig("text", 4, 0) { Width = 2, Text = "x" });

        var erased = Sketch.Erase(p, [(1, 1), (5, 0)]);

        Assert.Multiple(() => {
            Assert.That(At(erased, 1, 1), Is.Null);
            Assert.That(erased.Pieces.Any(x => x.Type == "text"), Is.False, "the text's box holds 5,0");
            Assert.That(erased.Pieces, Has.Count.EqualTo(3));
        });
    }

    [Test]
    public void Paint_block_and_line_set_and_clear_track_only() {
        var p = Sketch.Place(Sketch.Stroke(Empty(), Row(1, 0, 1), null), new PieceConfig("label", 0, 1) { Text = "1" });

        var painted = Sketch.PaintLine(Sketch.PaintBlock(p, [(0, 1)], "A"), [(0, 1)], "main");
        var cleared = Sketch.PaintBlock(painted, [(0, 1)], null);

        Assert.Multiple(() => {
            Assert.That((At(painted, 0, 1)!.Block, At(painted, 0, 1)!.Line), Is.EqualTo(("A", "main")));
            Assert.That(painted.Pieces.Single(x => x.Type == "label").Block, Is.Null);
            Assert.That(At(painted, 1, 1)!.Block, Is.Null);
            Assert.That(At(cleared, 0, 1)!.Block, Is.Null);
        });
    }

    [Test]
    public void Rotate_adds_45_and_wraps() {
        var p = Sketch.Place(Empty(), new PieceConfig("signal", 0, 0) { Rotation = 315 });

        Assert.That(Sketch.Rotate(p, 0, 1).Pieces[0].Rotation, Is.Null, "0 is stored as no rotation");
        Assert.That(Sketch.Rotate(p, 0, -1).Pieces[0].Rotation, Is.EqualTo(270));
    }

    [Test]
    public void Assign_sets_the_turnout_signal_route_or_block() {
        var p = Sketch.Place(Empty(), new PieceConfig("turnout-left", 0, 0));

        Assert.Multiple(() => {
            Assert.That(Sketch.Assign(p, 0, "turnouts", "t1").Pieces[0].Turnout, Is.EqualTo("t1"));
            Assert.That(Sketch.Assign(p, 0, "blocks", "A").Pieces[0].Block, Is.EqualTo("A"));
            Assert.That(Sketch.Assign(p, 0, "signals", "s").Pieces[0].Signal, Is.EqualTo("s"));
            Assert.That(Sketch.Assign(p, 0, "routes", "r").Pieces[0].Route, Is.EqualTo("r"));
        });
    }

    [Test]
    public void Place_puts_track_in_place_of_track_and_scenery_on_top() {
        var p = Sketch.Stroke(Empty(), Row(1, 0, 2), null);

        var withTurnout = Sketch.Place(p, new PieceConfig("turnout-left", 1, 1));
        var withText = Sketch.Place(p, new PieceConfig("text", 1, 1) { Text = "x" });

        Assert.Multiple(() => {
            Assert.That(withTurnout.Pieces.Count(x => x.Col == 1 && x.Row == 1), Is.EqualTo(1));
            Assert.That(At(withTurnout, 1, 1)!.Type, Is.EqualTo("turnout-left"));
            Assert.That(withText.Pieces.Count(x => x.Col == 1 && x.Row == 1), Is.EqualTo(2));
        });
    }

    [Test]
    public void Replace_remove_and_resize() {
        var p = Sketch.Stroke(Empty(), Row(1, 0, 1), null);

        Assert.Multiple(() => {
            Assert.That(Sketch.Replace(p, 0, p.Pieces[0] with { Hidden = true }).Pieces[0].Hidden, Is.True);
            Assert.That(Sketch.Remove(p, 0).Pieces, Has.Count.EqualTo(1));
            Assert.That(Sketch.Resize(p, 3, 2) is { Cols: 3, Rows: 2 });
            Assert.That(Sketch.Resize(p, 3, 2).Pieces, Is.EqualTo(p.Pieces));
        });
    }

    [Test]
    public void A_stroke_over_a_styled_straight_keeps_its_style() {
        var p = new PanelConfig("p", 6, 3, [
            new PieceConfig("straight", 1, 1) { Style = "platform", Opacity = 0.5, Line = "main" },
            new PieceConfig("straight", 2, 1) { Style = "arrow", Line = "main" }
        ]);

        var passed = Sketch.Stroke(p, [(0, 1), (1, 1), (2, 1)], null); // along both: their legs do not change
        var branched = Sketch.Stroke(p, [(1, 1), (2, 0)], null);       // a spur off the platform makes it a turnout

        Assert.Multiple(() => {
            Assert.That(passed.Pieces[0], Is.EqualTo(p.Pieces[0]), "unchanged legs: the piece as it was");
            Assert.That(passed.Pieces[1], Is.EqualTo(p.Pieces[1]));
            Assert.That(branched.Pieces[0] is { Type: "turnout-left", Opacity: 0.5, Style: null }, "a turnout keeps the opacity; a style is a straight's");
        });
    }

    [Test]
    public void Nothing_is_changed_in_place() {
        var p = Sketch.Stroke(Empty(), Row(1, 0, 3), null);
        var before = p.Pieces.ToList();

        _ = Sketch.Erase(p, [(1, 1)]);
        _ = Sketch.PaintBlock(p, [(1, 1)], "A");
        _ = Sketch.Stroke(p, [(1, 1), (2, 0)], null);

        Assert.That(p.Pieces, Is.EqualTo(before));
    }
}
