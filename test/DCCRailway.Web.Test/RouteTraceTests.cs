using AngleSharp.Dom;
using Bunit;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.Editing;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using DCCRailway.Web.Test.Panels;
using Radzen;
using static DCCRailway.Web.Test.Fakes.EventuallyExtensions;
using static DCCRailway.Web.Test.Panels.PanelFixtures;

namespace DCCRailway.Web.Test;

/// <summary>Tracing a route on a panel: tap where it starts, tap where it ends, pick a way, use it as the route's steps.</summary>
[TestFixture]
public class RouteTraceTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private BunitContext _ctx = null!;
    private FakeControl? _control;
    private RailwaySession? _session;
    private RouteConfig? _sent;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _sent = null;
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        await _ctx.DisposeAsync();
        if (_control is not null) await _control.DisposeAsync();
        _session = null;
        _control = null;
    }

    private async Task<IRenderedComponent<RouteTrace>> RenderAsync(RouteConfig? item = null, PanelConfig? panel = null,
                                                                   (string Panel, int From, int To)? traced = null) {
        _control = new FakeControl(Railway([panel ?? DCCRailway.Web.Test.Panels.PanelFixtures.RoutePanel()]));
        _session = await Sessions.ReadyAsync(_ctx, _control);
        return _ctx.Render<RouteTrace>(p => {
            p.Add(c => c.Item, item ?? new RouteConfig("new", []))
             .Add(c => c.ItemChanged, (RouteConfig r) => _sent = r)
             .AddCascadingValue(_session.State!);
            if (traced is { } t) p.Add(c => c.TracePanel, t.Panel).Add(c => c.TraceFrom, t.From).Add(c => c.TraceTo, t.To);
        });
    }

    [Test] // R9: "Make it a route" from the panel editor
    public async Task A_trace_from_the_address_shows_its_ways() {
        var panel = DCCRailway.Web.Test.Panels.PanelFixtures.RoutePanel();
        var cut = await RenderAsync(panel: panel, traced: (panel.Id, 0, 8));

        cut.Eventually(() => Assert.That(Status(cut), Is.EqualTo("1 way from block A to block B.")), Wait);
        Assert.That(Ways(cut), Is.EqualTo(new[] { "Way 1: t1 normal, t2 thrown (passes A, B)" }));
    }

    private static void Tap(IRenderedComponent<RouteTrace> cut, int piece) => Act(() => cut.Find($"[data-piece='{piece}']").Click());
    private static string Status(IRenderedComponent<RouteTrace> cut) => cut.Find(".dcc-trace-status").TextContent.Trim();
    private static IReadOnlyList<string> Ways(IRenderedComponent<RouteTrace> cut) => [.. cut.FindAll(".dcc-trace-way label").Select(l => l.TextContent.Trim())];

    [Test]
    public async Task Two_taps_find_the_ways() {
        var cut = await RenderAsync();
        Assert.That(Status(cut), Is.EqualTo("Tap where the route starts."));

        Tap(cut, 0);
        Assert.That(Status(cut), Is.EqualTo("Starts at block A. Tap where it ends."));
        Tap(cut, 8);

        Assert.Multiple(() => {
            Assert.That(Status(cut), Is.EqualTo("1 way from block A to block B."));
            Assert.That(Ways(cut), Is.EqualTo(new[] { "Way 1: t1 normal, t2 thrown (passes A, B)" }));
            Assert.That(cut.FindAll(".dcc-panel-trace"), Is.Not.Empty, "the way is drawn");
        });
    }

    [Test]
    public async Task Tapping_the_start_again_starts_over() {
        var cut = await RenderAsync();
        Tap(cut, 0);

        Tap(cut, 0);

        Assert.Multiple(() => {
            Assert.That(Status(cut), Is.EqualTo("Tap where the route starts."));
            Assert.That(cut.FindAll(".dcc-panel-trace"), Is.Empty);
        });
    }

    [Test]
    public async Task No_way_says_so() {
        var cut = await RenderAsync();
        Tap(cut, 5);

        Tap(cut, 8);

        Assert.Multiple(() => {
            Assert.That(Status(cut), Is.EqualTo("No way joins block D to block B. Tap another end, or the start to start over."));
            Assert.That(Ways(cut), Is.Empty);
        });
        Tap(cut, 0);
        Assert.That(Status(cut), Is.EqualTo("1 way from block D to block A."), "another end");
    }

    [Test]
    public async Task Use_this_way_replaces_the_steps_and_fills_blank_ends() {
        var cut = await RenderAsync(new RouteConfig("r", [new RouteTurnout("t9", "thrown")]) { To = "Yard" });
        Tap(cut, 0);
        Tap(cut, 8);

        Act(() => cut.FindAll("button").First(b => b.TextContent.Trim() == "Use this way").Click());

        Assert.That(_sent, Is.Not.Null);
        Assert.Multiple(() => {
            Assert.That(_sent!.Turnouts.Select(t => (t.Turnout, t.Position)), Is.EqualTo(new[] { ("t1", "normal"), ("t2", "thrown") }));
            Assert.That(_sent.From, Is.EqualTo("A"), "blank: filled");
            Assert.That(_sent.To, Is.EqualTo("Yard"), "kept");
        });
    }

    [Test]
    public async Task A_way_with_a_problem_says_so() {
        var main = DCCRailway.Web.Test.Panels.PanelFixtures.RoutePanel();
        var cut = await RenderAsync(panel: main with { Pieces = [.. main.Pieces.Select((p, i) => i == 2 ? p with { Turnout = null } : p)] });
        Tap(cut, 0);
        Tap(cut, 10);

        Assert.That(cut.Find(".dcc-trace-way").TextContent, Does.Contain("passes a turnout piece with no turnout"));
    }

    [Test]
    public async Task A_config_change_while_tracing_starts_over() {
        var cut = await RenderAsync();
        Tap(cut, 10);

        var main = DCCRailway.Web.Test.Panels.PanelFixtures.RoutePanel();
        var shorter = main with { Pieces = [.. main.Pieces.Take(4)] }; // piece 10 is gone
        _control!.State = _control.State with { Config = _control.State.Config with { Panels = [shorter] } };
        await _control.RaiseAsync(new ConfigChanged(new HashSet<string> { "panels" }, []));

        cut.WaitForAssertion(() => Assert.That(Status(cut), Is.EqualTo("Tap where the route starts.")), TimeSpan.FromSeconds(5));
    }

    [Test]
    public async Task No_panels_no_tracing() {
        _control = new FakeControl(Railway([]));
        _session = await Sessions.ReadyAsync(_ctx, _control);
        var cut = _ctx.Render<RouteTrace>(p => p.Add(c => c.Item, new RouteConfig("new", [])).AddCascadingValue(_session.State!));

        Assert.That(cut.Markup, Does.Contain("No panels to trace on."));
    }
}
