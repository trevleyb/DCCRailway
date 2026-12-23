using Bunit;
using DCCRailway.Service.Config;
using static DCCRailway.Web.Test.Fakes.EventuallyExtensions;
using static DCCRailway.Web.Test.Panels.PanelFixtures;

namespace DCCRailway.Web.Test.Panels;

/// <summary>
/// The editor's palette (§10b): the pieces in groups, searchable, with "Not placed" first (§10): the layout's items no panel shows.
/// Each is placed on the drawing by a press, a drag, or a typed cell.
/// </summary>
[TestFixture]
public class PaletteTests : PanelEditorFixture {
    /// <summary>A turnout piece naming no turnout at 1,1 of the yard's run.</summary>
    private static readonly PanelConfig Junction = Yard with { Pieces = [.. Yard.Pieces.Select(p => p.Col == 1 ? new PieceConfig("turnout-left", 1, 1) { Line = "main" } : p)] };

    private static string[] Tray(IRenderedComponent<DCCRailway.Web.Pages.PanelItem> cut, string group) =>
        [.. cut.FindAll($".dcc-pe-np[data-kind={group}] .dcc-pe-item .dcc-pe-name").Select(b => b.TextContent.Trim())];

    private static void Arm(IRenderedComponent<DCCRailway.Web.Pages.PanelItem> cut, string label) =>
        Act(() => cut.FindAll(".dcc-pe-item").First(b => b.QuerySelector(".dcc-pe-name")!.TextContent.Trim() == label).Click());

    private static string? ArmedName(IRenderedComponent<DCCRailway.Web.Pages.PanelItem> cut) =>
        cut.FindAll(".dcc-pe-item[aria-pressed=true] .dcc-pe-name").SingleOrDefault()?.TextContent.Trim();

    private static Microsoft.AspNetCore.Components.Web.DragEventArgs At(double x, double y) => new() { OffsetX = x, OffsetY = y };

    [Test]
    public async Task Groups_are_in_the_specs_order() {
        var cut = await RenderAsync("panels/loft");

        Assert.That(cut.FindAll(".dcc-pe-palette section.dcc-pe-group > h3").Select(h => h.TextContent.Trim()), Is.EqualTo(new[] {
            "Not placed, 5", "Track", "Tunnels and bridges", "Ends and links", "Turnouts", "Turntable", "Controls", "Signals", "Scenery"
        }));
        string[] Group(string g) => [.. cut.FindAll($"section.dcc-pe-group[data-group='{g}'] .dcc-pe-name").Select(e => e.TextContent.Trim())];
        Assert.Multiple(() => {
            Assert.That(Group("track"), Is.EqualTo(new[] { "Straight", "Corner", "Curve", "Diagonal", "Crossing" }));
            Assert.That(Group("tunnels"), Is.EqualTo(new[] { "Tunnel mouth", "Bridge" }));
            Assert.That(Group("ends"), Is.EqualTo(new[] { "End (T)", "End (dot)", "To a panel" }));
            Assert.That(Group("turnouts"), Is.EqualTo(new[] { "Right turnout", "Left turnout", "Wye", "3-way turnout", "Slip" }));
            Assert.That(Group("turntable"), Is.EqualTo(new[] { "Turntable" }));
            Assert.That(Group("controls"), Is.EqualTo(new[] { "Route", "Switch", "Button", "Light" }));
            Assert.That(Group("signals"), Is.EqualTo(new[] { "Signal" }));
            Assert.That(Group("scenery"), Is.EqualTo(new[] { "Tree", "Building", "Platform", "Water", "Text" }));
        });
        Assert.That(cut.FindAll(".dcc-pe-group[data-group=track] .dcc-pe-item svg"), Has.Count.EqualTo(5), "each piece is drawn");
        Assert.That(cut.FindAll(".dcc-pe-item[draggable=true]").Count, Is.EqualTo(cut.FindAll(".dcc-pe-item").Count));
    }

    [Test]
    public async Task Search_narrows_and_hides_empty_groups() {
        var cut = await RenderAsync("panels/loft");

        Act(() => cut.Find(".dcc-pe-palette input[type=search]").Input("TURN"));

        Assert.That(cut.FindAll("section.dcc-pe-group > h3").Select(h => h.TextContent.Trim()), Is.EqualTo(new[] { "Not placed, 2", "Turnouts", "Turntable" }));
        Assert.That(cut.FindAll(".dcc-pe-name").Select(e => e.TextContent.Trim()), Is.EqualTo(new[] {
            "t1", "t2", "Right turnout", "Left turnout", "Wye", "3-way turnout", "Slip", "Turntable"
        }));
        Act(() => cut.Find(".dcc-pe-palette input[type=search]").Input("zzz"));
        Assert.That(cut.Find(".dcc-pe-palette").TextContent, Does.Contain("No piece is called that."));
    }

