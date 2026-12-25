using DCCRailway.Common.Types;
using DCCRailway.Service.Config;
using DCCRailway.Service.Topology;
using DCCRailway.Web.Panels;

namespace DCCRailway.Web.Test.Panels;

/// <summary>The track plan's geometry: each piece's strokes, its turnouts' markers, end pieces, links, tunnels, bridges and block tags.</summary>
public class TrackDrawingTests {
    private static PieceConfig P(string type, int rotation = 0, bool flip = false) =>
        new(type, 0, 0) { Rotation = rotation == 0 ? null : rotation, Flip = flip ? true : null, Turnout = "t1", Turnout2 = "t2" };

    private static IReadOnlyList<TrackWay>? Set(PieceConfig piece, DCCTurnoutState? first, DCCTurnoutState? second = null) =>
        TrackLegs.SetWays(piece, id => id == "t1" ? first : id == "t2" ? second : null);

    /// <summary>The first point of a path: "M x y ...".</summary>
    private static (double, double) Start(string d) {
        var parts = d[1..].Split(' ');
        return (double.Parse(parts[0]), double.Parse(parts[1]));
    }

    /// <summary>The stroke that ends at <paramref name="direction"/>'s edge point.</summary>
    private static TrackStroke Leg(IReadOnlyList<TrackStroke> strokes, PieceConfig piece, int direction) {
        var (x, y) = PanelGeometry.Point(piece, direction);
        return strokes.Single(s => s.D.EndsWith($"{Svg.N(x)} {Svg.N(y)}", StringComparison.Ordinal));
    }

    private const double Broken = 24 + 20 * 0.70710678;

    [Test]
    public void A_closed_turnout_breaks_its_diverging_leg_just_past_the_points() {
        var piece = P("turnout-right");
        var strokes = TrackDrawing.Strokes(piece, Set(piece, DCCTurnoutState.Closed));
        Assert.Multiple(() => {
            Assert.That(Start(Leg(strokes, piece, 3).D), Is.EqualTo((Math.Round(Broken, 2), Math.Round(Broken, 2))));
            Assert.That(Start(Leg(strokes, piece, 2).D), Is.EqualTo((24.0, 24.0)));
            Assert.That(Start(Leg(strokes, piece, 6).D), Is.EqualTo((24.0, 24.0)), "the toe is never broken");
        });
    }

    [Test]
    public void A_thrown_turnout_breaks_its_straight() {
        var piece = P("turnout-left");
        var strokes = TrackDrawing.Strokes(piece, Set(piece, DCCTurnoutState.Thrown));
        Assert.Multiple(() => {
            Assert.That(Start(Leg(strokes, piece, 2).D), Is.EqualTo((44.0, 24.0)));
            Assert.That(Start(Leg(strokes, piece, 1).D), Is.EqualTo((24.0, 24.0)));
        });
    }

    [Test]
    public void A_turnout_not_known_breaks_every_leg_past_the_toe() {
        var piece = P("wye");
        var strokes = TrackDrawing.Strokes(piece, null);
        Assert.Multiple(() => {
            Assert.That(Start(Leg(strokes, piece, 6).D), Is.EqualTo((24.0, 24.0)));
            Assert.That(Start(Leg(strokes, piece, 1).D), Is.Not.EqualTo((24.0, 24.0)));
            Assert.That(Start(Leg(strokes, piece, 3).D), Is.Not.EqualTo((24.0, 24.0)));
        });
    }

    [Test]
    public void A_three_way_with_both_thrown_breaks_every_leg_past_the_toe() {
        var piece = P("three-way");
        var strokes = TrackDrawing.Strokes(piece, Set(piece, DCCTurnoutState.Thrown, DCCTurnoutState.Thrown));
        Assert.Multiple(() => {
            Assert.That(strokes, Has.Count.EqualTo(4));
            foreach (var d in new[] { 1, 2, 3 }) Assert.That(Start(Leg(strokes, piece, d).D), Is.Not.EqualTo((24.0, 24.0)), $"leg {d}");
        });
    }

    [Test]
    public void A_slip_dims_its_unset_ways() {
        var piece = P("slip") with { Double = true };
        var closed = TrackDrawing.Strokes(piece, Set(piece, DCCTurnoutState.Closed, DCCTurnoutState.Closed));
        var unknown = TrackDrawing.Strokes(piece, null);
        Assert.Multiple(() => {
            Assert.That(closed, Has.Count.EqualTo(4), "two lines and two curves");
            Assert.That(closed.Count(s => s.Set), Is.EqualTo(2), "the lines are set; the curves are not");
            Assert.That(closed.Where(s => !s.Set).Select(s => s.D), Is.All.Contains(" Q24 24 "), "the curves run through the centre");
            Assert.That(unknown.All(s => s.Set), "not known: nothing dimmed");
        });
    }

