using DCCRailway.Service.Topology;
using DCCRailway.Service.Config;
using DCCRailway.Web.Panels;

namespace DCCRailway.Web.Test.Panels;

/// <summary>Where each piece's legs go: DCCPanelController's patterns (N=0 clockwise to NW=7), turned clockwise by the rotation.</summary>
[TestFixture]
public class PanelGeometryTests {
    private static int[] Directions(PieceConfig piece) => [.. PanelGeometry.Legs(piece).Select(l => l.Direction).Order()];

    private static (int, LegKind)[] Legs(PieceConfig piece) => [.. PanelGeometry.Legs(piece).Select(l => (l.Direction, l.Kind)).OrderBy(l => l.Direction)];

    [Test]
    public void A_straight_runs_west_to_east() {
        var straight = new PieceConfig("straight", 0, 0);

        Assert.That(Legs(straight), Is.EqualTo(new[] { (2, LegKind.Straight), (6, LegKind.Straight) }));
        Assert.That(PanelGeometry.Point(straight, 6), Is.EqualTo((0.0, 24.0)));
        Assert.That(PanelGeometry.Point(straight, 2), Is.EqualTo((48.0, 24.0)));
        Assert.That(PanelGeometry.Centre(new PieceConfig("straight", 2, 1)), Is.EqualTo((120.0, 72.0)));
        Assert.That(PanelGeometry.Point(new PieceConfig("corner", 1, 1), 1), Is.EqualTo((96.0, 48.0)), "a diagonal ends at the cell's corner");
    }

    [TestCase("straight", 45, new[] { 3, 7 })]
    [TestCase("straight", 90, new[] { 0, 4 })]
    [TestCase("corner", 0, new[] { 1, 6 })]
    [TestCase("corner", 180, new[] { 2, 5 })]
    [TestCase("corner", 45, new[] { 2, 7 })]
    public void Rotation_turns_the_legs_clockwise(string type, int rotation, int[] directions) =>
        Assert.That(Directions(new PieceConfig(type, 0, 0) { Rotation = rotation }), Is.EqualTo(directions));

    [Test]
    public void A_left_turnout_diverges_to_the_north_east() =>
        Assert.That(Legs(new PieceConfig("turnout-left", 0, 0)), Is.EqualTo(new[] { (1, LegKind.Diverging), (2, LegKind.Through), (6, LegKind.Straight) }));

    [Test]
    public void A_right_turnout_diverges_to_the_south_east() =>
        Assert.That(Legs(new PieceConfig("turnout-right", 0, 0)), Is.EqualTo(new[] { (2, LegKind.Through), (3, LegKind.Diverging), (6, LegKind.Straight) }));

    [Test]
    public void An_angled_right_turnout_uses_its_own_pattern() =>
        Assert.That(Legs(new PieceConfig("turnout-right", 0, 0) { Rotation = 45 }),
            Is.EqualTo(new[] { (1, LegKind.Through), (2, LegKind.Diverging), (5, LegKind.Straight) }));

    [TestCase("arrow")]
    [TestCase("terminator")]
    public void An_arrow_or_terminator_has_an_end_leg_to_the_east(string style) =>
        Assert.That(Legs(new PieceConfig("straight", 0, 0) { Style = style }), Is.EqualTo(new[] { (2, LegKind.End), (6, LegKind.Straight) }));

    [TestCase("label")]
    [TestCase("text")]
    [TestCase("button")]
    [TestCase("turnout-button")]
    [TestCase("link")]
    public void Scenery_and_controls_have_no_legs(string type) {
        Assert.That(PanelGeometry.Legs(new PieceConfig(type, 0, 0)), Is.Empty);
        Assert.That(PanelGeometry.IsTrack(new PieceConfig(type, 0, 0)), Is.False);
    }

    [Test]
    public void The_fixture_turnout_NT112_enters_from_the_east() =>
        Assert.That(Legs(new PieceConfig("turnout-left", 22, 5) { Rotation = 180 }),
            Is.EqualTo(new[] { (2, LegKind.Straight), (5, LegKind.Diverging), (6, LegKind.Through) }));

    [Test]
    public void A_left_turnouts_number_sits_away_from_its_diverging_leg() =>
        Assert.That(PanelGeometry.NumberAt(new PieceConfig("turnout-left", 1, 1)), Is.EqualTo((72.0, 92.0)));

    [Test]
    public void A_right_turnouts_number_sits_away_from_its_diverging_leg() =>
        Assert.That(PanelGeometry.NumberAt(new PieceConfig("turnout-right", 1, 1)), Is.EqualTo((72.0, 52.0)));
}
