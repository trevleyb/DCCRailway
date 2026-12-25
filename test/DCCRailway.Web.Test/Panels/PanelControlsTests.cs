using AngleSharp.Dom;
using Bunit;
using DCCRailway.Common.Types;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;
using DCCRailway.Web.Components.Panels;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Radzen;
using static DCCRailway.Web.Test.Panels.PanelFixtures;

namespace DCCRailway.Web.Test.Panels;

/// <summary>A panel's buttons, route buttons, links and painted track as controls.</summary>
[TestFixture]
public class PanelControlsTests {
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
    public void The_plan_says_the_styles_words() {
        SetWords(new StyleWords { Turnout = "main-turnout", Block = "busy-empty", Light = "lit-dark", Sensor = "high-low", NotKnown = "question" });
        var cut = _ctx.Render<PanelView>(p => p.Add(c => c.Panel, Panel("p",
                new PieceConfig("turnout-right", 0, 0) { Turnout = "t1" },
                new PieceConfig("straight", 1, 0) { Block = "B" },
                new PieceConfig("light", 2, 0) { Light = "lt1" },
                new PieceConfig("light", 3, 0) { Sensor = "s1" },
                new PieceConfig("switch", 4, 0) { Light = "lt1" },
                new PieceConfig("turnout-right", 5, 0) { Turnout = "tx" }))
            .AddCascadingValue(_session.State!).AddCascadingValue(_words!));
        Assert.That(Enumerable.Range(0, 6).Select(i => cut.Find($"[data-piece='{i}']").GetAttribute("aria-label") ?? cut.Find($"[data-piece='{i}'] [aria-label]").GetAttribute("aria-label")),
            Is.EqualTo(new[] { "Turnout t1, main", "Block B, empty", "Light lt1, ?", "Sensor s1, ?", "Switch lt1, ?", "Turnout tx, ?" }));
    }

    [Test]
    public async Task A_sensor_lamp_takes_the_block_colours_when_it_reads_occupied_and_free() {
        var s = _control.State;
        _control.State = s with {
            Config = s.Config with { Sensors = [new SensorConfig("s1", "sim", 1, null), new SensorConfig("s2", "sim", 2, null) { Words = "on-off" }] },
            Sensors = [new SensorSnapshot("s1", "sim", "1", "occupancy", true, false), new SensorSnapshot("s2", "sim", "2", "occupancy", true, false)],
        };
        await _control.RaiseAsync(new DCCRailway.Service.Config.ConfigChanged(new HashSet<string> { "sensors" }, []));
        var cut = Render(Panel("p", new PieceConfig("light", 0, 0) { Sensor = "s1" }, new PieceConfig("light", 1, 0) { Sensor = "s2" }));
        cut.WaitForAssertion(() => Assert.That(Piece(cut, 1).GetAttribute("aria-label"), Does.Not.EndWith("not known")), TimeSpan.FromSeconds(5));
        Assert.Multiple(() => {
            Assert.That(Piece(cut, 0).GetAttribute("aria-label"), Is.EqualTo("Sensor s1, occupied"));
            Assert.That(Piece(cut, 0).QuerySelector("circle")!.GetAttribute("fill"), Is.EqualTo("var(--dcc-amber)"), "amber: occupied");
            Assert.That(Piece(cut, 1).GetAttribute("aria-label"), Is.EqualTo("Sensor s2, on"));
            Assert.That(Piece(cut, 1).QuerySelector("circle")!.GetAttribute("fill"), Is.EqualTo("#1F9D55"), "its own On / Off: green");
        });
    }

    private DCCRailway.Web.State.StateWords? _words;

    private void SetWords(StyleWords words) => _words = DCCRailway.Web.State.StateWords.Of(Styles.Default with { Id = "mine", Words = words });

