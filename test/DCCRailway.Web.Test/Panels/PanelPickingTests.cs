using Bunit;
using DCCRailway.Service.Config;
using Microsoft.AspNetCore.Components.Web;
using static DCCRailway.Web.Test.Fakes.EventuallyExtensions;

namespace DCCRailway.Web.Test.Panels;

/// <summary>
/// Picking and moving on the editor's drawing (2026-12-26): a press on any piece picks it and a drag moves it; Shift picks
/// several; a drag on empty grid draws a box that picks what it touches; the arrows move what is picked; several picked show
/// what they share. A label over track gives way to the track.
/// </summary>
[TestFixture]
public class PanelPickingTests : PanelEditorFixture {
    private static PointerEventArgs At((int Col, int Row) c, bool shift = false) =>
        new() { OffsetX = c.Col * 40 + 20, OffsetY = c.Row * 40 + 20, PointerId = 1, IsPrimary = true, ShiftKey = shift };

    private static void ShiftPress(IRenderedComponent<DCCRailway.Web.Pages.PanelItem> cut, int col, int row) {
        Act(() => cut.Find(".dcc-editor-pointer").PointerDown(At((col, row), shift: true)));
        Act(() => cut.Find(".dcc-editor-pointer").PointerUp(At((col, row), shift: true)));
    }

    private static int Picked(IRenderedComponent<DCCRailway.Web.Pages.PanelItem> cut) => cut.FindAll(".dcc-editor-selection").Count;

    [Test]
    public async Task A_drag_on_a_piece_not_yet_picked_moves_it() {
        var cut = await RenderAsync("panels/yard");

        Drag(cut, (3, 1), (3, 2));
        await SaveAsync(cut);

        Assert.That(Sent().Pieces[3] is { Col: 3, Row: 2 }, Is.True);
        Assert.That(PickedTitle(cut), Is.EqualTo("Straight at 3,2"));
    }

    [Test]
    public async Task While_dragging_the_pieces_show_where_they_would_go() {
        var cut = await RenderAsync("panels/yard");

        Act(() => cut.Find(".dcc-editor-pointer").PointerDown(At((3, 1))));
        Act(() => cut.Find(".dcc-editor-pointer").PointerMove(At((3, 2))));

        var ghost = cut.Find(".dcc-pe-ghost .dcc-pe-ghost-box");
        Assert.Multiple(() => {
            Assert.That(ghost.GetAttribute("style"), Does.Contain("left: 120px; top: 80px"));
            Assert.That(cut.Find(".dcc-pe-ghost").ClassList, Does.Not.Contain("dcc-pe-ghost--no"));
        });
        Act(() => cut.Find(".dcc-editor-pointer").PointerMove(At((2, 1))));
        Assert.That(cut.Find(".dcc-pe-ghost").ClassList, Does.Contain("dcc-pe-ghost--no"), "onto track that stays: shown as refused");
    }

    [Test]
    public async Task Shift_picks_several_and_shift_again_puts_one_back() {
        var cut = await RenderAsync("panels/yard");

        Press(cut, 0, 1);
        ShiftPress(cut, 1, 1);
        ShiftPress(cut, 2, 1);
        Assert.That(Picked(cut), Is.EqualTo(3));
        Assert.That(cut.Find(".dcc-group-fields h2").TextContent.Trim(), Is.EqualTo("3 pieces picked"));

        ShiftPress(cut, 1, 1);
        Assert.That(Picked(cut), Is.EqualTo(2));
    }

    [Test]
    public async Task A_box_drawn_on_empty_grid_picks_what_it_touches() {
        var cut = await RenderAsync("panels/yard");

        Act(() => cut.Find(".dcc-editor-pointer").PointerDown(At((1, 0))));
        Act(() => cut.Find(".dcc-editor-pointer").PointerMove(At((2, 2))));
        Assert.That(cut.Find(".dcc-pe-band").GetAttribute("style"), Does.Contain("left: 40px; top: 0px; width: 80px; height: 120px"));
        Act(() => cut.Find(".dcc-editor-pointer").PointerUp(At((2, 2))));

        Assert.Multiple(() => {
            Assert.That(Picked(cut), Is.EqualTo(2));
            Assert.That(cut.FindAll(".dcc-pe-band"), Is.Empty);
        });
    }

