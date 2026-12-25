using Bunit;
using DCCRailway.Service.Config;
using Microsoft.AspNetCore.Components.Web;
using static DCCRailway.Web.Test.Fakes.EventuallyExtensions;

namespace DCCRailway.Web.Test.Panels;

/// <summary>The panel editor's page as §10 and §10b draw it: tabs, modes, zoom and Fit, and three columns.</summary>
public class PanelShapeTests : PanelEditorFixture {
    [Test]
    public async Task The_title_and_tabs_name_the_panel() {
        var cut = await RenderAsync("panels/yard");

        Assert.That(cut.Find("h1").TextContent.Trim(), Is.EqualTo("Editing panel · Yard"));
        var tabs = cut.FindAll("nav.dcc-pe-tabs a");
        Assert.That(tabs.Select(a => a.TextContent.Trim()), Is.EqualTo(new[] { "loft", "Yard", "+ Add a panel" }));
        Assert.That(tabs.Select(a => a.GetAttribute("href")), Is.EqualTo(new[] { "/panels/loft", "/panels/yard", "/add/panels" }));
        Assert.That(tabs.Single(a => a.GetAttribute("aria-current") == "page").TextContent.Trim(), Is.EqualTo("Yard"));
    }

    [Test]
    public async Task Adding_a_panel_is_titled_so() {
        var cut = await RenderAsync("add/panels");

        Assert.That(cut.Find("h1").TextContent.Trim(), Is.EqualTo("Add a panel"));
        Assert.That(cut.FindAll("nav.dcc-pe-tabs a[aria-current]"), Is.Empty);
    }

    [Test]
    public async Task The_modes_are_the_prototypes() {
        var cut = await RenderAsync("panels/yard");

        var modes = cut.FindAll("[role=toolbar][aria-label=Tools] .dcc-editor-tool[aria-pressed]").Select(b => b.TextContent.Trim());
        Assert.That(modes, Is.EqualTo(new[] { "Select and move", "Draw track", "Paint blocks", "Trace a route", "Erase" }));
        Assert.That(cut.Find("[role=toolbar][aria-label=Tools] button[aria-pressed=true]").TextContent.Trim(), Is.EqualTo("Select and move"));
        foreach (var name in new[] { "Undo", "Redo", "Zoom out", "Zoom in", "Fit" }) Assert.That(Button(cut, name), Is.Not.Null);
        Assert.That(cut.Find(".dcc-pe-zoom").TextContent.Trim(), Is.EqualTo("100%"));
        Assert.That(cut.Find(".dcc-pe-hint").TextContent.Trim(), Is.EqualTo("Select and move: pick a piece, drag it to move it."));
    }

    [Test]
    public async Task Each_mode_says_what_it_does() {
        var cut = await RenderAsync("panels/yard");

        Tool(cut, "Draw track");
        Assert.That(cut.Find(".dcc-pe-hint").TextContent.Trim(), Does.StartWith("Draw track: drag along the dots."));
        Tool(cut, "Erase");
        Assert.That(cut.Find(".dcc-pe-hint").TextContent.Trim(), Is.EqualTo("Erase: drag over pieces to remove them."));
        Tool(cut, "Trace a route");
        Assert.That(cut.Find(".dcc-pe-hint").TextContent.Trim(), Is.EqualTo("Trace a route: pick where it starts, then where it ends."));
    }

    [Test]
    public async Task Zoom_scales_the_cell_and_the_pointer() {
        var cut = await RenderAsync("panels/yard");

        for (var i = 0; i < 4; i++) Click(cut, "Zoom in");

        Assert.That(cut.Find(".dcc-pe-zoom").TextContent.Trim(), Is.EqualTo("200%"));
        Assert.That(Button(cut, "Zoom in").HasAttribute("disabled"), Is.True, "200% is the most");
        Assert.That(cut.Find(".dcc-editor-sheet").GetAttribute("style"), Does.Contain("width: 320px"));
        var at = new PointerEventArgs { OffsetX = 100, OffsetY = 100, PointerId = 1, IsPrimary = true };
        Act(() => cut.Find(".dcc-editor-pointer").PointerDown(at));
        Act(() => cut.Find(".dcc-editor-pointer").PointerUp(at));
        Assert.That(cut.Find(".dcc-editor-selection").GetAttribute("style"), Does.Contain("left: 80px; top: 80px"), "cell 1, 1 at 200%");
    }

    [Test]
    public async Task Fit_without_a_measure_is_100_percent() {
        var cut = await RenderAsync("panels/yard");
        Click(cut, "Zoom out");

        Click(cut, "Fit");

        cut.Eventually(() => Assert.That(cut.Find(".dcc-pe-zoom").TextContent.Trim(), Is.EqualTo("100%")), Wait);
    }

    [Test]
    public async Task Nothing_picked_shows_the_panels_own_fields() {
        var cut = await RenderAsync("panels/yard");

        var side = cut.Find(".dcc-pe-side");
        Assert.That(side.QuerySelectorAll("label").Select(l => l.TextContent.Trim()), Is.SupersetOf(new[] { "Id", "Name", "Order", "Columns", "Rows" }));
        Assert.That(Button(cut, "Grid: 4 × 3"), Is.Not.Null);

        Press(cut, 1, 1);

        Assert.That(HasField(cut, "Columns"), Is.False, "the picked piece in their place");
        Click(cut, "Grid: 4 × 3");
        Assert.That(HasField(cut, "Columns"), Is.True);
    }

    [Test]
    public async Task Paint_blocks_can_paint_a_line_instead() {
        var cut = await RenderAsync("panels/yard");
        Tool(cut, "Paint blocks");
        Assert.That(HasField(cut, "Paint with block"), Is.True);

        Act(() => cut.FindAll(".dcc-pe-paint label").Single(l => l.TextContent.Trim() == "Line").QuerySelector("input")!.Change(true));
        Change(cut, "Paint with line", "yard");
        Drag(cut, (0, 1), (1, 1));

        cut.Eventually(() => Assert.That(Sent().Pieces.Take(2).Select(p => p.Line), Is.All.EqualTo("yard")), Wait);
    }

    [Test]
    public async Task The_grid_is_dots() {
        var cut = await RenderAsync("panels/yard");

        var grid = cut.Find("svg.dcc-editor-grid");
        Assert.That(grid.QuerySelectorAll("pattern circle.dcc-pe-dot"), Has.Length.EqualTo(1));
        Assert.That(grid.QuerySelectorAll("line"), Is.Empty);
    }

    [Test]
    public async Task The_page_is_three_columns() {
        var cut = await RenderAsync("panels/yard");

        var pe = cut.Find(".dcc-pe");
        Assert.That(pe.Children.Select(c => c.ClassList.First()), Is.EqualTo(new[] { "dcc-pe-palette", "dcc-pe-main", "dcc-pe-side" }));
        Assert.That(cut.Find(".dcc-pe-main .dcc-plan-check"), Is.Not.Null);
    }
}