    [Test]
    public void A_button_shows_on_off_and_not_known_from_its_turnouts() {
        var cut = Render(Panel("p",
            new PieceConfig("button", 0, 0) { Name = "go", Turnouts = [new("t1") { WhenOn = "closed" }, new("t2") { WhenOn = "thrown" }] },
            new PieceConfig("button", 1, 0) { Name = "stop", Turnouts = [new("t1") { WhenOn = "thrown" }] },
            new PieceConfig("button", 2, 0) { Name = "gone", Turnouts = [new("tx") { WhenOn = "thrown" }] }));

        Assert.Multiple(() => {
            Assert.That(Piece(cut, 0).GetAttribute("aria-label"), Is.EqualTo("Button go, on"));
            Assert.That(Piece(cut, 0).GetAttribute("role"), Is.EqualTo("button"));
            Assert.That(Piece(cut, 0).QuerySelector(".dcc-panel-dot")!.ClassList, Does.Contain("dcc-panel-lit"), "its dot lit in the accent");
            Assert.That(Piece(cut, 0).QuerySelector(".dcc-panel-dot")!.GetAttribute("fill"), Is.EqualTo("var(--dcc-accent)"));
            Assert.That(Piece(cut, 0).QuerySelector(".dcc-panel-lamp")!.GetAttribute("r"), Is.EqualTo("10")) /* smaller, over its caption (2026-12-26) */;
            Assert.That(Piece(cut, 1).GetAttribute("aria-label"), Is.EqualTo("Button stop, off"));
            Assert.That(Piece(cut, 1).QuerySelector(".dcc-panel-dot")!.GetAttribute("fill"), Is.EqualTo("var(--dcc-btn-edge)"));
            Assert.That(Piece(cut, 2).GetAttribute("aria-label"), Is.EqualTo("Button gone, not known"));
            Assert.That(Piece(cut, 2).QuerySelector(".dcc-panel-dot"), Is.Null, "no dot when not known");
            Assert.That(Piece(cut, 2).QuerySelector(".dcc-panel-lamp")!.GetAttribute("stroke-dasharray"), Is.EqualTo("3 3"));
        });
    }

    [Test]
    public void Pressing_an_off_button_sends_its_on_plan_in_order() {
        var cut = Render(Panel("p",
            new PieceConfig("button", 0, 0) { Name = "go", Turnouts = [new("t2") { WhenOn = "closed", WhenOff = "thrown" }, new("t1") { WhenOn = "thrown" }] }));
        Assert.That(Piece(cut, 0).GetAttribute("aria-label"), Is.EqualTo("Button go, off"));

        Piece(cut, 0).Click();

        cut.WaitForAssertion(() => Assert.That(_control.Calls.Select(c => (c.Method, c.Args)), Is.EqualTo(new[] {
            ("SetTurnoutAsync", new object?[] { "t2", DCCTurnoutState.Closed }),
            ("SetTurnoutAsync", new object?[] { "t1", DCCTurnoutState.Thrown })
        })), Wait);
    }

    [Test]
    public void Pressing_an_on_button_sends_its_off_plan() {
        var cut = Render(Panel("p", new PieceConfig("button", 0, 0) { Name = "go", Turnouts = [new("t1") { WhenOn = "closed", WhenOff = "thrown" }] }));

        Piece(cut, 0).Click();

        cut.WaitForAssertion(() => Assert.That(_control.Calls.Single().Args, Is.EqualTo(new object?[] { "t1", DCCTurnoutState.Thrown })), Wait);
    }

    [Test]
    public void A_button_whose_send_fails_says_so_and_stops() {
        _control.OnCall = _ => throw new InvalidOperationException("no turnout called 't2'");
        var cut = Render(Panel("p",
            new PieceConfig("button", 0, 0) { Name = "go", Turnouts = [new("t2") { WhenOn = "closed" }, new("t1") { WhenOn = "thrown" }] }));

        Piece(cut, 0).Click();

        cut.WaitForAssertion(() => Assert.That(Notifications(), Has.Count.EqualTo(1)), Wait);
        Assert.Multiple(() => {
            Assert.That(_control.Calls, Has.Count.EqualTo(1), "the rest is not sent");
            Assert.That(Notifications()[0].Summary, Is.EqualTo("Button go"));
            Assert.That(Notifications()[0].Detail, Is.EqualTo("no turnout called 't2'"));
            Assert.That(Piece(cut, 0).GetAttribute("aria-label"), Is.EqualTo("Button go, off"));
        });
    }

