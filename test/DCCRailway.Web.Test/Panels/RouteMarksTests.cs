using DCCRailway.Service.Config;
using DCCRailway.Service.Topology;
using DCCRailway.Web.Panels;

namespace DCCRailway.Web.Test.Panels;

/// <summary>Which legs of which pieces a set route runs over, worked out from the plan.</summary>
[TestFixture]
public class RouteMarksTests {
    private static PieceConfig S(int col, int row, string? block = null) => new("straight", col, row) { Block = block };

    /// <summary>
    /// Like the demo's main line: A (0-1) west of t1 (2, right: diverging south-east to C at 9-10), plain 3, t2 (4, left: through
    /// to D at 5-6, diverging north-east to B at 7-8).
    /// </summary>
    internal static PanelConfig Main(params PieceConfig[] more) => new("main", 12, 4, [
        S(0, 1, "A"), S(1, 1, "A"), new PieceConfig("turnout-right", 2, 1) { Turnout = "t1" }, S(3, 1),
        new PieceConfig("turnout-left", 4, 1) { Turnout = "t2" }, S(5, 1, "D"), S(6, 1, "D"),
        new PieceConfig("corner", 5, 0) { Rotation = 180, Block = "B" }, S(6, 0, "B"),
        new PieceConfig("corner", 3, 2) { Rotation = 45, Block = "C" }, S(4, 2, "C"), .. more]);

    private static readonly RouteConfig AtoB = new("A-to-B", [new RouteTurnout("t1", "normal"), new RouteTurnout("t2", "thrown")]);

    private static Dictionary<int, int[]> Marks(IReadOnlyList<PanelConfig> panels, IReadOnlyCollection<string> active, string panel = "main") =>
        RouteMarks.Of(TrackTopology.Of(panels), [AtoB], active).Where(m => m.Key.Panel == panel)
                  .ToDictionary(m => m.Key.Piece, m => m.Value.Order().ToArray());

    [Test]
    public void A_set_route_marks_its_turnouts_set_legs() {
        var marks = Marks([Main()], ["A-to-B"]);

        Assert.Multiple(() => {
            Assert.That(marks[2], Is.EqualTo(new[] { 2, 6 }), "t1: toe and through");
            Assert.That(marks[4], Is.EqualTo(new[] { 1, 6 }), "t2: toe and diverging");
        });
    }

    [Test]
    public void Track_between_two_turnouts_of_the_route_is_marked() =>
        Assert.That(Marks([Main()], ["A-to-B"])[3], Is.EqualTo(new[] { 2, 6 }));

    [Test]
    public void Track_beyond_the_route_is_marked_to_the_block_change() {
        var marks = Marks([Main(S(7, 0, "X"))], ["A-to-B"]);

        Assert.Multiple(() => {
            Assert.That(marks.Keys.Order(), Is.EqualTo(new[] { 0, 1, 2, 3, 4, 7, 8 }), "A back to its end, B up to X; not C, D or X");
            Assert.That(marks[7], Is.EqualTo(new[] { 2, 5 }));
            Assert.That(marks[0], Is.EqualTo(new[] { 2, 6 }));
        });
    }

    [Test]
    public void A_route_not_on_this_panel_marks_nothing() {
        var other = new PanelConfig("other", 4, 4, [S(0, 0, "Z"), S(1, 0, "Z")]);

        Assert.That(Marks([Main(), other], ["A-to-B"], "other"), Is.Empty);
    }

    [Test]
    public void An_inactive_route_marks_nothing() =>
        Assert.That(Marks([Main()], []), Is.Empty);
}
