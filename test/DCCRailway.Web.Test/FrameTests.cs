using Bunit;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Service.Config;
using DCCRailway.Service.Api;
using DCCRailway.Web.Shell;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Radzen;

namespace DCCRailway.Web.Test;

/// <summary>The frame round every page (2026-12-23 refresh): the sidebar, the phone tab bar and the search row.</summary>
[TestFixture]
public class FrameTests {
    private const string SearchJs = "./_content/DCCRailway.Web/js/search.js";
    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession? _session;
    private BunitJSModuleInterop _search = null!;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _search = _ctx.JSInterop.SetupModule(SearchJs);
        _search.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _ctx.Services.AddSingleton(TimeProvider.System);
        _ctx.Services.AddSingleton(new StyleChoice(new FakeDeviceStore()));
        _control = new FakeControl();
        var snapshot = FakeControl.SnapshotOf();
        _control.State = snapshot with { Connections = [new ConnectionSnapshot("sim", "Simulator", ConnectionState.Connected, true, null)] };
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    private async Task<IRenderedComponent<MainLayout>> RenderAsync(string path = "") {
        _session = await Sessions.ReadyAsync(_ctx, _control);
        _ctx.Services.GetRequiredService<NavigationManager>().NavigateTo(path);
        return _ctx.Render<MainLayout>(l => l.Add(x => x.Body, b => b.AddMarkupContent(0, "<p>The page</p>")));
    }

    [Test]
    public async Task The_sidebar_lists_the_sections_in_order_with_set_up_last() {
        var cut = await RenderAsync();
        var side = cut.Find("nav.dcc-side");
        Assert.Multiple(() => {
            Assert.That(side.GetAttribute("aria-label"), Is.EqualTo("Sections"));
            Assert.That(side.QuerySelectorAll("a").Select(a => (a.TextContent.Trim(), a.GetAttribute("href"))), Is.EqualTo(new[] {
                ("Run trains", "run"), ("Status", "status"), ("Throttle", "throttle"), ("Routes", "routes"), ("Accessories", "accessories"), ("Panels", "panels"),
                ("Roster", "roster"), ("Connections", "connections"), ("Layouts", "layouts"), ("Settings", "settings") }));
            Assert.That(side.QuerySelector(".dcc-group")!.TextContent.Trim(), Is.EqualTo("Set up"));
            Assert.That(side.QuerySelectorAll("a .dcc-tile"), Has.Length.EqualTo(10), "each with its tile");
            Assert.That(cut.Find(".dcc-frame main").TextContent, Does.Contain("The page"));
        });
    }

    [TestCase("roster/gp9", "Roster")]
    [TestCase("layouts", "Layouts")]
    [TestCase("accessories/turnouts/t1", "Accessories")]
    [TestCase("turnouts/t1", "Accessories")]
    public async Task The_current_section_is_marked(string path, string text) {
        var cut = await RenderAsync(path);
        var current = cut.FindAll("nav.dcc-side a[aria-current=page]");
        Assert.Multiple(() => {
            Assert.That(current.Select(a => a.TextContent.Trim()), Is.EqualTo(new[] { text }));
            Assert.That(current[0].ClassList, Does.Contain("is-current"));
        });
    }

    [Test]
    public async Task The_current_section_follows_the_address() {
        var cut = await RenderAsync("status");
        _ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("routes");
        cut.WaitForAssertion(() => Assert.That(cut.Find("nav.dcc-side a[aria-current=page]").TextContent.Trim(), Is.EqualTo("Routes")));
    }