    [Test]
    public void A_curve_is_one_quadratic_through_the_centre() =>
        Assert.That(TrackDrawing.Strokes(P("curve"), []).Single().D, Is.EqualTo("M0 24 Q24 24 48 0"));

    [TestCase("straight", 1)]
    [TestCase("diagonal", 1)]
    [TestCase("corner", 1)]
    [TestCase("curve", 1)]
    [TestCase("crossing", 2)]
    [TestCase("bridge", 1)]
    [TestCase("tunnel-mouth", 2)]
    [TestCase("end-t", 1)]
    [TestCase("end-dot", 1)]
    [TestCase("link", 1)]
    [TestCase("turnout-left", 3)]
    [TestCase("turnout-right", 3)]
    [TestCase("wye", 3)]
    [TestCase("three-way", 4)]
    [TestCase("slip", 3)]
    public void Track_has_square_ends_and_no_centre_line(string type, int strokes) {
        var piece = P(type);
        var drawn = TrackDrawing.Strokes(piece, TrackLegs.SetWays(piece, _ => DCCTurnoutState.Closed));
        Assert.Multiple(() => {
            Assert.That(drawn, Has.Count.EqualTo(strokes));
            Assert.That(drawn.Select(s => s.D), Has.None.Matches("[Aa]"), "no arcs: ends are square, never rounded");
        });
    }

    [Test]
    public void A_tunnel_mouth_draws_its_inside_half_faint() {
        var strokes = TrackDrawing.Strokes(P("tunnel-mouth"), []);
        Assert.Multiple(() => {
            Assert.That(strokes.Select(s => (s.D, s.Inside)), Is.EqualTo(new[] { ("M0 24 L20 24", false), ("M28 24 L48 24", true) }));
            Assert.That(TrackDrawing.Mouth(P("tunnel-mouth")), Is.EqualTo("M27 9 L20 9 L20 39 L27 39"));
            Assert.That(TrackDrawing.Mouth(P("straight")), Is.Null);
        });
    }

    [Test]
    public void The_end_pieces_draw_a_bar_and_a_dot() {
        Assert.Multiple(() => {
            Assert.That(TrackDrawing.Strokes(P("end-t"), []).Single().D, Is.EqualTo("M0 24 L32 24"));
            Assert.That(TrackDrawing.Bar(P("end-t")), Is.EqualTo("M33 11 L33 37"));
            Assert.That(TrackDrawing.Strokes(P("end-dot"), []).Single().D, Is.EqualTo("M0 24 L29 24"));
            Assert.That(TrackDrawing.Dot(P("end-dot")), Is.EqualTo((35.0, 24.0, 8.0)));
            Assert.That(TrackDrawing.Strokes(P("link"), []).Single().D, Is.EqualTo("M0 24 L24 24"));
            Assert.That(TrackDrawing.Arrow(P("link")), Is.EqualTo("M24 11 L45 24 L24 37 Z"));
            Assert.That(TrackDrawing.Parapets(P("bridge"), []), Is.EqualTo(new[] { "M1 6 L7 11 L41 11 L47 6", "M1 42 L7 37 L41 37 L47 42" }));
            Assert.That(TrackDrawing.Bar(P("end-dot")), Is.Null);
            Assert.That(TrackDrawing.Dot(P("end-t")), Is.Null);
        });
    }

    [Test]
    public void Bridge_pieces_side_by_side_are_one_bridge_flared_only_at_its_two_ends() {
        PieceConfig a = new("bridge", 0, 0), b = new("bridge", 1, 0), turned = new("bridge", 0, 1) { Rotation = 180 }, other = new("bridge", 1, 1) { Rotation = 180 };
        Assert.Multiple(() => {
            Assert.That(TrackDrawing.Parapets(a, [a, b]), Is.EqualTo(new[] { "M1 6 L7 11 L48 11", "M1 42 L7 37 L48 37" }), "R11: open to the east, where b carries on");
            Assert.That(TrackDrawing.Parapets(b, [a, b]), Is.EqualTo(new[] { "M48 11 L89 11 L95 6", "M48 37 L89 37 L95 42" }));
            Assert.That(TrackDrawing.Parapets(turned, [turned, other]).Count(d => d.Contains("L1 ") || d.Contains("M1 ")), Is.EqualTo(2),
                "turned round, its west end is still the free one");
        });
    }

