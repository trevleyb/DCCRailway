using AngleSharp.Dom;
using Bunit;
using Bunit.TestDoubles;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;
using DCCRailway.Web.Components;
using DCCRailway.Web.Pages;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Radzen;

namespace DCCRailway.Web.Test;

[TestFixture]
public class LadderTests {
    private static RouteConfig R(string id, string? from, string? to) => new(id, []) { From = from, To = to };

    [Test]
    public void Four_routes_make_a_two_by_two_grid_in_first_seen_order() {
        var grid = Ladder.Of([R("a", "Main", "Track 1"), R("b", "Main", "Track 2"), R("c", "Loop", "Track 1"), R("d", "Loop", "Track 2")]);

        Assert.That(grid, Is.Not.Null);
        Assert.Multiple(() => {
            Assert.That(grid!.Froms, Is.EqualTo(new[] { "Main", "Loop" }));
            Assert.That(grid.Tos, Is.EqualTo(new[] { "Track 1", "Track 2" }));
            Assert.That(grid.Cells, Has.Count.EqualTo(4));
            Assert.That(grid.Cells[("Loop", "Track 2")], Is.EqualTo(new[] { "d" }));
        });
    }

    [Test]
    public void One_route_without_a_to_gives_no_grid() =>
        Assert.That(Ladder.Of([R("a", "Main", "Track 1"), R("b", "Main", null)]), Is.Null);

    [Test]
    public void A_blank_from_gives_no_grid() =>
        Assert.That(Ladder.Of([R("a", " ", "Track 1")]), Is.Null);

    [Test]
    public void An_empty_group_gives_no_grid() => Assert.That(Ladder.Of([]), Is.Null);

    [Test]
    public void Froms_and_tos_are_trimmed_and_compared_ignoring_case() {
        var grid = Ladder.Of([R("a", "Main", "Track 1"), R("b", "main ", " track 1")])!;

        Assert.Multiple(() => {
            Assert.That(grid.Froms, Is.EqualTo(new[] { "Main" }));
            Assert.That(grid.Tos, Is.EqualTo(new[] { "Track 1" }));
            Assert.That(grid.Cells[("Main", "Track 1")], Is.EqualTo(new[] { "a", "b" }), "two routes for one pair share a cell, in config order");
        });
    }
}