    [TestCase("button")]
    [TestCase("route")]
    public async Task A_refusal_after_the_panel_is_gone_is_not_an_unhandled_error(string type) {
        var answer = new TaskCompletionSource();
        _control.OnCall = _ => answer.Task;
        var piece = type == "button"
            ? new PieceConfig("button", 0, 0) { Name = "go", Turnouts = [new("t1") { WhenOn = "thrown" }] }
            : new PieceConfig("route", 0, 0) { Route = "r1" };
        var cut = Render(Panel("p", piece));
        _control.State = type == "route" ? Railway([], route: RouteState.Inactive) : _control.State;
        cut.Render();
        Piece(cut, 0).Click();
        Assert.That(() => _control.Calls, Has.Count.EqualTo(1).After(5000, 10));

        await _ctx.DisposeComponentsAsync(); // the user went to another panel
        answer.SetException(new InvalidOperationException("refused"));
        await Task.Delay(200);

        Assert.Multiple(() => {
            Assert.That(_ctx.Renderer.UnhandledException.IsCompleted, Is.False, "nothing thrown");
            Assert.That(Notifications(), Is.Empty, "nobody to tell");
        });
    }

    [Test]
    public async Task A_route_button_sets_its_route_and_says_set_setting_not_set() {
        _control.State = Railway([], route: RouteState.Inactive);
        var cut = Render(Panel("p", new PieceConfig("route", 0, 0) { Route = "r1" }));
        Assert.That(Piece(cut, 0).GetAttribute("aria-label"), Is.EqualTo("Route r1, not set"));

        Piece(cut, 0).Click();
        cut.WaitForAssertion(() => Assert.That(_control.Calls.Select(c => (c.Method, c.Args)),
            Is.EqualTo(new[] { ("SetRouteAsync", new object?[] { "r1" }) })), Wait);

        _control.State = _control.State with { Routes = [new RouteSnapshot("r1", null, RouteState.Setting)] };
        await _control.RaiseAsync(new RouteStateChanged("r1", RouteState.Setting));
        cut.WaitForAssertion(() => Assert.That(Piece(cut, 0).GetAttribute("aria-label"), Is.EqualTo("Route r1, setting")), Wait);

        _control.State = _control.State with { Routes = [new RouteSnapshot("r1", null, RouteState.Active)] };
        await _control.RaiseAsync(new RouteStateChanged("r1", RouteState.Active));
        cut.WaitForAssertion(() => Assert.That(Piece(cut, 0).GetAttribute("aria-label"), Is.EqualTo("Route r1, set")), Wait);
    }

    [Test]
    public void A_route_not_there_is_not_known_and_sends_nothing() {
        var cut = Render(Panel("p", new PieceConfig("route", 0, 0) { Route = "gone" }));

        Piece(cut, 0).Click();

        Assert.Multiple(() => {
            Assert.That(Piece(cut, 0).GetAttribute("aria-label"), Is.EqualTo("Route gone, not known"));
            Assert.That(Piece(cut, 0).GetAttribute("aria-disabled"), Is.EqualTo("true"));
            Assert.That(_control.Calls, Is.Empty);
        });
    }

    [Test]
    public void A_link_raises_OnLink_with_the_panel_id() {
        _control.State = Railway([Panel("Yard") with { Name = "Yard sidings" }]);
        string? linked = null;
        var cut = _ctx.Render<PanelView>(p => p.Add(c => c.Panel, Panel("p", new PieceConfig("link", 0, 0) { Panel = "Yard" }))
                                               .Add(c => c.OnLink, (string id) => linked = id)
                                               .AddCascadingValue(_session.State!));

        Assert.That(Piece(cut, 0).GetAttribute("aria-label"), Is.EqualTo("Go to panel Yard sidings"));
        Piece(cut, 0).Click();
        Assert.That(linked, Is.EqualTo("Yard"));
    }

    [Test]
    public void Without_somewhere_to_go_a_link_is_not_a_button() {
        var cut = Render(Panel("p", new PieceConfig("link", 0, 0) { Panel = "Yard" }));

        Assert.Multiple(() => {
            Assert.That(Piece(cut, 0).GetAttribute("role"), Is.Not.EqualTo("button"));
            Assert.That(Piece(cut, 0).HasAttribute("tabindex"), Is.False);
            Assert.That(Piece(cut, 0).QuerySelector(".dcc-panel-hit"), Is.Null);
        });
    }

