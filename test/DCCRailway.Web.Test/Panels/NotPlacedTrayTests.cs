using Bunit;
using DCCRailway.Service.Config;
using static DCCRailway.Web.Test.Fakes.EventuallyExtensions;
using static DCCRailway.Web.Test.Panels.PanelFixtures;

namespace DCCRailway.Web.Test.Panels;

/// <summary>The editor's "Not placed" tray: the layout's items no panel shows, placed on the drawing by a press or a typed cell.</summary>
[TestFixture]
public class NotPlacedTrayTests : PanelEditorFixture {
    /// <summary>A turnout piece naming no turnout at 1,1 of the yard's run.</summary>
    private static readonly PanelConfig Junction = Yard with { Pieces = [.. Yard.Pieces.Select(p => p.Col == 1 ? new PieceConfig("turnout-left", 1, 1) { Line = "main" } : p)] };

    private static string[] Tray(IRenderedComponent<DCCRailway.Web.Pages.PanelItem> cut, string group) =>
        [.. cut.FindAll($".dcc-tray-group[data-kind={group}] button").Select(b => b.TextContent.Trim())];

    private static void Arm(IRenderedComponent<DCCRailway.Web.Pages.PanelItem> cut, string label) =>
        Act(() => cut.FindAll(".dcc-tray button").First(b => b.TextContent.Trim() == label).Click());

    [Test]
    public async Task The_tray_groups_what_no_panel_shows() {
        var s = Railway([Yard with { Pieces = [.. Yard.Pieces, new PieceConfig("turnout-button", 0, 0) { Turnout = "t2" }] }, Loft]);
        Control.State = s with { Config = s.Config with { Signals = [new MastConfig("s1", "uk", []) { Name = "Home" }] } };
        var cut = await RenderAsync("panels/loft");

        Assert.Multiple(() => {
            Assert.That(cut.FindAll(".dcc-tray h3").Select(h => h.TextContent.Trim()), Is.EqualTo(new[] { "Turnouts", "Blocks", "Signals", "Routes" }));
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
        Assert.That(cut.Find(".dcc-tray button[aria-pressed=true]").TextContent.Trim(), Is.EqualTo("t1"));
        Press(cut, 1, 1);

        Assert.That(cut.FindAll(".dcc-tray button[aria-pressed=true]"), Is.Empty, "placed: no longer armed");
        await SaveAsync(cut);
        Assert.That(Sent().Pieces.Single(p => p.Col == 1).Turnout, Is.EqualTo("t1"));
        Assert.That(Sent().Pieces, Has.Count.EqualTo(4));
    }

    [Test]
    public async Task An_armed_turnout_on_a_plain_cell_becomes_a_turnout_button() {
        var cut = await RenderAsync("panels/loft");

        Arm(cut, "t1");
        Press(cut, 3, 0);

        await SaveAsync(cut);
        Assert.That(Sent().Pieces.Single() is { Type: "turnout-button", Col: 3, Row: 0, Turnout: "t1" });
    }

    [Test]
    public async Task An_armed_block_paints_the_track_pressed() {
        var cut = await RenderAsync("panels/yard");

        Arm(cut, "B");
        Press(cut, 2, 0); // no track: nothing happens, and B stays armed
        Assert.That(cut.Find(".dcc-tray button[aria-pressed=true]").TextContent.Trim(), Is.EqualTo("B"));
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
        Assert.That(cut.Find(".dcc-tray-group[data-kind=routes]").TextContent, Does.Contain("All on a panel"));
        Click(cut, "Undo");
        Assert.That(Tray(cut, "routes"), Is.EqualTo(new[] { "r1" }));
    }
}