    [Test]
    public async Task The_tab_bar_has_run_throttle_status_routes_and_more() {
        var cut = await RenderAsync("status");
        var bar = cut.Find("nav.dcc-tabbar");
        Assert.That(bar.Children.Select(c => c.TextContent.Trim()), Is.EqualTo(new[] { "Run", "Throttle", "Status", "Routes", "More" }));
        Assert.That(bar.QuerySelector("a[aria-current=page]")!.TextContent.Trim(), Is.EqualTo("Status"));
        var more = bar.QuerySelectorAll("button").Single(b => b.TextContent.Trim() == "More");
        Assert.That(more.GetAttribute("aria-expanded"), Is.EqualTo("false"));
        more.Click();
        Assert.That(cut.FindAll(".dcc-tabbar-more a").Select(a => (a.TextContent.Trim(), a.GetAttribute("href"))), Is.EqualTo(new[] {
            ("Accessories", "accessories"), ("Panels", "panels"), ("Roster", "roster"), ("Connections", "connections"), ("Layouts", "layouts"), ("Settings", "settings") }));
    }

    [Test]
    public async Task Ctrl_k_focuses_the_search_box() {
        var cut = await RenderAsync();
        var input = cut.Find(".dcc-findrow input");
        Assert.Multiple(() => {
            Assert.That(input.GetAttribute("placeholder"), Is.EqualTo("Find or do anything: a loco, turnout, route, setting…"));
            Assert.That(input.GetAttribute("aria-label"), Is.EqualTo("Find"));
            Assert.That(_search.Invocations.Select(i => i.Identifier), Does.Contain("listen"), "search.js watches for ⌘K / Ctrl K and focuses the box");
            Assert.That(cut.Find(".dcc-findrow kbd").TextContent, Is.EqualTo("Ctrl K"), "not a Mac");
        });
    }

    [Test]
    public async Task On_a_mac_the_hint_is_command_k() {
        _search.Setup<bool>("isMac").SetResult(true);
        var cut = await RenderAsync();
        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-findrow kbd").TextContent, Is.EqualTo("⌘K")));
    }

    [Test]
    public async Task The_phone_find_button_focuses_the_search_box() {
        var cut = await RenderAsync();
        cut.Find("header.dcc-heading button.dcc-heading-find").Click();
        cut.WaitForAssertion(() => Assert.That(_search.Invocations.Select(i => i.Identifier), Does.Contain("focus")));
    }

    [Test]
    public async Task The_search_box_finds_sections() {
        var cut = await RenderAsync();
        cut.Find(".dcc-findrow input").Input("rost");
        var found = cut.FindAll(".dcc-findrow-results button.dcc-qa-main");
        Assert.That(found.Select(b => b.TextContent.Trim()), Is.EqualTo(new[] { "Roster" }));
        found[0].Click();
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        Assert.Multiple(() => {
            Assert.That(nav.Uri, Is.EqualTo(nav.BaseUri + "roster"));
            Assert.That(cut.FindAll(".dcc-findrow-results"), Is.Empty, "closed once picked");
            Assert.That(cut.Find(".dcc-findrow input").GetAttribute("value"), Is.Empty.Or.Null);
        });
    }

    [Test]
    public async Task Enter_opens_the_first_match_and_escape_clears() {
        var cut = await RenderAsync();
        var input = cut.Find(".dcc-findrow input");
        input.Input("s");
        input.KeyDown("Escape");
        Assert.That(cut.FindAll(".dcc-findrow-results"), Is.Empty);
        cut.Find(".dcc-findrow input").Input("set");
        cut.Find(".dcc-findrow input").KeyDown("Enter");
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        Assert.That(nav.Uri, Is.EqualTo(nav.BaseUri + "settings"));
    }

    // ---- R6: the quick-actions bar

    private void WithItems() {
        var snapshot = FakeControl.SnapshotOf(connections: [new ConnectionConfig { Id = "sim", Plugin = "Simulator" }],
            locos: [new LocoConfig("gp9", 3204, null, true) { Name = "GP9" }], turnouts: [new TurnoutConfig("t1", "sim", 1), new TurnoutConfig("t2", "sim", 2)]);
        _control.State = snapshot with {
            Config = snapshot.Config with { Routes = [new RouteConfig("A-to-D", [new RouteTurnout("t1", "normal")])] },
            Connections = [new ConnectionSnapshot("sim", "Simulator", ConnectionState.Connected, true, null)]
        };
    }

    private IReadOnlyList<(string Method, object?[] Args)> Sent(string method) => _control.Calls.Where(c => c.Method == method).ToList();

