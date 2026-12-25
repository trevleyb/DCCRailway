using AngleSharp.Dom;
using Bunit;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.Components.Panels;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Radzen;
using static DCCRailway.Web.Test.Panels.PanelFixtures;

namespace DCCRailway.Web.Test.Panels;

/// <summary>The plan's pieces other than plain track: links, signals, switches, lights and scenery, each as the prototype draws it.</summary>
[TestFixture]
public class PanelPiecesTests {
    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession _session = null!;

    [SetUp]
    public async Task SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _control = new FakeControl(WithLight(Railway([new PanelConfig("yard", 4, 3, []) { Name = "Yard" }]), true));
        _session = await Sessions.ReadyAsync(_ctx, _control);
    }

    [TearDown]
    public async Task TearDown() {
        await _session.DisposeAsync();
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    /// <summary>Eight steps, both ends, a track at 1, 3 and 5 (3 joining nothing).</summary>
    private static readonly TurntableConfig Tt = new("tt") {
        Steps = 8, Bays = [new TurntableBay(1) { Join = "A", Address = 1 }, new TurntableBay(3) { Address = 2 }, new TurntableBay(5) { Join = "A", Address = 3 }]
    };

    private static RailwaySnapshot WithLight(RailwaySnapshot s, bool? on) => s with {
        Config = s.Config with { Lights = [new LightConfig("yard-lamp", "sim", 40)], Turntables = [Tt] },
        Turntables = [new TurntableSnapshot("tt", 3)],
        Lights = [new LightSnapshot("yard-lamp", "sim", 40, on)],
    };

    [Test]
    public void A_link_shows_its_panels_name_as_a_button_and_opens_it() {
        string? opened = null;
        var cut = _ctx.Render<PanelView>(p => p.Add(c => c.Panel, new PanelConfig("main", 8, 3, [new PieceConfig("link", 1, 1) { Panel = "yard" }]))
            .Add(c => c.OnLink, (string id) => opened = id).AddCascadingValue(_session.State!));

        var piece = cut.Find("[data-piece='0']");
        var button = piece.QuerySelector(".dcc-panel-link-button")!;
        var rect = button.QuerySelector("rect")!;
        Assert.Multiple(() => {
            Assert.That(button.TextContent.Trim(), Is.EqualTo("Yard ›"));
            Assert.That(rect.GetAttribute("width"), Is.EqualTo("46"), "R11: the words' width in the plan's face, and 12");
            Assert.That((rect.GetAttribute("height"), rect.GetAttribute("rx")), Is.EqualTo(("26", "6")));
            Assert.That(double.Parse(rect.GetAttribute("x")!), Is.GreaterThan(93), "beyond the arrow's tip, at 93");
            Assert.That(piece.QuerySelector(".dcc-panel-arrow")!.GetAttribute("d"), Is.EqualTo("M72 59 L93 72 L72 85 Z"));
            Assert.That(piece.GetAttribute("aria-label"), Is.EqualTo("Go to panel Yard"));
        });
        piece.Click();
        Assert.That(opened, Is.EqualTo("yard"));
    }

    [Test]
    public void The_turntable_piece_draws_a_stub_per_step_with_a_track_at_its_angle() {
        var cut = Render(new PanelConfig("yard", 4, 3, [new PieceConfig("turntable", 0, 0) { Width = 3, Height = 3, Turntable = "tt" }]));

        var piece = cut.Find("[data-piece='0'].dcc-piece-turntable");
        var stubs = piece.QuerySelectorAll("line.dcc-tt-stub");
        Assert.That(stubs.Select(l => l.GetAttribute("data-step")), Is.EqualTo(new[] { "1", "3", "5" }));
        var three = stubs[1];
        double A(string name) => double.Parse(three.GetAttribute(name)!, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Multiple(() => {
            Assert.That(A("y1"), Is.EqualTo(72).And.EqualTo(A("y2")), "step 3 of 8 is at 90°: level with the centre");
            Assert.That((A("x1") > 72, A("x2")), Is.EqualTo((true, 144.0)), "from the pit out to the piece's east edge");
            Assert.That(three.ClassList, Does.Contain("dcc-tt-stub--loose"), "it joins nothing");
            Assert.That(piece.QuerySelectorAll("circle.dcc-tt-pit"), Has.Length.EqualTo(1));
            Assert.That(piece.QuerySelectorAll(".dcc-tt-bridge .dcc-tt-bridge-end"), Has.Length.EqualTo(2), "both ends");
            Assert.That(piece.QuerySelector(".dcc-tt-bridge")!.GetAttribute("transform"), Is.EqualTo("rotate(90 72 72)"), "at step 3");
        });
    }

    [Test]
    public void A_turned_turntable_piece_turns_its_steps_with_it() {
        var cut = Render(new PanelConfig("yard", 4, 3, [new PieceConfig("turntable", 0, 0) { Width = 3, Height = 3, Turntable = "tt", Rotation = 270 }]));

        var one = cut.FindAll("line.dcc-tt-stub").Single(l => l.GetAttribute("data-step") == "1");
        Assert.That((one.GetAttribute("x2"), one.GetAttribute("y2")), Is.EqualTo(("0", "72")), "step 1, turned 270°, points west");
        Assert.That(cut.Find(".dcc-tt-bridge").GetAttribute("transform"), Is.EqualTo("rotate(0 72 72)"), "step 3 (90°) turned 270° is at the top");
    }

    [Test]
    public void A_turntable_piece_naming_no_turntable_draws_a_plain_pit() {
        var cut = Render(new PanelConfig("yard", 4, 3, [new PieceConfig("turntable", 0, 0) { Width = 2, Height = 2, Turntable = "gone" }]));

        Assert.That(cut.FindAll("circle.dcc-tt-pit"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("line.dcc-tt-stub"), Is.Empty);
    }

    [Test]
    public void A_link_two_columns_from_the_edge_puts_its_button_beyond_the_arrow() {
        var cut = Render(new PanelConfig("main", 12, 5, [new PieceConfig("link", 10, 2) { Panel = "yard" }]));
        var rect = cut.Find(".dcc-panel-link-button rect");
        var (x, y, w) = (double.Parse(rect.GetAttribute("x")!), double.Parse(rect.GetAttribute("y")!), double.Parse(rect.GetAttribute("width")!));
        Assert.Multiple(() => {
            Assert.That(x, Is.GreaterThan(525), "R11: to the right of the arrow's tip at 525, as the prototype has it");
            Assert.That(x + w, Is.LessThanOrEqualTo(576), "inside the panel");
            Assert.That(y + 13, Is.EqualTo(120).Within(0.01), "on the arrow's row, not over the track above");
        });
    }

    [Test]
    public void A_link_in_the_last_column_still_puts_its_button_beyond_the_arrow_and_the_drawing_grows_to_hold_it() {
        var cut = Render(new PanelConfig("main", 4, 3, [new PieceConfig("link", 3, 1) { Panel = "yard" }]));
        var rect = cut.Find(".dcc-panel-link-button rect");
        var (x, y, w) = (double.Parse(rect.GetAttribute("x")!), double.Parse(rect.GetAttribute("y")!), double.Parse(rect.GetAttribute("width")!));
        var box = cut.Find("svg.dcc-panel").GetAttribute("viewBox")!.Split(' ').Select(double.Parse).ToArray();
        Assert.Multiple(() => {
            Assert.That(x, Is.GreaterThan(189), "R13: to the right of the arrow's tip at 189, never above the track");
            Assert.That(y + 13, Is.EqualTo(72).Within(0.01), "on the arrow's row");
            Assert.That(box[0] + box[2], Is.GreaterThanOrEqualTo(x + w), "the drawing is wide enough for the button");
            Assert.That((box[0], box[1], box[3]), Is.EqualTo((0.0, 0.0, 144.0)), "it grows only to the right");
        });
    }

    [Test]
    public void A_small_drawing_keeps_its_grid_so_an_icon_of_a_link_is_its_arrow() {
        var cut = _ctx.Render<PanelView>(p => p.Add(c => c.Panel, new PanelConfig("icon", 1, 1, [new PieceConfig("link", 0, 0) { Panel = "yard" }]))
            .Add(c => c.Small, true).AddCascadingValue(_session.State!));
        Assert.Multiple(() => {
            Assert.That(cut.Find("svg.dcc-panel").GetAttribute("viewBox"), Is.EqualTo("0 0 48 48"));
            Assert.That(cut.FindAll(".dcc-panel-link-button"), Is.Empty, "no sliver of a button at the edge");
            Assert.That(cut.FindAll(".dcc-panel-arrow"), Has.Count.EqualTo(1));
        });
    }

    [TestCase("Stop", "#D42F1E")]
    [TestCase("Danger", "#D42F1E")]
    [TestCase("Approach", "#F5C542")]
    [TestCase("Restricted", "#F5C542")]
    [TestCase("Clear", "#1F9D55")]
    [TestCase("Proceed", "#1F9D55")]
    [TestCase("Shunt", "var(--dcc-text)")]
    public void A_signal_head_takes_its_aspects_colour(string aspect, string colour) {
        _control.State = _control.State with { Signals = [new SignalSnapshot("A-end", "uk", aspect, false, true)] };
        var cut = Render(Panel("p", new PieceConfig("signal", 0, 0) { Signal = "A-end" }));
        var head = cut.Find(".dcc-panel-head");
        Assert.Multiple(() => {
            Assert.That(head.GetAttribute("fill"), Is.EqualTo(colour));
            Assert.That(head.GetAttribute("r"), Is.EqualTo("7"), "R11: the concept's lamp");
            Assert.That(cut.Find("[data-piece='0']").GetAttribute("aria-label"), Is.EqualTo($"Signal A-end, {aspect}"));
        });
    }

    [Test]
    public void A_signals_name_sits_just_right_of_its_lamp_however_it_is_turned() {
        _control.State = _control.State with { Signals = [new SignalSnapshot("A-end", "uk", "Clear", false, true)],
            Config = _control.State.Config with { Signals = [new MastConfig("A-end", "uk", [])] } };
        var cut = Render(new PanelConfig("p", 6, 3, [new PieceConfig("signal", 3, 0) { Signal = "A-end", Rotation = 90 }]));
        var text = cut.Find(".dcc-panel-label text");
        Assert.Multiple(() => {
            Assert.That(text.TextContent, Is.EqualTo("A-end"));
            Assert.That((text.GetAttribute("x"), text.GetAttribute("y")), Is.EqualTo(("188", "24")),
                "R11: turned a quarter, the lamp is at (177, 24); its name 4 past its edge, level with it, as the concept's \"120A Stop\"");
            Assert.That(text.GetAttribute("font-weight"), Is.EqualTo("700"));
        });
    }

    [Test]
    public void Turned_so_its_post_runs_right_a_signals_name_goes_left_of_its_lamp() {
        _control.State = _control.State with { Signals = [new SignalSnapshot("A-end", "uk", "Clear", false, true)],
            Config = _control.State.Config with { Signals = [new MastConfig("A-end", "uk", [])] } };
        var cut = Render(new PanelConfig("p", 6, 3, [new PieceConfig("signal", 3, 0) { Signal = "A-end", Rotation = 270 }]));
        var text = cut.Find(".dcc-panel-label text");
        Assert.That((text.GetAttribute("x"), text.GetAttribute("y"), text.GetAttribute("text-anchor")), Is.EqualTo(("148", "24", "end")),
            "R13: the lamp at (159, 24), the post running right from it: the name 4 left of the lamp, off the post");
    }

    [Test]
    public void A_signal_not_known_is_grey_and_dashed() {
        _control.State = _control.State with { Signals = [new SignalSnapshot("A-end", "uk", null, false, true)] };
        var head = Render(Panel("p", new PieceConfig("signal", 0, 0) { Signal = "A-end" })).Find(".dcc-panel-head");
        Assert.That((head.GetAttribute("fill"), head.GetAttribute("stroke"), head.GetAttribute("stroke-dasharray")),
            Is.EqualTo(("var(--dcc-panel)", "#7A8697", "3 3")));
    }

    [Test]
    public void A_switch_turns_its_light_on() {
        _control.State = WithLight(_control.State, false);
        var cut = Render(Panel("p", new PieceConfig("switch", 0, 0) { Light = "yard-lamp" }));
        var piece = cut.Find("[data-piece='0']");
        Assert.Multiple(() => {
            Assert.That(piece.GetAttribute("aria-label"), Is.EqualTo("Switch yard-lamp, off"));
            Assert.That(piece.QuerySelector(".dcc-panel-switch")!.GetAttribute("fill"), Is.EqualTo("#7A8697"));
            Assert.That(piece.QuerySelector(".dcc-panel-knob")!.GetAttribute("cx"), Is.EqualTo("17"), "the knob to the left");
        });
        piece.Click();
        cut.WaitForAssertion(() => Assert.That(_control.Calls.Select(c => (c.Method, c.Args)),
            Is.EqualTo(new[] { ("SetLightAsync", new object?[] { "yard-lamp", true }) })), TimeSpan.FromSeconds(5));
    }

    [Test]
    public void A_switch_that_is_on_is_filled_with_its_knob_to_the_right() {
        var piece = Render(Panel("p", new PieceConfig("switch", 0, 0) { Light = "yard-lamp" })).Find("[data-piece='0']");
        Assert.Multiple(() => {
            Assert.That(piece.QuerySelector(".dcc-panel-switch")!.GetAttribute("fill"), Is.EqualTo("var(--dcc-accent)"));
            Assert.That(piece.QuerySelector(".dcc-panel-knob")!.GetAttribute("cx"), Is.EqualTo("31"));
        });
    }

    [TestCase(true, "#1F9D55", "on")]
    [TestCase(false, "#D42F1E", "off")]
    [TestCase(null, "var(--dcc-panel)", "not known")]
    public void A_light_piece_is_green_on_red_off_grey_not_known(bool? on, string fill, string words) {
        _control.State = WithLight(_control.State, on);
        var cut = Render(Panel("p", new PieceConfig("light", 0, 0) { Light = "yard-lamp" }));
        var piece = cut.Find("[data-piece='0']");
        Assert.Multiple(() => {
            Assert.That(piece.QuerySelector(".dcc-panel-lamp")!.GetAttribute("fill"), Is.EqualTo(fill));
            Assert.That(piece.GetAttribute("aria-label"), Is.EqualTo($"Light yard-lamp, {words}"));
            Assert.That(piece.GetAttribute("role"), Is.EqualTo("img"), "not a control");
        });
    }

    [TestCase("tree")]
    [TestCase("building")]
    [TestCase("platform")]
    [TestCase("water")]
    [TestCase("text")]
    public void Scenery_draws_every_type(string type) {
        var cut = Render(Panel("p", new PieceConfig(type, 0, 0) { Text = type == "text" || type == "platform" ? "Up" : null }));
        var piece = cut.Find(".dcc-panel-piece[data-piece='0']");
        Assert.That(piece.Children, Is.Not.Empty);
        if (type == "platform") Assert.That(piece.TextContent.Trim(), Is.EqualTo("UP"));
    }

    [Test]
    public void Every_type_is_drawn() {
        var pieces = PieceTypes.All.Select((type, i) => new PieceConfig(type, i % 6, i / 6) {
            Turnout = PieceTypes.Turnouts.Contains(type) ? "t1" : null, Turnout2 = PieceTypes.TwoTurnouts.Contains(type) ? "t2" : null,
            Panel = type == PieceTypes.Link ? "yard" : null, Signal = type == PieceTypes.Signal ? "A-end" : null,
            Light = type is PieceTypes.Switch or PieceTypes.Light ? "yard-lamp" : null, Route = type == PieceTypes.Route ? "r1" : null,
            Text = type == PieceTypes.Text ? "x" : null
        }).ToArray();
        var cut = Render(new PanelConfig("p", 6, 5, pieces));
        Assert.That(cut.FindAll("[data-piece]").Select(p => int.Parse(p.GetAttribute("data-piece")!)).Order(),
            Is.EqualTo(Enumerable.Range(0, pieces.Length)));
    }

    private IRenderedComponent<PanelView> Render(PanelConfig panel) =>
        _ctx.Render<PanelView>(p => p.Add(c => c.Panel, panel).AddCascadingValue(_session.State!));
}
