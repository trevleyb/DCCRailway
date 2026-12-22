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
            Assert.That(svg.GetAttribute("style"), Does.Contain("min-width: 80px"), "40 px a column at the least");
            Assert.That(svg.GetAttribute("style"), Does.Contain("max-width: 144px"), "72 px a column at the most");
        });
    }

    [Test]
    public void A_closed_turnout_draws_its_through_leg_and_dims_the_other() {
        var cut = Render(Panel("p", new PieceConfig("turnout-left", 1, 1) { Turnout = "t1", Line = "main" }));

        var piece = Piece(cut, 0);
        Assert.Multiple(() => {
            Assert.That(Leg(piece, "through").GetAttribute("opacity"), Is.Null);
            Assert.That(Leg(piece, "through").GetAttribute("stroke"), Is.EqualTo("var(--dcc-plan-other, #4F8F00)"));
            Assert.That(Leg(piece, "through").GetAttribute("stroke-width"), Is.EqualTo("6"));
            Assert.That(Leg(piece, "diverging").GetAttribute("opacity"), Is.EqualTo("0.3"));
            Assert.That(Leg(piece, "straight").GetAttribute("opacity"), Is.Null);
            Assert.That(piece.GetAttribute("aria-label"), Is.EqualTo("Turnout t1, closed"));
            Assert.That(piece.QuerySelector("title")!.TextContent, Is.EqualTo("Turnout t1, closed"));
        });
    }

    [Test]
    public void A_thrown_turnout_is_tinted_and_draws_its_diverging_leg() {
        var cut = Render(Panel("p", new PieceConfig("turnout-right", 1, 1) { Turnout = "t2" }));

        var piece = Piece(cut, 0);
        Assert.Multiple(() => {
            Assert.That(Leg(piece, "diverging").GetAttribute("opacity"), Is.Null);
            Assert.That(Leg(piece, "through").GetAttribute("opacity"), Is.EqualTo("0.3"));
            Assert.That(piece.GetAttribute("aria-label"), Is.EqualTo("Turnout t2, thrown"));
        });
    }

    [Test]
    public void A_closed_turnouts_diverging_leg_stops_short_of_the_junction() {
        var piece = Piece(Render(Panel("p", new PieceConfig("turnout-left", 1, 1) { Turnout = "t1" })), 0);
        Assert.Multiple(() => {
            Assert.That((Leg(piece, "diverging").GetAttribute("x1"), Leg(piece, "diverging").GetAttribute("y1")), Is.EqualTo(("81.9", "62.1")));
            Assert.That((Leg(piece, "through").GetAttribute("x1"), Leg(piece, "through").GetAttribute("y1")), Is.EqualTo(("72", "72")));
            Assert.That((Leg(piece, "straight").GetAttribute("x1"), Leg(piece, "straight").GetAttribute("y1")), Is.EqualTo(("72", "72")));
        });
    }

    [Test]
    public void A_thrown_turnouts_through_leg_stops_short() {
        var piece = Piece(Render(Panel("p", new PieceConfig("turnout-right", 1, 1) { Turnout = "t2" })), 0);
        Assert.Multiple(() => {
            Assert.That(Leg(piece, "through").GetAttribute("x1"), Is.EqualTo("86"));
            Assert.That(Leg(piece, "diverging").GetAttribute("x1"), Is.EqualTo("72"));
        });
    }

    [Test]
    public void A_turnout_has_no_disc_or_letter() =>
        Assert.That(Render(Panel("p", new PieceConfig("turnout-left", 1, 1) { Turnout = "t1" })).FindAll(".dcc-panel-disc, .dcc-panel-letter"), Is.Empty);

    [Test]
    public void A_turnouts_number_sits_in_a_panel_circle_off_the_turnout() {
        var number = Piece(Render(Panel("p", new PieceConfig("turnout-left", 1, 1) { Turnout = "t1" })), 0).QuerySelector(".dcc-turnout-number")!;
        var circle = number.QuerySelector("circle.dcc-turnout-number-ring")!;
        Assert.Multiple(() => {
            Assert.That((circle.GetAttribute("cx"), circle.GetAttribute("cy"), circle.GetAttribute("r")), Is.EqualTo(("72", "92", "13")));
            Assert.That(circle.GetAttribute("fill"), Is.EqualTo("var(--dcc-panel)"), "the panel's colour, light or dark");
            Assert.That(number.QuerySelector("text")!.GetAttribute("fill"), Is.EqualTo("var(--dcc-text)"));
            Assert.That((circle.GetAttribute("stroke"), circle.GetAttribute("stroke-width")), Is.EqualTo(("#7A8697", "1.5")));
            Assert.That(number.QuerySelector("text")!.TextContent, Is.EqualTo("t1"));
            // r 22: a tap meant for the next row's track (60 units away) no longer throws this turnout (r 27 reached almost to it)
            Assert.That(number.QuerySelector("circle.dcc-turnout-number-hit")!.GetAttribute("r"), Is.EqualTo("22"));
        });
    }

    [Test]
    public void A_thrown_turnouts_number_has_a_dark_border() {
        var circle = Piece(Render(Panel("p", new PieceConfig("turnout-right", 1, 1) { Turnout = "t2" })), 0).QuerySelector("circle.dcc-turnout-number-ring")!;
        Assert.That((circle.GetAttribute("stroke"), circle.GetAttribute("stroke-width")), Is.EqualTo(("var(--dcc-text)", "2.5")));
    }

    [Test]
    public void Numbers_off_draws_no_number_but_the_turnout_still_taps() {
        var cut = _ctx.Render<PanelView>(p => p.Add(c => c.Panel, Panel("p", new PieceConfig("turnout-left", 1, 1) { Turnout = "t1" }))
            .Add(c => c.Numbers, false).AddCascadingValue(_session.State!));
        Assert.Multiple(() => {
            Assert.That(cut.FindAll(".dcc-turnout-number"), Is.Empty);
            Assert.That(Piece(cut, 0).GetAttribute("role"), Is.EqualTo("button"));
        });
    }

    [Test]
    public void Unset_leg_hide_and_show_follow_the_display() {
        var turnout = Panel("p", new PieceConfig("turnout-left", 1, 1) { Turnout = "t1" });

        _control.State = Railway([], new DisplayConfig { UnsetLeg = "hide" });
        var hidden = Render(turnout);
        Assert.That(Piece(hidden, 0).QuerySelectorAll("[data-leg='diverging']"), Is.Empty);

        _control.State = Railway([], new DisplayConfig { UnsetLeg = "show" });
        var shown = Render(turnout);
        Assert.That(Leg(Piece(shown, 0), "diverging").GetAttribute("opacity"), Is.Null);
    }

    [Test]
    public void An_occupied_block_glows_behind_its_track() {
        var cut = Render(Panel("p", new PieceConfig("straight", 0, 0) { Block = "A" }, new PieceConfig("straight", 1, 0) { Block = "B" }));

        var occupied = Piece(cut, 0);
        var glow = occupied.QuerySelector(".dcc-panel-glow")!;
        var lines = occupied.QuerySelectorAll("line").ToList();
        Assert.Multiple(() => {
            Assert.That(glow.GetAttribute("stroke"), Is.EqualTo("#F2B230"), "amber: a detector sees a train");
            Assert.That(glow.GetAttribute("opacity"), Is.EqualTo("0.45"));
            Assert.That(glow.GetAttribute("stroke-width"), Is.EqualTo("14"), "the track's 4 and 10 more");
            Assert.That(lines.IndexOf(glow), Is.LessThan(lines.IndexOf(Leg(occupied, "straight"))), "drawn behind the track");
            Assert.That(occupied.GetAttribute("aria-label"), Is.EqualTo("Block A, occupied, train 4472"));
            Assert.That(Piece(cut, 1).QuerySelectorAll(".dcc-panel-glow"), Is.Empty, "a clear block has no glow");
            Assert.That(Piece(cut, 1).GetAttribute("aria-label"), Is.EqualTo("Block B, clear"));
        });
    }

    [Test]
    public void Outline_occupancy_draws_the_surface_gap() {
        _control.State = Railway([], new DisplayConfig { OccupiedStyle = "outline" });
        var cut = Render(Panel("p", new PieceConfig("straight", 0, 0) { Block = "A" }));

        var gap = Piece(cut, 0).QuerySelector(".dcc-panel-gap")!;
        Assert.Multiple(() => {
            Assert.That(gap.GetAttribute("stroke"), Is.EqualTo("var(--dcc-panel)"));
            Assert.That(gap.GetAttribute("stroke-width"), Is.EqualTo("8"));
        });
    }

    [Test]
    public void An_unknown_block_glows_grey_and_says_not_known() { // amber means occupied
        _control.State = Railway([]) with { Blocks = [new BlockSnapshot("A", [], null)] };
        var cut = Render(Panel("p", new PieceConfig("straight", 0, 0) { Block = "A" }));

        var glow = Piece(cut, 0).QuerySelector(".dcc-panel-glow")!;
        Assert.Multiple(() => {
            Assert.That(glow.GetAttribute("stroke"), Is.EqualTo("#7A8697"));
            Assert.That(glow.GetAttribute("opacity"), Is.EqualTo("0.35"));
            Assert.That(Piece(cut, 0).GetAttribute("aria-label"), Is.EqualTo("Block A, not known"));
        });
    }

    [Test]
    public void Hidden_track_and_tunnels_are_dashed_and_faint_and_nothing_else_is() {
        var cut = Render(Panel("p",
            new PieceConfig("straight", 0, 0) { Hidden = true, Block = "A" },
            new PieceConfig("straight", 1, 0) { Style = "tunnel" },
            new PieceConfig("turnout-left", 2, 0) { Turnout = "t1" },
            new PieceConfig("straight", 3, 0) { Style = "arrow", BorderColor = "#000000" },
            new PieceConfig("rectangle", 0, 2) { Width = 2 }));

        var dashed = cut.FindAll("[stroke-dasharray]");
        Assert.Multiple(() => {
            Assert.That(dashed, Has.Count.EqualTo(4), "the hidden straight's two legs and the tunnel's, and nothing else");
            Assert.That(dashed.Select(d => d.Closest("[data-piece]")!.GetAttribute("data-piece")).Distinct(), Is.EquivalentTo(new[] { "0", "1" }));
            Assert.That(dashed.Select(d => d.GetAttribute("stroke-dasharray")), Is.All.EqualTo("7 5"));
            Assert.That(dashed.Select(d => d.GetAttribute("opacity")), Is.All.EqualTo("0.55"));
            Assert.That(Piece(cut, 1).QuerySelectorAll(".dcc-panel-portal"), Has.Length.EqualTo(2), "a tunnel keeps its portals");
            Assert.That(Piece(cut, 1).QuerySelectorAll(".dcc-panel-portal").Select(l => l.GetAttribute("opacity")), Is.All.Null, "at full strength");
        });
    }

    [Test] // the tag is text-coloured with panel-coloured words: dark on light, light on dark
    public void A_train_tag_follows_the_mode() {
        var tag = Render(Panel("p", new PieceConfig("straight", 0, 0) { Block = "A" })).Find(".dcc-panel-tag");
        Assert.That((tag.QuerySelector("rect")!.GetAttribute("fill"), tag.QuerySelector("text")!.GetAttribute("fill")),
            Is.EqualTo(("var(--dcc-text)", "var(--dcc-panel)")));
    }

    [Test]
    public void A_train_in_a_tunnel_is_faded_and_says_so() {
        var cut = Render(Panel("p", new PieceConfig("straight", 0, 0) { Block = "A", Style = "tunnel" }));
        Assert.Multiple(() => {
            Assert.That(cut.Find(".dcc-panel-tag").GetAttribute("opacity"), Is.EqualTo("0.5"));
            Assert.That(Piece(cut, 0).GetAttribute("aria-label"), Is.EqualTo("Block A, occupied, train 4472, in a tunnel"));
        });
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
    public void The_train_tag_shows_once_on_the_first_piece_of_its_block() {
        var cut = Render(Panel("p", new PieceConfig("straight", 0, 0), new PieceConfig("straight", 1, 0) { Block = "A" },
            new PieceConfig("straight", 2, 0) { Block = "A" }));

        var tags = cut.FindAll(".dcc-panel-tag");
        Assert.Multiple(() => {
            Assert.That(tags, Has.Count.EqualTo(1));
            Assert.That(tags[0].TextContent.Trim(), Is.EqualTo("4472"));
            Assert.That(tags[0].GetAttribute("data-tag-piece"), Is.EqualTo("1"));
            Assert.That(tags[0].QuerySelector("rect")!.GetAttribute("x"), Is.EqualTo("46"), "centred on piece 1 (72), 52 wide");
            Assert.That(Piece(cut, 0).HasAttribute("aria-label"), Is.False, "plain track is not named");
        });
    }

    [Test]
    public void Scenery_is_drawn_as_stored() {
        var cut = Render(new PanelConfig("p", 8, 4, [
            new PieceConfig("label", 0, 0) { Text = "12", Fill = "#FFFFFF" },
            new PieceConfig("text", 1, 0) { Width = 3, Text = "Chelsea", Align = "right", Bold = true, Size = 20, Color = "#941100" },
            new PieceConfig("rectangle", 0, 1) { Width = 2, Radius = 4, Fill = "#EEEEEE" },
            new PieceConfig("circle", 2, 1),
            new PieceConfig("line", 3, 1) { Rotation = 90 },
            new PieceConfig("text", 0, 3) { Width = 2, Text = "a b c d e f g h i j", Wrap = true }
        ]));

        Assert.Multiple(() => {
            Assert.That(Piece(cut, 0).QuerySelector("circle")!.GetAttribute("fill"), Is.EqualTo("#FFFFFF"));
            Assert.That(Piece(cut, 0).QuerySelector("text")!.TextContent, Is.EqualTo("12"));
            var text = Piece(cut, 1).QuerySelector("text")!;
            Assert.That(text.TextContent, Is.EqualTo("Chelsea"));
            Assert.That(text.GetAttribute("text-anchor"), Is.EqualTo("end"));
            Assert.That(text.GetAttribute("font-weight"), Is.EqualTo("bold"));
            Assert.That(text.GetAttribute("font-size"), Is.EqualTo("20"));
            Assert.That(text.GetAttribute("fill"), Is.EqualTo("#941100"));
            Assert.That(Piece(cut, 2).QuerySelector("rect")!.GetAttribute("rx"), Is.EqualTo("4"));
            Assert.That(Piece(cut, 2).QuerySelector("rect")!.GetAttribute("width"), Is.EqualTo("96"));
            Assert.That(Piece(cut, 3).QuerySelector("ellipse"), Is.Not.Null);
            Assert.That(Piece(cut, 4).QuerySelector("line")!.GetAttribute("transform"), Is.EqualTo("rotate(90 168 72)"));
            Assert.That(Piece(cut, 5).QuerySelectorAll("tspan").Count, Is.GreaterThan(1), "wrapped to the piece's width");
            Assert.That(cut.FindAll("text").Select(t => double.Parse(t.GetAttribute("font-size")!)), Is.All.GreaterThanOrEqualTo(16),
                "text is 13 px or more at the narrowest scale (40 px a 48-unit column)");
        });
    }

    [Test]
    public void A_signal_says_its_aspect() {
        _control.State = Railway([]) with { Signals = [new SignalSnapshot("A-end", "uk", "Clear", false, true), new SignalSnapshot("B-end", "uk", null, false, true)] };
        var cut = Render(Panel("p", new PieceConfig("signal", 0, 0) { Signal = "A-end" }, new PieceConfig("signal", 1, 0) { Signal = "B-end" }));

        Assert.Multiple(() => {
            Assert.That(Piece(cut, 0).GetAttribute("aria-label"), Is.EqualTo("Signal A-end, Clear"));
            Assert.That(Piece(cut, 1).GetAttribute("aria-label"), Is.EqualTo("Signal B-end, not known"));
            Assert.That(Piece(cut, 1).QuerySelector(".dcc-panel-head")!.GetAttribute("fill"), Is.EqualTo("var(--dcc-panel-2)"), "not known is grey: amber is for occupied");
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
            Assert.That(Leg(Piece(cut, 0), "through").GetAttribute("x1"), Is.EqualTo("38"), "both legs stop short");
            Assert.That(Leg(Piece(cut, 0), "diverging").GetAttribute("x1"), Is.EqualTo("33.9"));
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
            new PieceConfig("rectangle", 0, 0) { Layer = 1 },
            new PieceConfig("text", 0, 0) { Text = "x" },
            new PieceConfig("circle", 0, 0) { Layer = 0 }));

        Assert.That(cut.FindAll("[data-piece]").Select(p => p.GetAttribute("data-piece")), Is.EqualTo(new[] { "1", "2", "0" }));
    }

    private IRenderedComponent<PanelView> Render(PanelConfig panel) =>
        _ctx.Render<PanelView>(p => p.Add(c => c.Panel, panel).AddCascadingValue(_session.State!));

    private static IElement Piece(IRenderedComponent<PanelView> cut, int index) => cut.Find($"[data-piece='{index}']");

    private static IElement Leg(IElement piece, string kind) =>
        piece.QuerySelector($".dcc-panel-leg[data-leg='{kind}']") ?? throw new AssertionException($"no {kind} leg");
}
