using Bunit;
using DCCRailway.Service.Config;
using Microsoft.AspNetCore.Components.Web;
using static DCCRailway.Web.Test.Fakes.EventuallyExtensions;

namespace DCCRailway.Web.Test.Panels;

/// <summary>The picked piece (§10b): at the side its name, cell and fields; turn, flip, resize, move, copy and remove.</summary>
public class PickedTests : PanelEditorFixture {
    /// <summary>The yard's run with a left turnout at 1,1 tied to t1, and a 3-wide platform along row 2.</summary>
    private static readonly PanelConfig Picking = Yard with {
        Pieces = [
            new PieceConfig("straight", 0, 1) { Line = "main" }, new PieceConfig("turnout-left", 1, 1) { Line = "main", Turnout = "t1" },
            new PieceConfig("straight", 2, 1) { Line = "main" }, new PieceConfig("straight", 3, 1) { Line = "main" },
            new PieceConfig("platform", 0, 2) { Width = 3 }
        ]
    };

    private async Task<IRenderedComponent<DCCRailway.Web.Pages.PanelItem>> PickAsync(int col, int row) {
        Panels = [Picking, Loft];
        var cut = await RenderAsync("panels/yard");
        Press(cut, col, row);
        return cut;
    }

    private static void Key(IRenderedComponent<DCCRailway.Web.Pages.PanelItem> cut, string key, bool shift = false) =>
        Act(() => cut.Find(".dcc-editor-canvas").KeyDown(new KeyboardEventArgs { Key = key, ShiftKey = shift }));

    private static PointerEventArgs At(double x, double y) => new() { OffsetX = x, OffsetY = y, PointerId = 1, IsPrimary = true };

    [Test]
    public async Task The_side_panel_names_the_piece_and_its_cell() {
        var cut = await PickAsync(1, 1);

        var side = cut.Find(".dcc-pe-side");
        Assert.That(side.QuerySelector("h2")!.TextContent.Trim(), Is.EqualTo("Left turnout"));
        Assert.That(side.QuerySelector(".dcc-pe-cell")!.TextContent.Trim(), Is.EqualTo("Cell 1, 1 on Yard"));
        Assert.That(side.QuerySelector(".dcc-pe-facing")!.TextContent.Trim(), Is.EqualTo("facing 0°"));
        foreach (var name in new[] { "⟲ 45°", "⟳ 45°", "Flip (F)", "Copy", "Remove (Del)" }) Assert.That(Button(cut, name), Is.Not.Null, name);
        Assert.That(side.TextContent, Does.Contain("Show its number").And.Contain("Hidden (under scenery or in a tunnel)"));
    }

    [Test]
    public async Task Turn_buttons_and_R_turn_45() {
        var cut = await PickAsync(1, 1);

        Click(cut, "⟳ 45°");
        Assert.That(cut.Find(".dcc-pe-facing").TextContent.Trim(), Is.EqualTo("facing 45°"));
        Key(cut, "r");
        Assert.That(cut.Find(".dcc-pe-facing").TextContent.Trim(), Is.EqualTo("facing 90°"));
        Key(cut, "R", shift: true);
        Click(cut, "⟲ 45°");
        Assert.That(cut.Find(".dcc-pe-facing").TextContent.Trim(), Is.EqualTo("facing 0°"));
        Act(() => cut.Find("button.dcc-pe-turn").Click());

        await SaveAsync(cut);
        Assert.That(Sent().Pieces[1].Rotation, Is.EqualTo(45));
    }

    [Test]
    public async Task F_flips() {
        var cut = await PickAsync(1, 1);

        Key(cut, "f");

        await SaveAsync(cut);
        Assert.That(Sent().Pieces[1].Flip, Is.True);
        Click(cut, "Flip (F)");
        cut.Eventually(() => Assert.That(Sent().Pieces[1].Flip, Is.Null), Wait);
    }

    [Test]
    public async Task Delete_removes() {
        var cut = await PickAsync(1, 1);

        Key(cut, "Delete");

        Assert.That(Drawn(cut), Is.EqualTo(4));
        Assert.That(cut.FindAll(".dcc-piece-fields"), Is.Empty);
        Press(cut, 0, 1);
        Click(cut, "Remove (Del)");
        Assert.That(Drawn(cut), Is.EqualTo(3));
        Key(cut, "Escape");
    }

    [Test]
    public async Task Escape_unpicks_and_puts_down() {
        var cut = await PickAsync(1, 1);

        Key(cut, "Escape");
        Assert.That(cut.FindAll(".dcc-editor-selection"), Is.Empty);
        Tool(cut, "Tree");
        Key(cut, "Escape");
        Assert.That(cut.FindAll(".dcc-pe-item[aria-pressed=true]"), Is.Empty);
        Assert.That(cut.Find("[role=toolbar][aria-label=Tools] button[aria-pressed=true]").TextContent.Trim(), Is.EqualTo("Select and move"));
    }