    [Test]
    public void A_bridge_beside_one_turned_across_it_keeps_its_flare() {
        PieceConfig a = new("bridge", 0, 0), across = new("bridge", 1, 0) { Rotation = 90 };
        Assert.That(TrackDrawing.Parapets(a, [a, across]), Is.EqualTo(new[] { "M1 6 L7 11 L41 11 L47 6", "M1 42 L7 37 L41 37 L47 42" }),
            "R13: only a bridge along the same line carries it on");
    }

    [Test]
    public void Wide_letters_are_reckoned_a_whole_em() {
        Assert.That(Svg.TextWidth("東京", 10), Is.EqualTo(20));
    }

    [Test]
    public void Two_turnout_pieces_have_two_markers_apart() {
        var markers = TrackDrawing.Markers(P("three-way"), slot => slot == TurnoutSlot.First ? "t1" : "t2");
        Assert.That(markers, Has.Count.EqualTo(2));
        var (a, b) = (markers[0], markers[1]);
        var gap = Math.Abs(b.X - a.X) - a.Width / 2 - b.Width / 2;
        Assert.Multiple(() => {
            Assert.That(gap, Is.GreaterThanOrEqualTo(0));
            Assert.That((a.X, a.Y, a.Slot), Is.EqualTo((12.0, 24.0, TurnoutSlot.First)), "the first towards the toe");
            Assert.That((b.X, b.Y, b.Slot), Is.EqualTo((36.0, 24.0, TurnoutSlot.Second)));
            Assert.That(TrackDrawing.Markers(P("turnout-left"), _ => "t1").Single() is { X: 24, Y: 24, Width: 26, Height: 26, Text: "t1" });
        });
    }

    [Test]
    public void A_long_turnout_label_is_cut_to_fit_the_marker() {
        Assert.Multiple(() => {
            Assert.That(TrackDrawing.Markers(P("turnout-right"), _ => "1234").Single() is { Text: "1234", Width: 40 });
            Assert.That(TrackDrawing.Markers(P("turnout-right"), _ => "Junction").Single() is { Text: "Jun…", Width: 40 });
            Assert.That(TrackDrawing.Markers(P("turnout-right"), _ => "7").Single() is { Text: "7", Width: 26 });
            Assert.That(TrackDrawing.Markers(P("slip"), _ => "t12").Select(m => m.Text), Is.All.EqualTo("t…"), "a two-turnout piece's markers are smaller");
        });
    }

    [Test]
    public void A_tag_at_the_edge_is_kept_inside_the_panel() {
        Assert.Multiple(() => {
            Assert.That(TrackDrawing.TagBox(100, 100, "A", 500, 300), Is.EqualTo((100.0, 78.0, 20.0)), "R11: \"A\" in the plan's face and 12");
            var (x, _, w) = TrackDrawing.TagBox(490, 100, "Long name", 500, 300);
            Assert.That(x + w / 2, Is.LessThanOrEqualTo(498));
            var (lx, _, lw) = TrackDrawing.TagBox(4, 100, "Long name", 500, 300);
            Assert.That(lx - lw / 2, Is.GreaterThanOrEqualTo(2));
            Assert.That(TrackDrawing.TagBox(100, 20, "A", 500, 300).Y, Is.EqualTo(42.0), "no room above: below the track");
            Assert.That(TrackDrawing.TagBox(100, 100, new string('x', 30), 500, 300).Width, Is.EqualTo(144.0));
        });
    }

    [Test]
    public void A_block_name_longer_than_fourteen_ends_in_an_ellipsis() {
        Assert.Multiple(() => {
            Assert.That(TrackDrawing.TagText("Fourteen chars"), Is.EqualTo("Fourteen chars"));
            Assert.That(TrackDrawing.TagText("Fifteen letters"), Is.EqualTo("Fifteen lette…"));
        });
    }

    [Test]
    public void A_piece_turned_and_flipped_draws_where_its_legs_go() {
        Assert.Multiple(() => {
            Assert.That(TrackDrawing.Strokes(P("straight", 90), []).Single().D, Is.EqualTo("M24 0 L24 48"));
            Assert.That(TrackDrawing.Strokes(P("curve", 0, flip: true), []).Single().D, Is.EqualTo("M0 24 Q24 24 48 48"));
            Assert.That(TrackDrawing.Bar(P("end-t", 90)), Is.EqualTo("M37 33 L11 33"));
            var right = P("turnout-left", 0, flip: true);
            var strokes = TrackDrawing.Strokes(right, Set(right, DCCTurnoutState.Closed));
            Assert.That(Start(Leg(strokes, right, 3).D), Is.Not.EqualTo((24.0, 24.0)), "a flipped left is a right: its leg 3 is the diverging one");
            Assert.That(TrackDrawing.Arrow(P("link", 180)), Is.EqualTo("M24 37 L3 24 L24 11 Z"));
        });
    }
}
