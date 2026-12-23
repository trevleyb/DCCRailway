using AngleSharp.Dom;
using Bunit;
using Bunit.TestDoubles;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;
using DCCRailway.Web.Pages;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using DCCRailway.Web.Test.Panels;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Radzen;

namespace DCCRailway.Web.Test;

/// <summary>
/// The Routes page's details for the picked route (R4b, prototype §11): the plan with the route lit and the turnouts it moves
/// ringed, what it sets in order, what can set it, and what it clashes with. On <see cref="PanelFixtures"/>'s railway: r1 sets
/// t1 normal and t2 thrown over panel "main".
/// </summary>
[TestFixture]
public class RouteDetailsTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession? _session;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        var s = PanelFixtures.Railway([PanelFixtures.RoutePanel(new PieceConfig("route", 9, 3) { Route = "r1" })]);
        var routes = s.Config.Routes.Select(r => r with { Name = "A to C" })
                      .Append(new RouteConfig("r2", [new RouteTurnout("t2", "normal")]) { Name = "A to B" })
                      .Append(new RouteConfig("r3", [new RouteTurnout("t9", "thrown")]))
                      .ToList();
        _control = new FakeControl(s with {
            Config = s.Config with { Routes = routes },
            Routes = [.. s.Routes, new RouteSnapshot("r2", null, RouteState.Inactive), new RouteSnapshot("r3", null, RouteState.Inactive)]
        });
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        _session = null;
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    [Test]
    public async Task The_picked_route_is_lit_on_its_panel_with_its_turnouts_ringed() {
        var cut = await RenderAsync();

        var plan = cut.Find(".dcc-route-plan");
        Assert.Multiple(() => {
            Assert.That(plan.QuerySelectorAll(".dcc-panel-trace").Select(t => t.GetAttribute("data-trace")),
                Is.EqualTo(new[] { "0", "1", "2", "3", "4", "7", "8" }), "the route's band, as the panel draws a set route");
            Assert.That(plan.QuerySelectorAll(".dcc-ring").Select(r => r.GetAttribute("data-ring")), Is.EqualTo(new[] { "2", "4" }));
            Assert.That(plan.QuerySelectorAll("[role=button]"), Is.Empty, "a preview: a tap does nothing to the railway");
        });
    }

    [Test]
    public async Task A_route_on_no_panel_says_so() {
        var cut = await RenderAsync("routes?item=r3");

        Assert.That(cut.Find(".dcc-route-plan").TextContent.Trim(), Is.EqualTo("Not on a panel"));
        Assert.That(cut.FindAll(".dcc-route-plan svg"), Is.Empty);
    }

    [Test]
    public async Task What_it_sets_is_in_order_in_the_styles_words_with_the_step_note() {
        var cut = await RenderAsync();

        var details = cut.Find(".dcc-route-details");
        Assert.Multiple(() => {
            Assert.That(details.QuerySelector("h2")!.TextContent.Trim(), Is.EqualTo("A to C"));
            Assert.That(details.QuerySelectorAll("table.dcc-steps tr").Select(r => string.Join(" ", r.QuerySelectorAll("td").Select(td => td.TextContent.Trim()))),
                Is.EqualTo(new[] { "1 t1 Closed", "2 t2 Thrown" }));
            Assert.That(details.QuerySelector("table.dcc-steps tr:nth-child(2) .dcc-lampdot")!.ClassList, Does.Contain("dcc-lampdot--thrown"));
            Assert.That(details.QuerySelector(".dcc-route-step-note")!.TextContent.Trim(),
                Is.EqualTo($"Each turnout is sent {_control.State.Config.RouteStepMs} ms after the last (Settings › Layout)."));
            Assert.That(details.QuerySelectorAll(".dcc-route-buttons > *").Select(b => b.TextContent.Trim()),
                Is.EqualTo(new[] { "Set this route", "Rehearse", "Edit" }));
        });
    }

    [Test]
    public async Task A_route_with_its_own_step_says_so() {
        var s = _control.State;
        _control.State = s with { Config = s.Config with { Routes = s.Config.Routes.Select(r => r.Id == "r1" ? r with { StepMs = 600 } : r).ToList() } };
        var cut = await RenderAsync();

        Assert.That(cut.Find(".dcc-route-step-note").TextContent.Trim(), Is.EqualTo("Each turnout is sent 600 ms after the last (this route's own step)."));
    }

    [Test]
    public async Task Set_this_route_sets_it() {
        var cut = await RenderAsync();

        await cut.InvokeAsync(() => cut.FindAll(".dcc-route-buttons button").Single(b => b.TextContent.Trim() == "Set this route").Click());

        Assert.That(_control.Calls.Where(c => c.Method == "SetRouteAsync").Select(c => c.Args[0]), Is.EqualTo(new[] { "r1" }));
    }

    [Test]
    public async Task Rehearse_shows_what_setting_it_would_do_in_place() {
        var cut = await RenderAsync();
        Assert.That(cut.FindAll(".dcc-route-rehearse"), Is.Empty);

        cut.FindAll(".dcc-route-buttons button").Single(b => b.TextContent.Trim() == "Rehearse").Click();

        Assert.That(cut.FindAll(".dcc-route-rehearse"), Has.Count.EqualTo(1));
        Assert.That(cut.Find(".dcc-route-buttons [aria-expanded]").GetAttribute("aria-expanded"), Is.EqualTo("true"));
        Assert.That(_control.Calls.Where(c => c.Method == "SetRouteAsync"), Is.Empty, "a rehearsal moves nothing");
    }

    [Test]
    public async Task What_can_set_it_lists_its_panel_button_and_the_status_board() {
        var cut = await RenderAsync();

        Assert.That(cut.FindAll(".dcc-route-setby tr").Select(r => r.TextContent.Trim()),
            Is.EqualTo(new[] { "Its button on the main panel", "The Status board" }));
    }

    [Test]
    public async Task Clashes_say_which_turnout_each_needs_the_other_way() {
        var cut = await RenderAsync();

        Assert.That(cut.FindAll(".dcc-route-clashes li").Select(l => l.TextContent.Trim()),
            Is.EqualTo(new[] { "A to B: needs t2 Closed where this one sets it Thrown, so setting one unsets the other." }));
    }

    [Test]
    public async Task A_route_with_no_clashes_says_so() {
        var cut = await RenderAsync("routes?item=r3");

        Assert.That(cut.Find(".dcc-route-clashes").TextContent.Trim(), Is.EqualTo("Nothing: no other route needs its turnouts the other way."));
    }

    private async Task<IRenderedComponent<Routes>> RenderAsync(string address = "routes") {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        ((BunitNavigationManager)_ctx.Services.GetRequiredService<NavigationManager>()).NavigateTo(address);
        var cut = _ctx.Render<Routes>(p => p.AddCascadingValue(_session!.State!));
        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".dcc-route-details"), Is.Not.Empty), Wait);
        return cut;
    }
}