    [Test]
    public async Task Copy_adds_one_beside() {
        var cut = await PickAsync(3, 1);

        Click(cut, "Copy");

        await SaveAsync(cut);
        Assert.That(Sent().Pieces, Has.Count.EqualTo(6));
        Assert.That(cut.Find(".dcc-pe-cell").TextContent.Trim(), Is.EqualTo("Cell 0, 0 on Yard"), "the copy, picked: row 1 is full, so the first free cell");
    }

    [Test]
    public async Task A_platform_resizes_by_buttons_and_by_its_corner() {
        var cut = await PickAsync(0, 2);

        Assert.That(cut.Find(".dcc-pe-size").TextContent, Does.Contain("3 wide").And.Contain("1 high"));
        Click(cut, "Narrower");
        Assert.That(cut.Find(".dcc-pe-size").TextContent, Does.Contain("2 wide"));
        Act(() => cut.Find(".dcc-pe-resize").PointerDown(At(0, 0)));
        Act(() => cut.Find(".dcc-editor-pointer").PointerMove(At(3 * 40 + 30, 2 * 40 + 30)));
        Act(() => cut.Find(".dcc-editor-pointer").PointerUp(At(3 * 40 + 30, 2 * 40 + 30)));

        await SaveAsync(cut);
        Assert.That(Sent().Pieces[4] is { Width: 4, Height: 1 }, Is.True, "dragged to column 3");
        Assert.That(cut.FindAll(".dcc-pe-resize"), Has.Count.EqualTo(1));
    }

    [Test] // Review Focus 4
    public async Task Resizing_stops_at_the_grid_edge() {
        var cut = await PickAsync(0, 2);

        for (var i = 0; i < 3; i++) Click(cut, "Wider");
        Click(cut, "Deeper");

        Assert.That(cut.Find(".dcc-pe-size").TextContent, Does.Contain("4 wide").And.Contain("1 high"));
        Assert.That(Button(cut, "Wider").HasAttribute("disabled"), Is.True);
    }

    [Test]
    public async Task Track_has_no_size_or_corner_handle() {
        var cut = await PickAsync(0, 1);

        Assert.That(cut.FindAll(".dcc-pe-size, .dcc-pe-resize"), Is.Empty);
        Assert.That(cut.FindAll("button.dcc-pe-turn"), Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Dragging_the_picked_piece_moves_it() {
        var cut = await PickAsync(0, 2);

        Drag(cut, (1, 2), (2, 0));

        await SaveAsync(cut);
        Assert.That(Sent().Pieces[4] is { Col: 1, Row: 0, Width: 3 }, Is.True, "moved by the cells dragged: one right, two up");
    }

    [Test] // Review Focus 5
    public async Task A_track_piece_cannot_be_moved_onto_track() {
        var cut = await PickAsync(0, 1);

        Drag(cut, (0, 1), (2, 1));

        Assert.That(Control.Calls.Any(c => c.Method == "EditAsync"), Is.False, "nothing changed");
        Assert.That(cut.Find(".dcc-pe-hint").TextContent.Trim(), Is.EqualTo("Track cannot go on track."));
    }

    [Test]
    public async Task Show_its_number_hides_the_turnouts_number() {
        var cut = await PickAsync(1, 1);
        Assert.That(cut.FindAll(".dcc-editor-art .dcc-turnout-number text"), Has.Count.EqualTo(1));

        Act(() => cut.FindAll(".dcc-pe-side label").Single(l => l.TextContent.Trim() == "Show its number").QuerySelector("input")!.Change(false));

        Assert.That(cut.FindAll(".dcc-editor-art .dcc-turnout-number text"), Is.Empty);
        await SaveAsync(cut);
        Assert.That(Sent().Pieces[1].ShowNumber, Is.False);
    }

    [Test] // review 7: a mode puts down a Not placed item
    public async Task A_mode_puts_down_what_was_picked_up() {
        Panels = [Picking, Loft];
        var cut = await RenderAsync("panels/yard");
        Act(() => cut.FindAll(".dcc-pe-item").First(b => b.QuerySelector(".dcc-pe-name")!.TextContent.Trim() == "r1").Click());

        Tool(cut, "Draw track");

        Assert.That(cut.FindAll(".dcc-pe-item[aria-pressed=true]"), Is.Empty);
        Assert.That(cut.Find(".dcc-editor-pointer").GetAttribute("data-draws"), Is.EqualTo("true"));
    }

    [Test] // review 9: Cmd+R and Ctrl+F are the browser's
    public async Task Keys_with_cmd_or_ctrl_are_left_to_the_browser() {
        var cut = await PickAsync(1, 1);

        Act(() => cut.Find(".dcc-editor-canvas").KeyDown(new KeyboardEventArgs { Key = "r", MetaKey = true }));
        Act(() => cut.Find(".dcc-editor-canvas").KeyDown(new KeyboardEventArgs { Key = "f", CtrlKey = true }));

        Assert.That(cut.Find(".dcc-pe-facing").TextContent.Trim(), Is.EqualTo("facing 0°"));
        Assert.That(Control.Calls.Any(c => c.Method == "EditAsync"), Is.False);
    }
}
