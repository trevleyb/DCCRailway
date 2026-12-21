using System.Text.Json;
using Bunit;
using DCCRailway.Client;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.Pages;
using DCCRailway.Web.Panels;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using DCCRailway.Web.Test.Panels;
using Radzen;
using static DCCRailway.Web.Test.Fakes.EventuallyExtensions;
using static DCCRailway.Web.Test.Panels.PanelFixtures;

namespace DCCRailway.Web.Test;

/// <summary>Routes suggested from the plan: listed by panel, shown on the drawing, added one at a time or all at once.</summary>
[TestFixture]
public class RouteSuggestTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    // The fixture's r1 (t1 normal, t2 thrown) is A to B, so the plan suggests A to D and A to C.
    private BunitContext _ctx = null!;
    private FakeControl? _control;
    private RailwaySession? _session;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        await _ctx.DisposeAsync();
        if (_control is not null) await _control.DisposeAsync();
        _session = null;
        _control = null;
    }

    private async Task<IRenderedComponent<RouteSuggest>> RenderAsync() {
        _control = new FakeControl(Railway([DCCRailway.Web.Test.Panels.PanelFixtures.RoutePanel()]));
        _session = await Sessions.ReadyAsync(_ctx, _control);
        return _ctx.Render<RouteSuggest>(p => p.AddCascadingValue(_session.State!));
    }

    private static IReadOnlyList<string> Names(IRenderedComponent<RouteSuggest> cut) => [.. cut.FindAll(".dcc-suggestion-name").Select(n => n.TextContent.Trim())];

    private static void Press(IRenderedComponent<RouteSuggest> cut, string text, int nth = 0) =>
        Act(() => cut.FindAll("button").Where(b => b.TextContent.Trim() == text).ElementAt(nth).Click());

    private IReadOnlyList<ConfigEdit> SentEdits() => (IReadOnlyList<ConfigEdit>)_control!.Calls.Last(c => c.Method == "EditAsync").Args[0]!;

    private static RouteConfig RouteOf(ConfigEdit e) => JsonSerializer.Deserialize<RouteConfig>(((ConfigEdit.Add)e).Item.GetRawText(), ApiJson.Options)!;

    [Test]
    public async Task It_lists_what_the_plan_suggests() {
        var cut = await RenderAsync();

        Assert.Multiple(() => {
            Assert.That(Names(cut), Is.EqualTo(new[] { "A to D", "A to C" }));
            Assert.That(cut.FindAll(".dcc-suggestion-turnouts").Select(t => t.TextContent.Trim()), Is.EqualTo(new[] { "t1 normal, t2 normal", "t1 thrown" }));
            Assert.That(cut.FindAll("h2").Select(h => h.TextContent.Trim()), Does.Contain("main"));
        });
    }

    [Test]
    public async Task Show_draws_the_way_on_its_panel() {
        var cut = await RenderAsync();
        Assert.That(cut.FindAll(".dcc-panel-trace"), Is.Empty);

        Press(cut, "Show", 1);

        Assert.That(cut.FindAll("[data-piece='10'] .dcc-panel-trace"), Is.Not.Empty, "A to C passes C");
        Assert.That(cut.FindAll("button").Where(b => b.TextContent.Trim() == "Show").Select(b => b.GetAttribute("aria-pressed")), Is.EqualTo(new[] { "false", "true" }));
        Press(cut, "Show", 1);
        Assert.That(cut.FindAll(".dcc-panel-trace"), Is.Empty, "a second press hides it");
    }

    [Test]
    public async Task Adding_one_adds_a_route_and_it_goes() {
        var cut = await RenderAsync();

        Press(cut, "Add this route");

        var route = RouteOf(SentEdits().Single());
        Assert.Multiple(() => {
            Assert.That(route.Id, Is.EqualTo("A-to-D"));
            Assert.That((route.Name, route.From, route.To), Is.EqualTo(("A to D", "A", "D")));
            Assert.That(route.Turnouts.Select(t => (t.Turnout, t.Position)), Is.EqualTo(new[] { ("t1", "normal"), ("t2", "normal") }));
        });

        _control!.State = _control.State with { Config = _control.State.Config with { Routes = [.. _control.State.Config.Routes, route] } };
        await _control.RaiseAsync(new ConfigChanged(new HashSet<string> { ConfigMessage.RailwayKind }, []));
        cut.WaitForAssertion(() => Assert.That(Names(cut), Is.EqualTo(new[] { "A to C" })), Wait);
    }

    [Test]
    public async Task Add_all_adds_them_in_one_edit() {
        var cut = await RenderAsync();

        Press(cut, "Add all");

        Assert.That(SentEdits().Select(RouteOf).Select(r => r.Id), Is.EqualTo(new[] { "A-to-D", "A-to-C" }));
    }

    [Test]
    public void A_suggested_id_never_takes_one_in_use() {
        var c = Railway([]).Config;
        c = c with { Blocks = [.. c.Blocks, new BlockConfig("A-to-D", [])], Routes = [.. c.Routes, new RouteConfig("A-to-D-2", [])] };

        Assert.Multiple(() => {
            Assert.That(RouteIds.For(c, "A", "D"), Is.EqualTo("A-to-D-3"));
            Assert.That(RouteIds.For(c, "A", "E"), Is.EqualTo("A-to-E"));
            Assert.That(RouteIds.For(c, "A", "E", new HashSet<string> { "A-to-E" }), Is.EqualTo("A-to-E-2"), "taken earlier in the same batch");
            Assert.That(RouteIds.For(c, null, "D"), Is.EqualTo("route"));
            Assert.That(RouteIds.For(c with { Routes = [new RouteConfig("route", [])] }, " ", null), Is.EqualTo("route-2"));
        });
    }

    [Test]
    public async Task Adding_needs_the_link() {
        var cut = await RenderAsync();

        await _control!.RaiseAsync(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Faulted, "server unavailable"));

        cut.WaitForAssertion(() => Assert.Multiple(() => {
            Assert.That(cut.FindAll("button").Where(b => b.TextContent.Trim() is "Add this route" or "Add all").All(b => b.HasAttribute("disabled")), Is.True);
            Assert.That(cut.Markup, Does.Contain("Not connected to the server"));
        }), Wait);
    }

    [Test]
    public async Task Nothing_to_suggest_says_so() {
        _control = new FakeControl(Railway([new PanelConfig("p", 4, 4, [new PieceConfig("straight", 0, 0)])]));
        _session = await Sessions.ReadyAsync(_ctx, _control);
        var cut = _ctx.Render<RouteSuggest>(p => p.AddCascadingValue(_session.State!));

        Assert.That(cut.Markup, Does.Contain("Nothing to suggest: every way through a turnout already has a route."));
    }
}