    [Test]
    public async Task A_verb_then_enter_does_it_and_says_what_was_sent() {
        WithItems();
        var cut = await RenderAsync("status");
        cut.Find(".dcc-findrow input").Input("throw t1");
        var row = cut.Find(".dcc-qa-row");
        Assert.That(row.QuerySelectorAll(".dcc-qa-actions button").Select(b => (b.TextContent.Trim(), b.ClassName)),
            Is.EqualTo(new[] { ("Thrown", "dcc-b dcc-b--sm dcc-b--primary"), ("Closed", "dcc-b dcc-b--sm") }), "the asked action first");

        cut.Find(".dcc-findrow input").KeyDown("Enter");

        cut.WaitForAssertion(() => Assert.That(Sent("SetTurnoutAsync").Select(c => (c.Args[0], c.Args[1])), Is.EqualTo(new[] { ((object?)"t1", (object?)DCCTurnoutState.Thrown) })));
        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-findrow-said").TextContent.Trim(), Is.EqualTo("Turnout t1: thrown")));
        Assert.That(cut.FindAll(".dcc-findrow-results"), Is.Empty);
        Assert.That(cut.Find(".dcc-findrow input").GetAttribute("value"), Is.Empty.Or.Null);
    }

    [Test]
    public async Task An_action_button_sets_a_route_and_the_row_opens_it() {
        WithItems();
        var cut = await RenderAsync("status");
        cut.Find(".dcc-findrow input").Input("A-to");
        cut.FindAll(".dcc-qa-actions button").Single(b => b.TextContent.Trim() == "Set").Click();
        cut.WaitForAssertion(() => Assert.That(Sent("SetRouteAsync").Single().Args[0], Is.EqualTo("A-to-D")));

        cut.Find(".dcc-findrow input").Input("A-to");
        cut.Find(".dcc-qa-row button.dcc-qa-main").Click();
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        Assert.That(nav.Uri, Is.EqualTo(nav.BaseUri + "routes?item=A-to-D"));
    }

    [Test]
    public async Task Drive_opens_the_throttle_with_the_loco() {
        WithItems();
        var cut = await RenderAsync("status");
        cut.Find(".dcc-findrow input").Input("drive gp9");
        cut.Find(".dcc-findrow input").KeyDown("Enter");
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        Assert.That(nav.Uri, Is.EqualTo(nav.BaseUri + "throttle?loco=gp9"));
    }

    [Test]
    public async Task The_arrow_keys_pick_the_row_enter_does() {
        WithItems();
        var cut = await RenderAsync("status");
        var input = cut.Find(".dcc-findrow input");
        input.Input("throw t");
        input.KeyDown("ArrowDown");
        var active = cut.Find(".dcc-findrow input").GetAttribute("aria-activedescendant");
        Assert.That(cut.Find($"#{active}").TextContent, Does.Contain("t2"));
        cut.Find(".dcc-findrow input").KeyDown("Enter");
        cut.WaitForAssertion(() => Assert.That(Sent("SetTurnoutAsync").Single().Args[0], Is.EqualTo("t2")));
    }

    [Test] // final review I1: a verb alone names no item, so Enter moves nothing
    public async Task A_verb_alone_then_enter_moves_nothing() {
        WithItems();
        var cut = await RenderAsync("status");
        cut.Find(".dcc-findrow input").Input("throw");
        cut.Find(".dcc-findrow input").KeyDown("Enter");
        Assert.That(Sent("SetTurnoutAsync"), Is.Empty);
    }