    [Test]
    public async Task Not_placed_comes_first_with_counts() {
        var cut = await RenderAsync("panels/loft");

        var first = cut.Find(".dcc-pe-palette section.dcc-pe-group");
        Assert.That(first.GetAttribute("data-group"), Is.EqualTo("not-placed"));
        Assert.That(first.QuerySelector("p")!.TextContent.Trim(), Is.EqualTo("Things you have set up but not drawn. Drag one onto the track."));
        Assert.That(first.QuerySelectorAll("h4").Select(h => h.TextContent.Trim()), Is.EqualTo(new[] { "2 Turnouts", "2 Blocks", "1 Routes" }));
    }

    [Test]
    public async Task Clicking_a_piece_then_a_cell_places_it() {
        var cut = await RenderAsync("panels/loft");

        Arm(cut, "Wye");
        Assert.That(ArmedName(cut), Is.EqualTo("Wye"));
        Press(cut, 2, 1);

        await SaveAsync(cut);
        Assert.That(Sent().Pieces.Single() is { Type: "wye", Col: 2, Row: 1 });
        Arm(cut, "Wye");
        Assert.That(ArmedName(cut), Is.Null, "clicked again: put down");
    }

    [Test]
    public async Task Dragging_a_piece_shows_the_landing_cell_and_drops_it_there() {
        var cut = await RenderAsync("panels/loft");

        Act(() => cut.FindAll(".dcc-pe-item").First(b => b.QuerySelector(".dcc-pe-name")!.TextContent.Trim() == "Wye").DragStart());
        Act(() => cut.Find(".dcc-editor-pointer").DragOver(At(95, 90)));

        Assert.That(cut.Find(".dcc-pe-landing").GetAttribute("style"), Does.Contain("left: 80px; top: 80px"));
        Act(() => cut.Find(".dcc-editor-pointer").Drop(At(95, 90)));

        Assert.That(cut.FindAll(".dcc-pe-landing"), Is.Empty);
        await SaveAsync(cut);
        Assert.That(Sent().Pieces.Single() is { Type: "wye", Col: 2, Row: 2 });
        Assert.That(cut.Find("[role=toolbar][aria-label=Tools] button[aria-pressed=true]").TextContent.Trim(), Is.EqualTo("Select and move"));
        Assert.That(cut.Find(".dcc-editor-selection").GetAttribute("style"), Does.Contain("left: 80px; top: 80px"), "the piece dropped is picked");
    }

    [Test] // Review Focus 4
    public async Task A_drop_off_the_grid_places_nothing() {
        var cut = await RenderAsync("panels/loft");

        Act(() => cut.FindAll(".dcc-pe-item").First(b => b.QuerySelector(".dcc-pe-name")!.TextContent.Trim() == "Tree").DragStart());
        Act(() => cut.Find(".dcc-editor-pointer").DragOver(At(6 * 40 + 5, 10)));
        Assert.That(cut.FindAll(".dcc-pe-landing"), Is.Empty);
        Act(() => cut.Find(".dcc-editor-pointer").Drop(At(6 * 40 + 5, 10)));

        Assert.That(Drawn(cut), Is.EqualTo(0));
        Assert.That(Control.Calls.Any(c => c.Method == "EditAsync"), Is.False);
    }

    [Test]
    public async Task A_not_placed_turntable_can_be_placed() {
        var s = Railway([Yard, Loft]);
        Control.State = s with { Config = s.Config with { Turntables = [new TurntableConfig("tt") { Name = "Shed" }] } };
        var cut = await RenderAsync("panels/loft");

        Assert.That(Tray(cut, "turntables"), Is.EqualTo(new[] { "tt Shed" }));
        Arm(cut, "tt Shed");
        Press(cut, 1, 0);

        await SaveAsync(cut);
        Assert.That(Sent().Pieces.Single() is { Type: "turntable", Col: 1, Row: 0, Width: 3, Height: 3, Turntable: "tt" });
    }