    [Test]
    public async Task A_click_on_empty_grid_unpicks() {
        var cut = await RenderAsync("panels/yard");
        Press(cut, 1, 1);

        Press(cut, 1, 0);

        Assert.That(Picked(cut), Is.EqualTo(0));
        Assert.That(cut.Find(".dcc-pe-side h2").TextContent.Trim(), Is.EqualTo("Panel"));
    }

    [Test]
    public async Task Several_picked_move_together() {
        var cut = await RenderAsync("panels/yard");
        Press(cut, 0, 1);
        ShiftPress(cut, 1, 1);

        Drag(cut, (1, 1), (1, 2));
        await SaveAsync(cut);

        Assert.That(Sent().Pieces.Select(p => (p.Col, p.Row)), Is.EqualTo(new[] { (0, 2), (1, 2), (2, 1), (3, 1) }));
        Assert.That(Picked(cut), Is.EqualTo(2), "still picked");
    }

    [Test]
    public async Task The_arrow_keys_move_what_is_picked() {
        var cut = await RenderAsync("panels/yard");
        Press(cut, 3, 1);

        Act(() => cut.Find(".dcc-editor-canvas").KeyDown("ArrowDown"));
        await SaveAsync(cut);

        Assert.That(Sent().Pieces[3] is { Col: 3, Row: 2 }, Is.True);
        Act(() => cut.Find(".dcc-editor-canvas").KeyDown("ArrowLeft"));
        cut.Eventually(() => Assert.That(Sent().Pieces[3] is { Col: 2, Row: 2 }, Is.True), Wait);
    }

    [Test]
    public async Task Delete_removes_everything_picked() {
        var cut = await RenderAsync("panels/yard");
        Press(cut, 0, 1);
        ShiftPress(cut, 3, 1);

        Act(() => cut.Find(".dcc-editor-canvas").KeyDown("Delete"));
        await SaveAsync(cut);

        Assert.That(Sent().Pieces.Select(p => p.Col), Is.EqualTo(new[] { 1, 2 }));
    }

    [Test]
    public async Task Ctrl_a_picks_every_piece() {
        var cut = await RenderAsync("panels/yard");

        Act(() => cut.Find(".dcc-editor-canvas").KeyDown(new KeyboardEventArgs { Key = "a", CtrlKey = true }));

        Assert.That(Picked(cut), Is.EqualTo(4));
    }

    [Test]
    public async Task A_change_to_several_is_made_to_each_as_one_step() {
        var cut = await RenderAsync("panels/yard");
        Press(cut, 0, 1);
        ShiftPress(cut, 1, 1);

        Act(() => cut.Find(".dcc-group-fields input[type=checkbox]").Change(true));
        await SaveAsync(cut);

        Assert.That(Sent().Pieces.Select(p => p.Hidden), Is.EqualTo(new bool?[] { true, true, null, null }));
        Click(cut, "Undo");
        cut.Eventually(() => Assert.That(Sent().Pieces.All(p => p.Hidden is null), Is.True), Wait);
    }

    [Test]
    public async Task A_label_over_track_gives_way_to_the_track_and_a_second_press_picks_the_label() {
        Panels = [Yard with { Pieces = [.. Yard.Pieces, new PieceConfig("text", 0, 1) { Width = 3, Text = "Main" }] }, Loft];
        var cut = await RenderAsync("panels/yard");

        Press(cut, 1, 1);
        Assert.That(PickedTitle(cut), Is.EqualTo("Straight at 1,1"));

        Press(cut, 1, 1);
        Assert.That(PickedTitle(cut), Is.EqualTo("Text at 0,1"));
    }

    [Test]
    public async Task Moving_the_pointer_over_the_drawing_does_not_redraw_the_page() {
        var cut = await RenderAsync("panels/yard");
        var before = cut.RenderCount;

        for (var c = 0; c < 4; c++) Act(() => cut.Find(".dcc-editor-pointer").PointerMove(At((c, 0))));

        Assert.That(cut.RenderCount, Is.EqualTo(before));
    }
}