    [Test] // final review I2: the list closes on a click elsewhere, on Escape from a result, and on going to another page
    public async Task The_results_close_on_a_click_elsewhere_escape_and_a_new_page() {
        WithItems();
        var cut = await RenderAsync("status");
        cut.Find(".dcc-findrow input").Input("t1");
        cut.Find(".dcc-findrow .dcc-backdrop").Click();
        Assert.That(cut.FindAll(".dcc-findrow-results"), Is.Empty, "a click elsewhere");

        cut.Find(".dcc-findrow input").Input("t1");
        cut.Find(".dcc-findrow-results").KeyDown("Escape");
        Assert.That(cut.FindAll(".dcc-findrow-results"), Is.Empty, "Escape from a result");

        cut.Find(".dcc-findrow input").Input("t1");
        _ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("/roster");
        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".dcc-findrow-results"), Is.Empty, "a new page"));
    }

    [Test]
    public async Task Acting_while_not_linked_says_so() {
        WithItems();
        var cut = await RenderAsync("status");
        _control.EndEvents(new IOException("stream broke"));
        Assert.That(() => _session!.State!.Link, Is.Not.EqualTo(LinkState.Live).After(3000, 10)); // the link is not a render: poll
        cut.Find(".dcc-findrow input").Input("throw t1");
        cut.Find(".dcc-findrow input").KeyDown("Enter");

        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-findrow-said").TextContent.Trim(), Is.EqualTo("Not connected to the railway: nothing was sent")));
        Assert.That(Sent("SetTurnoutAsync"), Is.Empty);
    }

    [Test]
    public async Task Nothing_found_says_so() {
        var cut = await RenderAsync();
        cut.Find(".dcc-findrow input").Input("zzz");
        Assert.That(cut.Find(".dcc-findrow-results").TextContent, Does.Contain("Nothing matches"));
    }

    // ---- final review of R1: menus close on Escape and on a click elsewhere; sign out on a phone is in More

    [Test]
    public async Task The_more_sheet_closes_on_escape_and_a_click_elsewhere() {
        var cut = await RenderAsync("status");
        cut.FindAll("nav.dcc-tabbar button").Single(b => b.TextContent.Trim() == "More").Click();
        cut.Find(".dcc-tabbar-more").KeyDown("Escape");
        Assert.That(cut.FindAll(".dcc-tabbar-more"), Is.Empty, "Escape");
        cut.FindAll("nav.dcc-tabbar button").Single(b => b.TextContent.Trim() == "More").Click();
        cut.Find(".dcc-backdrop").Click();
        Assert.That(cut.FindAll(".dcc-tabbar-more"), Is.Empty, "a click elsewhere");
    }

    [Test]
    public async Task The_layout_switcher_closes_on_escape_and_a_click_elsewhere() {
        var cut = await RenderAsync("status");
        cut.Find("button.dcc-switcher").Click();
        cut.WaitForAssertion(() => cut.Find(".dcc-switcher-menu"));
        cut.Find(".dcc-switcher-menu").KeyDown("Escape");
        Assert.That(cut.FindAll(".dcc-switcher-menu"), Is.Empty, "Escape");
        cut.Find("button.dcc-switcher").Click();
        cut.WaitForAssertion(() => cut.Find(".dcc-switcher-menu"));
        cut.Find(".dcc-backdrop").Click();
        Assert.That(cut.FindAll(".dcc-switcher-menu"), Is.Empty, "a click elsewhere");
        Assert.That(cut.FindAll("[role=menu]"), Is.Empty, "a list shown by a button, not an ARIA menu");
    }

    [Test]
    public async Task With_a_token_sign_out_is_also_in_the_more_sheet() {
        var tokens = new FakeTokenStore { Token = "s3cret" };
        _session = Sessions.New(_control, new FakeServerHandler(), tokens);
        _ctx.Services.AddSingleton(_session);
        await _ctx.Renderer.Dispatcher.InvokeAsync(() => _session.StartAsync(CancellationToken.None));
        var cut = _ctx.Render<MainLayout>(l => l.Add(x => x.Body, b => b.AddMarkupContent(0, "<p>The page</p>")));
        cut.FindAll("nav.dcc-tabbar button").Single(b => b.TextContent.Trim() == "More").Click();
        cut.Find(".dcc-tabbar-more button.dcc-sign-out").Click();
        cut.WaitForAssertion(() => Assert.That(_session.Status, Is.EqualTo(SessionStatus.NeedsToken)));
    }
}
