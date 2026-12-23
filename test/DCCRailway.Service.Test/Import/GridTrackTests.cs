using DCCRailway.Service.Config;
using DCCRailway.Service.Import;
using DCCRailway.Service.Topology;

namespace DCCRailway.Service.Test.Import;

/// <summary><see cref="GridTrack"/>: track runs laid on squares, and the piece each square's legs choose.</summary>
[TestFixture]
public class GridTrackTests {
    private static readonly TrackLook Plain = new(null, null, false);

    private static PieceConfig At(GridResult r, int col, int row) => r.Pieces.Single(p => p.Col == col && p.Row == row);

    private static int[] Legs(PieceConfig p) => [.. TrackLegs.Legs(p).Select(l => l.Direction).Order()];

    [Test]
    public void A_level_run_is_straights() {
        var g = new GridTrack();
        g.Run(new(0, 0), new(3, 0), Plain);
        var r = g.Pieces();
        Assert.That(r.Pieces, Has.Count.EqualTo(4));
        Assert.That(r.Approximate, Is.EqualTo(0));
        foreach (var col in new[] { 1, 2 }) Assert.That(At(r, col, 0) is { Type: PieceTypes.Straight, Rotation: null });
        foreach (var col in new[] { 0, 3 }) Assert.That(At(r, col, 0) is { Type: PieceTypes.EndT });
    }

    [Test]
    public void A_diagonal_run_is_laid_with_diagonals() {
        var g = new GridTrack();
        g.Run(new(0, 0), new(2, 2), Plain);
        var middle = At(g.Pieces(), 1, 1);
        Assert.That(middle.Type, Is.EqualTo(PieceTypes.Diagonal));
        Assert.That(Legs(middle), Is.EqualTo(new[] { 3, 7 }));
        Assert.That(At(g.Pieces(), 0, 0).Type, Is.EqualTo(PieceTypes.EndT));
    }

    [Test]
    public void A_curved_run_turns_corners_into_curves() {
        var g = new GridTrack();
        var curved = new TrackLook(null, null, false) { Curved = true };
        g.Run(new(0, 0), new(2, 0), curved);
        g.Run(new(2, 0), new(3, 1), curved);
        Assert.That(At(g.Pieces(), 2, 0).Type, Is.EqualTo(PieceTypes.Curve));
        Assert.That(At(g.Pieces(), 1, 0).Type, Is.EqualTo(PieceTypes.Straight), "a straight stays a straight");
    }

    [Test]
    public void A_run_ending_in_a_square_ends_with_an_end_piece() {
        var g = new GridTrack();
        g.Run(new(0, 0), new(0, 2), Plain);
        var end = At(g.Pieces(), 0, 2);
        Assert.That((end.Type, Legs(end).Single()), Is.EqualTo((PieceTypes.EndT, 0)), "its one leg points back up the run");
    }

    [Test]
    public void A_turnout_square_with_four_legs_is_a_three_way() {
        var g = new GridTrack();
        g.Run(new(0, 1), new(2, 1), Plain);
        g.Run(new(1, 1), new(2, 0), Plain);
        g.Run(new(1, 1), new(2, 2), Plain);
        g.Turnout(new(1, 1), "t1");
        var piece = At(g.Pieces(), 1, 1);
        Assert.That((piece.Type, Legs(piece)), Is.EqualTo((PieceTypes.ThreeWay, new[] { 1, 2, 3, 6 })));
    }

    [Test]
    public void A_bend_of_45_degrees_is_a_corner() {
        var g = new GridTrack();
        g.Run(new(0, 0), new(2, 0), Plain);
        g.Run(new(2, 0), new(3, 1), Plain);
        var r = g.Pieces();
        Assert.That(At(r, 2, 0).Type, Is.EqualTo(PieceTypes.Corner));
        Assert.That(Legs(At(r, 2, 0)), Is.EqualTo(new[] { 3, 6 }));
        Assert.That(r.Approximate, Is.EqualTo(0));
    }

    [TestCase(0, new[] { 1, 2, 6 })]
    [TestCase(2, new[] { 2, 3, 6 })]
    public void A_turnout_square_with_toe_through_and_diverging_legs_is_a_turnout_piece(int divergeRow, int[] legs) {
        var g = new GridTrack();
        g.Turnout(new(2, 1), "NT1");
        g.Run(new(0, 1), new(2, 1), Plain);
        g.Run(new(2, 1), new(4, 1), Plain);
        g.Run(new(2, 1), new(4, divergeRow), Plain);
        var r = g.Pieces();
        var t = At(r, 2, 1);
        Assert.That(t.Type, Is.AnyOf(PieceTypes.TurnoutLeft, PieceTypes.TurnoutRight));
        Assert.That(t.Turnout, Is.EqualTo("NT1"));
        Assert.That(Legs(t), Is.EqualTo(legs));
        Assert.That(r.Approximate, Is.EqualTo(0));
    }

    [Test]
    public void A_square_turn_is_drawn_approximately_and_counted() {
        var g = new GridTrack();
        g.Run(new(0, 0), new(1, 0), Plain);
        g.Run(new(1, 0), new(1, 1), Plain);
        var r = g.Pieces();
        Assert.That(r.Approximate, Is.EqualTo(1));
        Assert.That(r.Pieces.All(p => PieceTypes.All.Contains(p.Type)), Is.True);
    }

    [Test]
    public void A_buffer_stop_ends_with_an_end_piece() {
        var g = new GridTrack();
        g.Run(new(0, 0), new(2, 0), Plain);
        g.End(new(2, 0));
        var end = At(g.Pieces(), 2, 0);
        Assert.That(end.Type, Is.EqualTo(PieceTypes.EndT));
        Assert.That(TrackLegs.Legs(end).Single().Direction, Is.EqualTo(6), "its one leg runs back along the line");
    }

    [Test]
    public void The_first_run_through_a_square_keeps_its_look() {
        var g = new GridTrack();
        g.Run(new(0, 0), new(2, 2), new TrackLook(null, "A", false));
        g.Run(new(2, 0), new(0, 2), new TrackLook(null, "B", false));
        var r = g.Pieces();
        Assert.That(At(r, 1, 1).Block, Is.EqualTo("A"));
        Assert.That(r.Approximate, Is.EqualTo(1));
    }

    [Test]
    public void A_run_carries_its_line_and_hidden_look() {
        var g = new GridTrack();
        g.Run(new(0, 0), new(2, 0), new TrackLook("main", "B1", true));
        Assert.That(At(g.Pieces(), 1, 0) is { Line: "main", Block: "B1", Hidden: true });
    }

    [Test]
    public void A_second_turnout_on_a_taken_square_is_counted_not_lost_silently() {
        var g = new GridTrack();
        g.Turnout(new(2, 1), "NT1");
        g.Turnout(new(2, 1), "NT2");
        g.Run(new(0, 1), new(2, 1), Plain);
        g.Run(new(2, 1), new(4, 1), Plain);
        g.Run(new(2, 1), new(4, 0), Plain);
        var r = g.Pieces();
        Assert.That(At(r, 2, 1).Turnout, Is.EqualTo("NT1"));
        Assert.That(r.Crowded, Is.EqualTo(1));
    }
}
