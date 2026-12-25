using DCCRailway.Common.Types;
using Microsoft.AspNetCore.Components.Web;
using AngleSharp.Dom;
using Bunit;
using DCCRailway.Client;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.Components.Panels;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Radzen;
using static DCCRailway.Web.Test.Panels.PanelFixtures;

namespace DCCRailway.Web.Test.Panels;

/// <summary>
/// A panel drawn as SVG from config with live state, checked by its output on small fixture panels: a turnout each way, an
/// occupied block, a set route, hidden track (the spec's "Testing: Panels").
/// </summary>
[TestFixture]
public class PanelViewTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession _session = null!;

    [SetUp]
    public async Task SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _control = new FakeControl(Railway([]));
        _session = await Sessions.ReadyAsync(_ctx, _control);
    }

    [TearDown]
    public async Task TearDown() {
        await _session.DisposeAsync();
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    [Test]
    public void The_view_box_is_the_grid() {
        var cut = Render(new PanelConfig("p", 2, 1, []) { Name = "Shorthills" });

        var svg = cut.Find("svg.dcc-panel");
        Assert.Multiple(() => {
            Assert.That(svg.GetAttribute("viewBox"), Is.EqualTo("0 0 96 48"));
            Assert.That(svg.GetAttribute("aria-label"), Is.EqualTo("Panel Shorthills"));
            Assert.That(svg.GetAttribute("style"), Is.EqualTo("width: 96px; max-width: none"), "R11: drawn one unit to a pixel, as the concept is");
        });
    }

    [Test]
    public void The_track_is_slate_with_its_lines_colour_as_a_thin_stripe() {
        var cut = Render(Panel("p", new PieceConfig("straight", 1, 1) { Line = "main" }));

        var piece = Piece(cut, 0);
        var stripe = piece.QuerySelector(".dcc-panel-line-accent")!;
        Assert.Multiple(() => {
            Assert.That(piece.QuerySelector(".dcc-panel-leg")!.GetAttribute("stroke"), Does.EndWith("var(--dcc-track))"));
            Assert.That(stripe.GetAttribute("stroke"), Is.EqualTo("var(--dcc-plan-accent, #4F8F00)"));
            Assert.That(stripe.GetAttribute("stroke-width"), Is.EqualTo("1.8"), "0.3 of the track's 6");
            Assert.That(Before(cut, "[data-piece='0'] .dcc-panel-leg", "[data-piece='0'] .dcc-panel-line-accent"), "on top of the track");
        });
    }

    [Test]
    public void A_piece_with_its_own_colour_has_no_stripe() =>
        Assert.That(Piece(Render(Panel("p", new PieceConfig("straight", 1, 1) { Line = "main", Color = "#941100" })), 0).QuerySelector(".dcc-panel-line-accent"), Is.Null);

    [Test]
    public void A_closed_turnout_breaks_its_diverging_leg_just_past_the_points() {
        var cut = Render(Panel("p", new PieceConfig("turnout-left", 1, 1) { Turnout = "t1", Line = "main" }));

        var piece = Piece(cut, 0);
        Assert.Multiple(() => {
            Assert.That(Leg(piece, "through").GetAttribute("d"), Is.EqualTo("M72 72 L96 72"));
            Assert.That(Leg(piece, "through").GetAttribute("stroke"), Is.EqualTo("var(--dcc-plan-other, var(--dcc-track))"));
            Assert.That(Leg(piece, "through").GetAttribute("stroke-width"), Is.EqualTo("6"));
            Assert.That(Leg(piece, "diverging").GetAttribute("d"), Is.EqualTo("M86.14 57.86 L96 48"), "broken 20 from the centre");
            Assert.That(Leg(piece, "diverging").GetAttribute("opacity"), Is.Null, "broken, not dimmed");
            Assert.That(Leg(piece, "straight").GetAttribute("d"), Is.EqualTo("M72 72 L48 72"));
            Assert.That(piece.GetAttribute("aria-label"), Is.EqualTo("Turnout t1, closed"));
            Assert.That(piece.QuerySelector("title")!.TextContent, Is.EqualTo("Turnout t1, closed"));
        });
    }

    [Test]
    public void A_thrown_turnout_breaks_its_through_leg() {
        var piece = Piece(Render(Panel("p", new PieceConfig("turnout-right", 1, 1) { Turnout = "t2" })), 0);
        Assert.Multiple(() => {
            Assert.That(Leg(piece, "through").GetAttribute("d"), Is.EqualTo("M92 72 L96 72"));
            Assert.That(Leg(piece, "diverging").GetAttribute("d"), Is.EqualTo("M72 72 L96 96"));
            Assert.That(piece.GetAttribute("aria-label"), Is.EqualTo("Turnout t2, thrown"));
        });
    }

    [Test]
    public void Track_is_drawn_with_square_ends() {
        var cut = Render(Panel("p", new PieceConfig("turnout-left", 1, 1) { Turnout = "t1" }, Straight(0, 1), new PieceConfig("curve", 2, 1),
            new PieceConfig("end-t", 3, 1)));
        Assert.Multiple(() => {
            Assert.That(cut.FindAll(".dcc-panel-leg"), Has.Count.EqualTo(6));
            Assert.That(cut.FindAll(".dcc-panel-leg").Select(l => l.GetAttribute("stroke-linecap")), Is.All.EqualTo("butt"));
            Assert.That(cut.FindAll(".dcc-panel-leg[stroke-linecap='round'], .dcc-panel-leg[stroke-linejoin='round']"), Is.Empty);
        });
    }

    [Test]
    public void A_turnout_has_no_disc_or_letter() =>
        Assert.That(Render(Panel("p", new PieceConfig("turnout-left", 1, 1) { Turnout = "t1" })).FindAll(".dcc-panel-disc, .dcc-panel-letter"), Is.Empty);

    [Test]
    public void Numbers_off_writes_no_number_but_the_turnout_still_taps() {
        var cut = _ctx.Render<PanelView>(p => p.Add(c => c.Panel, Panel("p", new PieceConfig("turnout-left", 1, 1) { Turnout = "t1" }))
            .Add(c => c.Numbers, false).AddCascadingValue(_session.State!));
        Assert.Multiple(() => {
            Assert.That(cut.FindAll(".dcc-turnout-number"), Is.Empty, "R11: no ring with no number in it");
            Assert.That(Piece(cut, 0).GetAttribute("role"), Is.EqualTo("button"));
        });
    }

    [Test]
    public void Numbers_off_still_marks_a_turnout_not_known_with_a_small_dashed_ring() {
        _control.State = _control.State with { Turnouts = [_control.State.Turnouts[0] with { Position = DCCTurnoutState.Unknown }, _control.State.Turnouts[1]] };
        var cut = _ctx.Render<PanelView>(p => p.Add(c => c.Panel, Panel("p", new PieceConfig("turnout-left", 1, 1) { Turnout = "t1" },
                new PieceConfig("turnout-left", 2, 1) { Turnout = "t2" }))
            .Add(c => c.Numbers, false).AddCascadingValue(_session.State!));
        var marks = cut.FindAll(".dcc-turnout-number");
        Assert.Multiple(() => {
            Assert.That(marks, Has.Count.EqualTo(1), "R13: only the turnout not known; a set one shows its way by its gap");
            Assert.That(marks[0].QuerySelector("rect")!.GetAttribute("stroke-dasharray"), Is.EqualTo("3 3"));
            Assert.That(marks[0].QuerySelector("text"), Is.Null, "no number: numbers are off");
        });
    }

    [Test]
    public void A_set_route_draws_a_soft_band_under_its_pieces() {
        _control.State = Railway([RoutePanel()]);
        var cut = Render(RoutePanel());

        var bands = cut.FindAll(".dcc-panel-band");
        Assert.Multiple(() => {
            Assert.That(bands.Select(b => b.GetAttribute("data-band")), Is.EqualTo(new[] { "0", "1", "2", "3", "4", "7", "8" }),
                "blocks A and B at its ends, t1, the piece between and t2: not D or C");
            Assert.That(bands[0].GetAttribute("stroke"), Is.EqualTo("var(--dcc-accent)"));
            Assert.That(bands[0].GetAttribute("opacity"), Is.EqualTo("0.22"));
            Assert.That(bands[0].GetAttribute("stroke-width"), Is.EqualTo("16"), "the track's 6 and 10 more");
            Assert.That(bands[0].GetAttribute("stroke-linejoin"), Is.EqualTo("round"));
            Assert.That(Before(cut, "[data-band='8']", "[data-piece='0']"), "under every piece");
        });
    }

    private IRenderedComponent<PanelView> Render(PanelConfig panel, string look) =>
        _ctx.Render<PanelView>(p => p.Add(c => c.Panel, panel).AddCascadingValue(_session.State!)
                                     .AddCascadingValue(Styles.Default with { Id = "mine", RouteLook = look }));

    [Test]
    public void A_set_route_is_a_soft_band_by_default() {
        _control.State = Railway([RoutePanel()]);
        var cut = Render(RoutePanel(), Styles.Band);
        Assert.Multiple(() => {
            Assert.That(cut.FindAll(".dcc-panel-band"), Has.Count.EqualTo(7));
            Assert.That(cut.FindAll(".dcc-panel-route-line"), Is.Empty);
        });
    }

    [Test]
    public void A_dark_line_style_draws_the_route_in_the_dark_accent() {
        _control.State = Railway([RoutePanel()]);
        var cut = Render(RoutePanel(), Styles.Line);
        var lines = cut.FindAll(".dcc-panel-route-line");
        Assert.Multiple(() => {
            Assert.That(cut.FindAll(".dcc-panel-band"), Is.Empty, "no band");
            Assert.That(lines.Select(l => l.Closest("[data-piece]")!.GetAttribute("data-piece")).Order(), Is.EqualTo(new[] { "0", "1", "2", "3", "4", "7", "8" }));
            Assert.That(lines[0].GetAttribute("stroke"), Is.EqualTo("var(--dcc-accent-edge)"));
            Assert.That(lines[0].GetAttribute("stroke-width"), Is.EqualTo("6"), "the track's width");
            var inT1 = Piece(cut, 2).QuerySelectorAll(".dcc-panel-leg, .dcc-panel-route-line, .dcc-turnout-number").Select(e => e.ClassList[0]).ToList();
            Assert.That(inT1.IndexOf("dcc-panel-route-line"), Is.GreaterThan(inT1.LastIndexOf("dcc-panel-leg")), "over the track");
            Assert.That(inT1.IndexOf("dcc-panel-route-line"), Is.LessThan(inT1.IndexOf("dcc-turnout-number")), "under the marker");
        });
    }

    [Test]
    public void A_not_shown_style_draws_nothing_for_a_route() {
        _control.State = Railway([RoutePanel()]);
        var cut = Render(RoutePanel(), Styles.None);
        Assert.That(cut.FindAll(".dcc-panel-band, .dcc-panel-route-line"), Is.Empty);
    }

    [Test]
    public void A_route_not_set_draws_no_band() {
        _control.State = Railway([RoutePanel()], route: DCCRailway.Service.Routes.RouteState.Inactive);
        Assert.That(Render(RoutePanel()).FindAll(".dcc-panel-band"), Is.Empty);
    }

    [Test]
    public void An_occupied_block_glows_behind_its_track() {
        var cut = Render(Panel("p", new PieceConfig("straight", 0, 0) { Block = "A" }, new PieceConfig("straight", 1, 0) { Block = "B" }));

        var occupied = Piece(cut, 0);
        var glow = Under(cut, 0).QuerySelector(".dcc-panel-glow")!;
        Assert.Multiple(() => {
            Assert.That(glow.GetAttribute("stroke"), Is.EqualTo("#F2B230"), "amber: a detector sees a train");
            Assert.That(glow.GetAttribute("opacity"), Is.EqualTo("0.9"));
            Assert.That(glow.GetAttribute("stroke-width"), Is.EqualTo("16"), "the track's 6 and 10 more");
            Assert.That(glow.GetAttribute("stroke-linecap"), Is.EqualTo("butt"));
            Assert.That(glow.GetAttribute("d"), Is.EqualTo("M0 24 L48 24"));
            Assert.That(Before(cut, "[data-under='0']", "[data-piece='0']"), "drawn under the whole plan");
            Assert.That(occupied.GetAttribute("aria-label"), Is.EqualTo("Block A, occupied, train 4472"));
            Assert.That(cut.FindAll("[data-under='1']"), Is.Empty, "a clear block has no glow");
            Assert.That(Piece(cut, 1).GetAttribute("aria-label"), Is.EqualTo("Block B, free"));
        });
    }

    [Test]
    public void Outline_occupancy_draws_the_surface_gap() {
        _control.State = Railway([], new DisplayConfig { OccupiedStyle = "outline" });
        var cut = Render(Panel("p", new PieceConfig("straight", 0, 0) { Block = "A" }));

        var gap = Under(cut, 0).QuerySelector(".dcc-panel-gap")!;
        Assert.Multiple(() => {
            Assert.That(gap.GetAttribute("stroke"), Is.EqualTo("var(--dcc-panel)"));
            Assert.That(gap.GetAttribute("stroke-width"), Is.EqualTo("10"));
        });
    }

    [Test]
    public void An_unknown_block_glows_grey_and_says_not_known() { // amber means occupied
        _control.State = Railway([]) with { Blocks = [new BlockSnapshot("A", [], null)] };
        var cut = Render(Panel("p", new PieceConfig("straight", 0, 0) { Block = "A" }));

        var glow = Under(cut, 0).QuerySelector(".dcc-panel-glow")!;
        Assert.Multiple(() => {
            Assert.That(glow.GetAttribute("stroke"), Is.EqualTo("#7A8697"));
            Assert.That(glow.GetAttribute("stroke-width"), Is.EqualTo("12"));
            Assert.That(glow.GetAttribute("opacity"), Is.EqualTo("0.35"));
            Assert.That(Piece(cut, 0).GetAttribute("aria-label"), Is.EqualTo("Block A, not known"));
        });
    }

    [Test]
    public void An_occupied_block_glows_and_carries_its_train_tag_on_its_middle_piece() {
        var cut = Render(Panel("p", Straight(2, 0, "A"), Straight(0, 0, "A"), Straight(1, 0, "A")));
        Assert.Multiple(() => {
            Assert.That(cut.FindAll(".dcc-panel-glow"), Has.Count.EqualTo(3), "every piece of the block glows");
            Assert.That(cut.Find(".dcc-panel-tag").GetAttribute("data-tag-piece"), Is.EqualTo("2"), "the middle by column: piece 2 at column 1");
        });
    }

    [Test]
    public void Block_tags_never_overlap_each_other_or_cross_another_track() {
        // the demo's main line: B in a tunnel on row 0 over A's track on row 1, their middles both in column 2
        var panel = new PanelConfig("p", 6, 3, [
            new PieceConfig("tunnel-mouth", 1, 0) { Block = "B" }, new PieceConfig("straight", 2, 0) { Block = "B", Hidden = true },
            new PieceConfig("tunnel-mouth", 3, 0) { Block = "B", Rotation = 180 },
            Straight(0, 1, "A"), Straight(1, 1, "A"), Straight(2, 1, "A"), Straight(3, 1, "A"), Straight(4, 1, "A")]);
        var boxes = Render(panel).FindAll(".dcc-panel-block-tag rect").Select(r => (
            X: double.Parse(r.GetAttribute("x")!, System.Globalization.CultureInfo.InvariantCulture), Y: double.Parse(r.GetAttribute("y")!, System.Globalization.CultureInfo.InvariantCulture),
            W: double.Parse(r.GetAttribute("width")!, System.Globalization.CultureInfo.InvariantCulture))).ToList();
        Assert.That(boxes, Has.Count.EqualTo(2));
        var (a, b) = (boxes[0], boxes[1]);
        Assert.Multiple(() => {
            Assert.That(a.X + a.W <= b.X || b.X + b.W <= a.X || a.Y + 24 <= b.Y || b.Y + 24 <= a.Y, Is.True, $"R11: the two tags apart, {a} and {b}");
            foreach (var box in boxes)
                Assert.That(box.Y > 72 || box.Y + 24 < 72, Is.True, $"no tag across A's track at 72: {box}");
        });
    }

    private static List<(double X, double Y, double W)> TagRects(IRenderedComponent<PanelView> cut) =>
        cut.FindAll(".dcc-panel-block-tag rect").Select(r => (
            X: double.Parse(r.GetAttribute("x")!, System.Globalization.CultureInfo.InvariantCulture), Y: double.Parse(r.GetAttribute("y")!, System.Globalization.CultureInfo.InvariantCulture),
            W: double.Parse(r.GetAttribute("width")!, System.Globalization.CultureInfo.InvariantCulture))).ToList();

    [Test]
    public void A_vertical_block_has_its_tag_beside_its_track_not_on_it() {
        var panel = new PanelConfig("p", 5, 5, [
            new PieceConfig("straight", 2, 1) { Block = "A", Rotation = 90 }, new PieceConfig("straight", 2, 2) { Block = "A", Rotation = 90 },
            new PieceConfig("straight", 2, 3) { Block = "A", Rotation = 90 }]);
        var box = TagRects(Render(panel)).Single();
        Assert.Multiple(() => {
            Assert.That(box.X >= 120 + 4 || box.X + box.W <= 120 - 4, Is.True, $"clear of the track's line at x 120: {box}");
            Assert.That(box.Y + 12, Is.EqualTo(120).Within(1), "beside the middle piece, at its height");
        });
    }

    [Test]
    public void A_block_tag_does_not_lie_on_a_crossing_or_a_vertical_track_nearby() {
        // A runs along row 2; a vertical block V crosses its row-1 neighbour column; a crossing sits above A's middle
        var panel = new PanelConfig("p", 7, 4, [
            Straight(1, 2, "A"), Straight(2, 2, "A"), Straight(3, 2, "A"), Straight(4, 2, "A"), Straight(5, 2, "A"),
            new PieceConfig("crossing", 3, 1), new PieceConfig("straight", 2, 1) { Rotation = 90 }, new PieceConfig("straight", 4, 1) { Rotation = 90 }]);
        var box = TagRects(Render(panel)).Single();
        foreach (var col in new[] { 2, 3, 4 }) {
            var (cx, cy) = (col * 48 + 24.0, 72.0);
            Assert.That(box.X + box.W <= cx - 4 || cx + 4 <= box.X || box.Y + 24 <= cy - 24 || cy + 24 <= box.Y, Is.True, $"clear of the track at column {col}, row 1: {box}");
        }
    }

    [Test]
    public void A_block_tag_sits_over_plain_track_not_over_a_bridge() {
        var panel = new PanelConfig("p", 6, 3, [Straight(0, 1, "A"), new PieceConfig("bridge", 1, 1) { Block = "A" }, new PieceConfig("bridge", 2, 1) { Block = "A" },
            new PieceConfig("bridge", 3, 1) { Block = "A" }, Straight(4, 1, "A")]);
        var rect = Render(panel).Find(".dcc-panel-block-tag rect");
        var (x, w) = (double.Parse(rect.GetAttribute("x")!, System.Globalization.CultureInfo.InvariantCulture), double.Parse(rect.GetAttribute("width")!, System.Globalization.CultureInfo.InvariantCulture));
        Assert.That(x + w / 2, Is.AnyOf(24.0, 216.0), "R11: over one of A's plain straights, clear of its bridge");
    }

    [Test]
    public void Each_block_has_one_square_name_tag_and_Names_off_hides_them() {
        var panel = Panel("p", Straight(0, 1, "A"), Straight(1, 1, "A"), Straight(2, 1, "A"), Straight(3, 1, "B"));
        var cut = Render(panel);
        var tags = cut.FindAll(".dcc-panel-block-tag");
        var a = tags.Single(t => t.GetAttribute("data-block-tag") == "A");
        var rect = a.QuerySelector("rect")!;
        Assert.Multiple(() => {
            Assert.That(tags.Select(t => t.GetAttribute("data-block-tag")), Is.EquivalentTo(new[] { "A", "B" }));
            Assert.That((rect.GetAttribute("rx"), rect.GetAttribute("height"), rect.GetAttribute("stroke-width")), Is.EqualTo(("2", "24", "1.6")));
            Assert.That((rect.GetAttribute("x"), rect.GetAttribute("y"), rect.GetAttribute("width")), Is.EqualTo(("62", "38", "20")),
                "over piece 1, the middle of A, 22 above its track (R11)");
            Assert.That(a.QuerySelector("text")!.TextContent, Is.EqualTo("A"));
            Assert.That(a.QuerySelector("text")!.GetAttribute("font-weight"), Is.EqualTo("600"));
        });

        var off = _ctx.Render<PanelView>(p => p.Add(c => c.Panel, panel).Add(c => c.Names, false).AddCascadingValue(_session.State!));
        Assert.That(off.FindAll(".dcc-panel-block-tag"), Is.Empty);
    }

    [Test]
    public void A_long_block_name_ends_in_an_ellipsis_with_the_full_name_on_hover() {
        _control.State = Railway([]) with {
            Config = Railway([]).Config with { Blocks = [new BlockConfig("A", []) { Name = "Yard Track 3 East Lead" }, new BlockConfig("B", [])] }
        };
        var tag = Render(Panel("p", Straight(1, 1, "A"))).Find(".dcc-panel-block-tag");
        Assert.Multiple(() => {
            Assert.That(tag.QuerySelector("text")!.TextContent, Is.EqualTo("Yard Track 3 …"));
            Assert.That(tag.QuerySelector("title")!.TextContent, Is.EqualTo("Yard Track 3 East Lead"));
        });
    }

    [Test]
    public void Hidden_track_is_faint_and_dashed_and_still_glows_when_occupied() {
        var cut = Render(Panel("p", new PieceConfig("straight", 0, 0) { Block = "A", Hidden = true }, new PieceConfig("straight", 1, 0)));
        var hidden = Leg(Piece(cut, 0), "straight");
        var shown = Leg(Piece(cut, 1), "straight");
        Assert.Multiple(() => {
            Assert.That((hidden.GetAttribute("opacity"), hidden.GetAttribute("stroke-dasharray")), Is.EqualTo(("0.45", "7 5")));
            Assert.That((shown.GetAttribute("opacity"), shown.GetAttribute("stroke-dasharray")), Is.EqualTo(((string?)null, (string?)null)));
            Assert.That(Under(cut, 0).QuerySelector(".dcc-panel-glow"), Is.Not.Null);
        });
    }

    [Test] // the tag is text-coloured with panel-coloured words: dark on light, light on dark
    public void A_train_tag_follows_the_mode() {
        var tag = Render(Panel("p", new PieceConfig("straight", 0, 0) { Block = "A" })).Find(".dcc-panel-tag");
        Assert.That((tag.QuerySelector("rect")!.GetAttribute("fill"), tag.QuerySelector("text")!.GetAttribute("fill")),
            Is.EqualTo(("var(--dcc-text)", "var(--dcc-panel)")));
    }

    [Test]
    public void A_train_on_hidden_track_is_faded_and_says_so() {
        var cut = Render(Panel("p", new PieceConfig("straight", 0, 0) { Block = "A", Hidden = true }));
        Assert.Multiple(() => {
            Assert.That(cut.Find(".dcc-panel-tag").GetAttribute("opacity"), Is.EqualTo("0.5"));
            Assert.That(Piece(cut, 0).GetAttribute("aria-label"), Is.EqualTo("Block A, occupied, train 4472, on hidden track"));
        });
    }

    [Test]
    public void A_tick_marks_where_two_detected_blocks_meet() {
        _control.State = Railway([]) with { Config = Railway([]).Config with { Blocks = [new BlockConfig("A", ["s1"]), new BlockConfig("B", ["s2"])] } };
        var cut = Render(Panel("p", new PieceConfig("straight", 0, 0) { Block = "A" }, new PieceConfig("straight", 1, 0) { Block = "B" }));
        var ticks = cut.FindAll(".dcc-panel-tick");
        Assert.Multiple(() => {
            Assert.That(ticks, Has.Count.EqualTo(1));
            Assert.That(ticks[0].Closest("[data-piece]")!.GetAttribute("data-piece"), Is.EqualTo("0"), "drawn once, by the lower piece");
            Assert.That((ticks[0].GetAttribute("x1"), ticks[0].GetAttribute("y1"), ticks[0].GetAttribute("x2"), ticks[0].GetAttribute("y2")),
                Is.EqualTo(("48", "31", "48", "17")));
        });
    }

    [Test]
    public void A_tag_for_a_loco_is_a_button_that_drives_it() {
        _control.State = Railway([]) with { Config = Railway([]).Config with { Locos = [new LocoConfig("4472", 3, null)] } };
        string? driven = null;
        var cut = _ctx.Render<PanelView>(p => p.Add(c => c.Panel, Panel("p", new PieceConfig("straight", 0, 0) { Block = "A" }))
            .Add(c => c.OnTrain, (string loco) => driven = loco).AddCascadingValue(_session.State!));
        var tag = cut.Find(".dcc-panel-tag");
        Assert.Multiple(() => {
            Assert.That((tag.GetAttribute("role"), tag.GetAttribute("tabindex"), tag.GetAttribute("aria-label")), Is.EqualTo(("button", "0", "Drive 4472")));
            Assert.That(tag.QuerySelector(".dcc-panel-tag-hit")!.GetAttribute("height"), Is.EqualTo("44"));
        });
        tag.Click();
        Assert.That(driven, Is.EqualTo("4472"));
        driven = null;
        tag.KeyDown(new KeyboardEventArgs { Key = "Enter" });
        Assert.That(driven, Is.EqualTo("4472"));
    }

    [Test]
    public void A_tag_for_nothing_is_not_a_button() {
        string? driven = null;
        var cut = _ctx.Render<PanelView>(p => p.Add(c => c.Panel, Panel("p", new PieceConfig("straight", 0, 0) { Block = "A" }))
            .Add(c => c.OnTrain, (string loco) => driven = loco).AddCascadingValue(_session.State!));
        var tag = cut.Find(".dcc-panel-tag");
        Assert.Multiple(() => {
            Assert.That(tag.GetAttribute("role"), Is.Not.EqualTo("button"));
            Assert.That(tag.GetAttribute("aria-label"), Is.EqualTo("Train 4472, no loco to drive"));
            // deferred minor of the styling step 2 review: a tap on it reaches the track beneath, which shows its path
            Assert.That(tag.GetAttribute("pointer-events"), Is.EqualTo("none"));
        });
        tag.Click();
        Assert.That(driven, Is.Null);
    }

    [Test]
    public void The_train_tag_shows_once_on_the_middle_piece_of_its_block() {
        var cut = Render(Panel("p", new PieceConfig("straight", 0, 0), new PieceConfig("straight", 1, 0) { Block = "A" },
            new PieceConfig("straight", 2, 0) { Block = "A" }));

        var tags = cut.FindAll(".dcc-panel-tag");
        Assert.Multiple(() => {
            Assert.That(tags, Has.Count.EqualTo(1));
            Assert.That(tags[0].TextContent.Trim(), Is.EqualTo("4472"));
            Assert.That(tags[0].GetAttribute("data-tag-piece"), Is.EqualTo("2"), "of two pieces, the one at 2 / 2");
            Assert.That(tags[0].QuerySelector("rect")!.GetAttribute("x"), Is.EqualTo("94"), "centred on piece 2 (120), 52 wide");
            Assert.That(tags[0].QuerySelector("rect")!.GetAttribute("rx"), Is.EqualTo("4"));
            Assert.That(tags[0].QuerySelector("rect")!.GetAttribute("stroke"), Is.EqualTo("#F2B230"), "edged in the occupied colour");
            Assert.That(Piece(cut, 0).HasAttribute("aria-label"), Is.False, "plain track is not named");
        });
    }

    [Test]
    public void A_signal_says_its_aspect() {
        _control.State = Railway([]) with { Signals = [new SignalSnapshot("A-end", "uk", "Clear", false, true), new SignalSnapshot("B-end", "uk", null, false, true)] };
        var cut = Render(Panel("p", new PieceConfig("signal", 0, 0) { Signal = "A-end" }, new PieceConfig("signal", 1, 0) { Signal = "B-end" }));

        Assert.Multiple(() => {
            Assert.That(Piece(cut, 0).GetAttribute("aria-label"), Is.EqualTo("Signal A-end, Clear"));
            Assert.That(Piece(cut, 1).GetAttribute("aria-label"), Is.EqualTo("Signal B-end, not known"));
            Assert.That(Piece(cut, 1).QuerySelector(".dcc-panel-head")!.GetAttribute("fill"), Is.EqualTo("var(--dcc-panel)"), "not known is empty and grey: amber is for occupied");
        });
    }

    [Test]
    public async Task With_the_link_lost_every_piece_is_not_known() {
        _control.State = Railway([]) with { Signals = [new SignalSnapshot("A-end", "uk", "Clear", false, true)] };
        var cut = Render(Panel("p", new PieceConfig("turnout-left", 0, 0) { Turnout = "t1" }, new PieceConfig("straight", 1, 0) { Block = "A" },
            new PieceConfig("signal", 2, 0) { Signal = "A-end" }));

        await _control.RaiseAsync(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Faulted, "server unavailable"));

        cut.WaitForAssertion(() => Assert.Multiple(() => {
            Assert.That(Piece(cut, 0).GetAttribute("aria-label"), Is.EqualTo("Turnout t1, not known"));
            Assert.That(Leg(Piece(cut, 0), "through").GetAttribute("d"), Is.EqualTo("M44 24 L48 24"), "both legs broken past the points");
            Assert.That(Leg(Piece(cut, 0), "diverging").GetAttribute("d"), Is.EqualTo("M38.14 9.86 L48 0"));
            Assert.That(Piece(cut, 1).GetAttribute("aria-label"), Is.EqualTo("Block A, not known"));
            Assert.That(cut.FindAll(".dcc-panel-tag"), Is.Empty, "no tag the server cannot vouch for");
            Assert.That(Piece(cut, 2).GetAttribute("aria-label"), Is.EqualTo("Signal A-end, not known"));
        }), Wait);
    }

    [Test]
    public async Task A_tag_event_redraws_its_block() {
        var cut = Render(Panel("p", new PieceConfig("straight", 0, 0) { Block = "B" }));
        Assert.That(cut.FindAll(".dcc-panel-tag"), Is.Empty);

        _control.State = _control.State with { Blocks = [_control.State.Blocks[0], new BlockSnapshot("B", [], false) { Tag = "9F" }] };
        await _control.RaiseAsync(new BlockTagChanged("B", "9F"));

        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-panel-tag").TextContent.Trim(), Is.EqualTo("9F")), Wait);
    }

    [Test]
    public void Pieces_are_drawn_by_layer_then_list_order() {
        var cut = Render(Panel("p",
            new PieceConfig("building", 0, 0) { Layer = 1 },
            new PieceConfig("text", 0, 0) { Text = "x" },
            new PieceConfig("water", 0, 0) { Layer = 0 }));

        Assert.That(cut.FindAll("[data-piece]").Select(p => p.GetAttribute("data-piece")), Is.EqualTo(new[] { "1", "2", "0" }));
    }

    private IRenderedComponent<PanelView> Render(PanelConfig panel) =>
        _ctx.Render<PanelView>(p => p.Add(c => c.Panel, panel).AddCascadingValue(_session.State!));

    private static IElement Piece(IRenderedComponent<PanelView> cut, int index) => cut.Find($"[data-piece='{index}']");

    private static IElement Under(IRenderedComponent<PanelView> cut, int index) => cut.Find($"[data-under='{index}']");

    /// <summary>Whether <paramref name="a"/> comes before <paramref name="b"/> in the drawing: drawn under it.</summary>
    private static bool Before(IRenderedComponent<PanelView> cut, string a, string b) {
        var all = cut.FindAll($"{a}, {b}");
        return all.Count == 2 && all[0].Matches(a) && all[1].Matches(b);
    }

    private static IElement Leg(IElement piece, string kind) =>
        piece.QuerySelector($".dcc-panel-leg[data-leg='{kind}']") ?? throw new AssertionException($"no {kind} leg");
}