[TestFixture]
public class RoutesPageTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession? _session;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _control = new FakeControl(Layout());
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        _session = null;
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    [Test]
    public async Task Routes_are_grouped_by_area_then_group_with_the_ungrouped_first() {
        var cut = await RenderAsync();

        Assert.That(cut.Find("h1").TextContent, Is.EqualTo("Routes"));
        var areas = cut.FindAll(".dcc-area-group");
        Assert.Multiple(() => {
            Assert.That(areas.Select(a => a.QuerySelector("h2")!.TextContent), Is.EqualTo(new[] { "Main line", "Yard" }));
            Assert.That(Groups(areas[0]), Is.EqualTo(new[] { "", "Sidings", "Chelsea Yard ladder" }), "no group first, then groups in first-seen order");
            Assert.That(ChipIds(areas[0].QuerySelectorAll(".dcc-route-group")[0]), Is.EqualTo(new[] { "A-to-B" }));
            Assert.That(ChipIds(areas[0].QuerySelectorAll(".dcc-route-group")[1]), Is.EqualTo(new[] { "s1", "s2" }), "\"sidings\" and \"Sidings \" are one group");
            Assert.That(ChipIds(areas[1]), Is.EqualTo(new[] { "r9" }));
        });
    }

    [Test]
    public async Task A_ladder_group_is_a_table_of_froms_by_tos() {
        var cut = await RenderAsync();

        var table = cut.Find("table.dcc-ladder");
        Assert.Multiple(() => {
            Assert.That(table.QuerySelector("caption")!.TextContent, Is.EqualTo("Chelsea Yard ladder"));
            Assert.That(table.QuerySelectorAll("thead th[scope=col]").Skip(1).Select(t => t.TextContent), Is.EqualTo(new[] { "Track 1", "Track 2" }));
            Assert.That(table.QuerySelectorAll("tbody th[scope=row]").Select(t => t.TextContent), Is.EqualTo(new[] { "Main", "Loop" }));
            var cells = table.QuerySelectorAll("tbody tr").Select(r => r.QuerySelectorAll("td").Select(CellText).ToArray()).ToList();
            Assert.That(cells, Is.EqualTo(new[] { new[] { "Main to 1", "y2" }, new[] { "y3", "—" } }), "a chip shows the route's name, else its id");
            var chip = table.QuerySelector("td button")!;
            Assert.That(chip.GetAttribute("aria-label"), Is.EqualTo("Route y1 Main to 1, not set"), "the accessible name still says id and name");
        });
    }

    [Test]
    public async Task A_tap_sets_the_route() {
        var cut = await RenderAsync();

        await cut.InvokeAsync(() => Chip(cut, "A-to-B").Click());

        Assert.That(_control.Calls.Where(c => c.Method == "SetRouteAsync").Select(c => c.Args[0]), Is.EqualTo(new[] { "A-to-B" }));
    }

    [Test]
    public async Task With_edit_on_the_chips_are_links_to_the_route_and_set_nothing() {
        var cut = await RenderAsync("routes?edit=1&q=main");

        var link = cut.FindAll("a.dcc-chip").First(a => a.GetAttribute("aria-label")!.StartsWith("Route y1 ", StringComparison.Ordinal));
        Assert.Multiple(() => {
            Assert.That(link.GetAttribute("href"), Is.EqualTo("/routes/y1?return=" + Uri.EscapeDataString("/routes?q=main&edit=1")));
            Assert.That(link.TextContent, Does.Contain("Main to 1"));
            Assert.That(cut.FindAll("button.dcc-chip"), Is.Empty, "no chip sets a route");
            Assert.That(cut.Find("[role=switch]").GetAttribute("aria-checked"), Is.EqualTo("true"));
        });
        Assert.That(_control.Calls.Where(c => c.Method == "SetRouteAsync"), Is.Empty);
    }

    [Test]
    public async Task The_switch_puts_edit_in_the_address() {
        var cut = await RenderAsync();

        await cut.InvokeAsync(() => cut.Find("[role=switch]").Click());

        Assert.Multiple(() => {
            Assert.That(Nav.Uri, Does.Contain("edit=1"));
            Assert.That(cut.FindAll("a.dcc-chip"), Is.Not.Empty);
        });
    }

    [Test]
    public async Task A_search_for_a_to_keeps_only_the_routes_that_match() {
        var cut = await RenderAsync("routes?q=track%202");

        Assert.Multiple(() => {
            Assert.That(AllChipIds(cut), Is.EqualTo(new[] { "y2" }));
            Assert.That(cut.Find("table.dcc-ladder").QuerySelectorAll("tbody th").Select(t => t.TextContent), Is.EqualTo(new[] { "Main" }),
                "the grid of what is shown");
        });
    }

    [Test]
    public async Task A_search_matches_the_group() {
        var cut = await RenderAsync("routes?q=sidings");

        Assert.That(AllChipIds(cut), Is.EqualTo(new[] { "s1", "s2" }));
    }

    [Test]
    public async Task An_area_in_the_address_shows_only_that_area() {
        var cut = await RenderAsync("routes?area=Yard");

        Assert.That(AllChipIds(cut), Is.EqualTo(new[] { "r9" }));
    }

    [Test]
    public async Task A_route_event_renders_its_chip_and_not_the_page() {
        var cut = await RenderAsync();
        var chips = cut.FindComponents<RouteChip>();
        var before = chips.ToDictionary(c => c.Instance.RouteId, c => c.RenderCount);
        var reads = cut.Instance.Reads;

        _control.State = _control.State with { Routes = _control.State.Routes.Select(r => r.Id == "y2" ? r with { State = RouteState.Active } : r).ToList() };
        await _control.RaiseAsync(new RouteStateChanged("y2", RouteState.Active));

        cut.WaitForAssertion(() => Assert.That(Chip(cut, "y2").TextContent, Does.Contain("set")), Wait);
        Assert.Multiple(() => {
            Assert.That(chips.Where(c => c.RenderCount != before[c.Instance.RouteId]).Select(c => c.Instance.RouteId), Is.EqualTo(new[] { "y2" }));
            Assert.That(cut.Instance.Reads, Is.EqualTo(reads));
        });
    }

    [Test]
    public async Task A_config_change_re_reads_the_routes() {
        var cut = await RenderAsync();
        var s = _control.State;
        _control.State = s with {
            Config = s.Config with { Routes = [.. s.Config.Routes, new RouteConfig("new", []) { Area = "Yard" }] },
            Routes = [.. s.Routes, new RouteSnapshot("new", null, RouteState.Inactive)]
        };

        await _control.RaiseAsync(new ConfigChanged(new HashSet<string> { "routes" }, []));

        cut.WaitForAssertion(() => Assert.That(ChipIds(cut.FindAll(".dcc-area-group")[1]), Is.EqualTo(new[] { "new", "r9" })), Wait);
    }

    [Test]
    public async Task Add_a_route_carries_the_list_as_its_return() {
        var cut = await RenderAsync("routes?area=Yard");

        var add = cut.FindAll("a").Single(a => a.TextContent.Trim() == "Add a route");
        Assert.That(add.GetAttribute("href"), Is.EqualTo("add/routes?return=" + Uri.EscapeDataString("/routes?area=Yard")));
    }

    [Test]
    public async Task Routes_links_to_the_suggestions() {
        var cut = await RenderAsync();

        Assert.That(cut.FindAll("a").Single(a => a.TextContent.Trim() == "Suggest routes from the plan").GetAttribute("href"), Is.EqualTo("routes/suggest"));
    }

    // ---- helpers

    private BunitNavigationManager Nav => (BunitNavigationManager)_ctx.Services.GetRequiredService<NavigationManager>();

    private static string CellText(IElement td) =>
        td.QuerySelector(".dcc-chip-title") is { } title ? string.Join(" ", td.QuerySelectorAll(".dcc-chip-title").Select(t => t.TextContent.Trim())) : td.TextContent.Trim();

    private static List<string> Groups(IElement area) =>
        area.QuerySelectorAll(".dcc-route-group").Select(g => (g.QuerySelector("h3, caption")?.TextContent ?? "").Trim()).ToList();

    /// <summary>The route ids of the chips inside <paramref name="scope"/>, from their accessible names, in document order.</summary>
    private static List<string> ChipIds(IElement scope) =>
        scope.QuerySelectorAll(".dcc-chip").Select(c => c.GetAttribute("aria-label")!["Route ".Length..].Split(' ', ',')[0]).ToList();

    private static List<string> AllChipIds(IRenderedComponent<Routes> cut) =>
        cut.FindAll(".dcc-chip").Select(c => c.GetAttribute("aria-label")!["Route ".Length..].Split(' ', ',')[0]).ToList();

    private static IElement Chip(IRenderedComponent<Routes> cut, string id) =>
        cut.FindAll(".dcc-chip").First(c => c.GetAttribute("aria-label")!.StartsWith($"Route {id} ", StringComparison.Ordinal)
                                            || c.GetAttribute("aria-label")!.StartsWith($"Route {id},", StringComparison.Ordinal));

    private async Task<IRenderedComponent<Routes>> RenderAsync(string address = "routes") {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        Nav.NavigateTo(address);
        return _ctx.Render<Routes>(p => p.AddCascadingValue(_session!.State!));
    }

    /// <summary>
    /// Main line: A-to-B (no group); a ladder "Chelsea Yard ladder" (y1 Main→Track 1 named "Main to 1", y2 Main→Track 2,
    /// y3 Loop→Track 1; no Loop→Track 2); "Sidings" (s2, then s1 as "sidings ", with no from or to). Yard: r9.
    /// </summary>
    private static RailwaySnapshot Layout() {
        RouteConfig[] routes = [
            new("A-to-B", []) { Name = "A to B", Area = "Main line" },
            new("s2", []) { Area = "Main line", Group = "Sidings" },
            new("y1", []) { Name = "Main to 1", Area = "Main line", Group = "Chelsea Yard ladder", From = "Main", To = "Track 1" },
            new("y2", []) { Area = "Main line", Group = "Chelsea Yard ladder", From = "Main", To = "Track 2" },
            new("s1", []) { Area = "Main line", Group = "sidings " },
            new("y3", []) { Area = "Main line", Group = "chelsea yard ladder", From = "Loop", To = "Track 1" },
            new("r9", []) { Area = "Yard" }
        ];
        var snapshot = FakeControl.SnapshotOf(connections: [new ConnectionConfig { Id = "sim", Plugin = "Simulator" }]);
        return snapshot with {
            Config = snapshot.Config with { Routes = routes },
            Routes = routes.Select(r => new RouteSnapshot(r.Id, r.Name, RouteState.Inactive)).ToList()
        };
    }
}