    [Test]
    public async Task The_tray_groups_what_no_panel_shows() {
        var s = Railway([Yard with { Pieces = [.. Yard.Pieces, new PieceConfig("turnout-button", 0, 0) { Turnout = "t2" }] }, Loft]);
        Control.State = s with { Config = s.Config with { Signals = [new MastConfig("s1", "uk", []) { Name = "Home" }] } };
        var cut = await RenderAsync("panels/loft");

        Assert.Multiple(() => {
            Assert.That(cut.FindAll(".dcc-pe-np h4").Select(h => h.TextContent.Trim()), Is.EqualTo(new[] { "1 Turnouts", "2 Blocks", "1 Signals", "1 Routes" }));
            Assert.That(Tray(cut, "turnouts"), Is.EqualTo(new[] { "t1" }), "t2 is on the yard panel");
            Assert.That(Tray(cut, "blocks"), Is.EqualTo(new[] { "A", "B" }));
            Assert.That(Tray(cut, "signals"), Is.EqualTo(new[] { "s1 Home" }));
            Assert.That(Tray(cut, "routes"), Is.EqualTo(new[] { "r1" }));
        });
    }

    [Test]
    public async Task An_armed_turnout_goes_on_the_turnout_piece_pressed() {
        Panels = [Junction, Loft];
        var cut = await RenderAsync("panels/yard");

        Arm(cut, "t1");
        Assert.That(ArmedName(cut), Is.EqualTo("t1"));
        Press(cut, 1, 1);

        Assert.That(ArmedName(cut), Is.Null, "placed: no longer armed");
        await SaveAsync(cut);
        Assert.That(Sent().Pieces.Single(p => p.Col == 1).Turnout, Is.EqualTo("t1"));
        Assert.That(Sent().Pieces, Has.Count.EqualTo(4));
    }

    [Test]
    public async Task A_turnout_dragged_on_is_a_turnout_piece() {
        var cut = await RenderAsync("panels/loft");

        Arm(cut, "t1");
        Press(cut, 3, 0);

        await SaveAsync(cut);
        Assert.That(Sent().Pieces.Single() is { Type: "turnout-right", Col: 3, Row: 0, Turnout: "t1" });
    }

    [Test]
    public async Task An_armed_block_paints_the_track_pressed() {
        var cut = await RenderAsync("panels/yard");

        Arm(cut, "B");
        Press(cut, 2, 0); // no track: nothing happens, and B stays armed
        Assert.That(ArmedName(cut), Is.EqualTo("B"));
        Press(cut, 2, 1);

        await SaveAsync(cut);
        Assert.That(Sent().Pieces.Select(p => p.Block), Is.EqualTo(new[] { null, null, "B", null }));
    }

    [Test]
    public async Task An_armed_signal_or_route_becomes_a_piece() {
        var s = Railway([Yard, Loft]);
        Control.State = s with { Config = s.Config with { Signals = [new MastConfig("s1", "uk", [])] } };
        var cut = await RenderAsync("panels/loft");

        Arm(cut, "s1");
        Press(cut, 0, 0);
        Arm(cut, "r1");
        Press(cut, 1, 0);

        await SaveAsync(cut);
        Assert.That(Sent().Pieces.Select(p => (p.Type, p.Col, p.Signal, p.Route)), Is.EqualTo(new[] {
            ("signal", 0, (string?)"s1", (string?)null), ("route", 1, null, "r1")
        }));
        Assert.That(cut.Find(".dcc-piece-fields h2").TextContent.Trim(), Is.EqualTo("Route at 1,0"), "the piece placed is selected");
    }

    [Test]
    public async Task Place_here_places_at_the_typed_cell() {
        var cut = await RenderAsync("panels/loft");
        Assert.That(Button(cut, "Place here").HasAttribute("disabled"), Is.True, "nothing armed");

        Arm(cut, "r1");
        Change(cut, "Place at column", "4");
        Change(cut, "Place at row", "2");
        Click(cut, "Place here");

        await SaveAsync(cut);
        Assert.That(Sent().Pieces.Single() is { Type: "route", Col: 4, Row: 2, Route: "r1" });
    }

    [Test]
    public async Task A_placed_item_leaves_the_tray() {
        var cut = await RenderAsync("panels/loft");

        Arm(cut, "r1");
        Press(cut, 0, 0);

        Assert.That(Tray(cut, "routes"), Is.Empty);
        Assert.That(cut.Find("section.dcc-pe-group > h3").TextContent.Trim(), Is.EqualTo("Not placed, 4"));
        Click(cut, "Undo");
        Assert.That(Tray(cut, "routes"), Is.EqualTo(new[] { "r1" }));
    }
}