    [Test]
    public void Any_track_piece_raises_OnTrack_and_a_turnout_does_not() {
        int? block = null;
        var cut = _ctx.Render<PanelView>(p => p.Add(c => c.Panel, Panel("p",
                                                   new PieceConfig("straight", 0, 0) { Block = "A" },
                                                   new PieceConfig("straight", 1, 0),
                                                   new PieceConfig("turnout-left", 2, 0) { Block = "A", Turnout = "t1" }))
                                               .Add(c => c.OnTrack, (int index) => block = index)
                                               .AddCascadingValue(_session.State!));

        Assert.Multiple(() => {
            Assert.That(Piece(cut, 0).GetAttribute("role"), Is.EqualTo("button"));
            Assert.That(Piece(cut, 0).GetAttribute("tabindex"), Is.EqualTo("0"));
            Assert.That(Piece(cut, 1).GetAttribute("role"), Is.EqualTo("button"), "plain track too: it shows its path");
            Assert.That(Piece(cut, 1).GetAttribute("aria-label"), Is.EqualTo("Track"));
        });
        Piece(cut, 0).Click();
        Assert.That(block, Is.EqualTo(0));
        Piece(cut, 1).Click();
        Assert.That(block, Is.EqualTo(1));

        block = null;
        Piece(cut, 2).Click();
        Assert.Multiple(() => {
            Assert.That(block, Is.Null, "a turnout's tap is the turnout's");
            Assert.That(_control.Calls.Single().Method, Is.EqualTo("SetTurnoutAsync"));
        });
    }

    private IRenderedComponent<PanelView> Render(PanelConfig panel) =>
        _ctx.Render<PanelView>(p => p.Add(c => c.Panel, panel).AddCascadingValue(_session.State!));

    private static IElement Piece(IRenderedComponent<PanelView> cut, int index) => cut.Find($"[data-piece='{index}']");

    private IReadOnlyList<NotificationMessage> Notifications() => _ctx.Services.GetRequiredService<NotificationService>().Messages.ToList();

    [Test] // 2026-12-26: a light, switch, button or route shows its own label, else the name of what it works
    public void A_control_shows_its_label_else_the_name_of_what_it_works() {
        var cut = Render(Panel("p",
            new PieceConfig("switch", 0, 0) { Light = "lt1" },
            new PieceConfig("switch", 1, 0) { Light = "lt1", Label = "Shed lights", Width = 3 }, // a long label needs a wider piece
            new PieceConfig("button", 4, 0) { Name = "Yard" },
            new PieceConfig("light", 5, 0) { Sensor = "s9", Label = "Hidden siding", Width = 3 },
            new PieceConfig("route", 8, 0) { Route = "r1", Label = "Up" }));
        string Caption(int i) => Piece(cut, i).QuerySelector(".dcc-panel-caption")?.TextContent.Trim() ?? "";
        Assert.Multiple(() => {
            Assert.That(Enumerable.Range(0, 4).Select(Caption), Is.EqualTo(new[] { "lt1", "Shed lights", "Yard", "Hidden siding" }));
            Assert.That(Piece(cut, 1).GetAttribute("aria-label"), Does.StartWith("Switch Shed lights, "));
            Assert.That(Piece(cut, 3).GetAttribute("aria-label"), Does.StartWith("Sensor Hidden siding, "));
            Assert.That(Piece(cut, 4).QuerySelector("text")!.TextContent.Trim(), Is.EqualTo("Up"), "a route's pill holds its label");
            Assert.That(Render(Panel("q", new PieceConfig("switch", 0, 0) { Light = "lt1", Label = "Shed lights" })).Find(".dcc-panel-caption").TextContent.Trim(),
                Is.EqualTo("Shed l…"), "cut to a one-cell piece's width; the whole of it is in the title");
        });
    }

    [Test]
    public void The_default_is_the_name_of_what_it_works() {
        var config = _control.State.Config with {
            Lights = [new LightConfig("lt1", "sim", 5) { Name = "Platform lamps" }],
            Routes = [new RouteConfig("r1", []) { Name = "Down main" }]
        };
        Assert.Multiple(() => {
            Assert.That(DCCRailway.Web.Panels.PanelLabels.Default(config, new PieceConfig("switch", 0, 0) { Light = "lt1" }), Is.EqualTo("Platform lamps"));
            Assert.That(DCCRailway.Web.Panels.PanelLabels.Default(config, new PieceConfig("route", 0, 0) { Route = "r1" }), Is.EqualTo("Down main"));
            Assert.That(DCCRailway.Web.Panels.PanelLabels.Default(config, new PieceConfig("switch", 0, 0) { Light = "gone" }), Is.EqualTo("gone"));
            Assert.That(DCCRailway.Web.Panels.PanelLabels.Default(config, new PieceConfig("light", 0, 0)), Is.EqualTo(""));
        });
    }
}
