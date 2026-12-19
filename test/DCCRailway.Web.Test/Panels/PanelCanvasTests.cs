using Bunit;
using DCCRailway.Service.Config;
using static DCCRailway.Web.Test.Fakes.EventuallyExtensions;

namespace DCCRailway.Web.Test.Panels;

/// <summary>Drawing on the editor's canvas: the tools, a stroke as one step, the selection and its fields.</summary>
[TestFixture]
public class PanelCanvasTests : PanelEditorFixture {
    [Test]
    public async Task Tools_are_pressed_buttons_in_a_toolbar() {
        var cut = await RenderAsync("panels/loft");

        var bar = cut.Find("[role=toolbar]");
        Assert.That(bar.GetAttribute("aria-label"), Is.EqualTo("Tools"));
        string[] Pressed() => [.. cut.FindAll("[role=toolbar] button[aria-pressed=true]").Select(b => b.TextContent.Trim())];
        Assert.That(cut.FindAll("[role=toolbar] button").Select(b => b.TextContent.Trim()), Is.EqualTo(new[] {
            "Select", "Track", "Erase", "Paint block", "Paint line", "Text", "Label", "Rectangle", "Circle", "Line shape", "Link", "Button", "Turnout button"
        }));
        Assert.That(cut.FindAll("[role=toolbar] button").All(b => b.GetAttribute("aria-pressed") is "true" or "false"), Is.True);
        Assert.That(Pressed(), Is.EqualTo(new[] { "Select" }));

        Tool(cut, "Track");

        Assert.That(Pressed(), Is.EqualTo(new[] { "Track" }));
    }

    [Test]
    public async Task The_track_tool_draws_a_stroke_as_one_undo_step() {
        var cut = await RenderAsync("panels/loft");
        Tool(cut, "Track");
        Change(cut, "Line for new track", "yard");

        Drag(cut, (0, 1), (1, 1), (2, 1), (3, 1));

        Assert.That(Drawn(cut), Is.EqualTo(4));
        Click(cut, "Undo");
        Assert.That(Drawn(cut), Is.EqualTo(0));
        Assert.That(Button(cut, "Undo").HasAttribute("disabled"), Is.True, "the stroke was one step");
        Click(cut, "Redo");
        await SaveAsync(cut);
        Assert.That(Sent().Pieces.Select(p => (p.Type, p.Col, p.Row, p.Line)), Is.EqualTo(new[] {
            ("straight", 0, 1, "yard"), ("straight", 1, 1, "yard"), ("straight", 2, 1, "yard"), ("straight", 3, 1, "yard")
        }));
    }

    [Test]
    public async Task A_fast_move_fills_the_cells_between() {
        var cut = await RenderAsync("panels/loft");
        Tool(cut, "Track");

        Drag(cut, (0, 3), (2, 1), (5, 1));

        await SaveAsync(cut);
        Assert.That(Sent().Pieces.Select(p => (p.Col, p.Row)), Is.EquivalentTo(new[] { (0, 3), (1, 2), (2, 1), (3, 1), (4, 1), (5, 1) }),
            "45° first, then straight on");
    }

    [Test]
    public async Task A_drag_that_grazes_a_corner_still_draws_the_diagonal() {
        var cut = await RenderAsync("panels/yard");
        Tool(cut, "Track");
        static Microsoft.AspNetCore.Components.Web.PointerEventArgs At(double x, double y) => new() { OffsetX = x, OffsetY = y, PointerId = 1 };

        // From the middle of 2,1 to the middle of 3,0, through the corner the four cells share, and just past it into 3,1.
        Act(() => cut.Find(".dcc-editor-pointer").PointerDown(At(100, 60)));
        foreach (var (x, y) in new[] { (110.0, 50.0), (120.0, 40.0), (121.0, 41.0), (130.0, 30.0), (140.0, 20.0) })
            Act(() => cut.Find(".dcc-editor-pointer").PointerMove(At(x, y)));
        Act(() => cut.Find(".dcc-editor-pointer").PointerUp(At(140, 20)));

        await SaveAsync(cut);
        Assert.That(Sent().Pieces.Select(p => (p.Type, p.Col, p.Row)), Is.EqualTo(new[] {
            ("straight", 0, 1), ("straight", 1, 1), ("turnout-left", 2, 1), ("straight", 3, 1), ("straight", 3, 0)
        }));
    }

    [Test]
    public async Task Erase_and_paint_follow_the_drag() {
        var cut = await RenderAsync("panels/yard");

        Tool(cut, "Paint block");
        Change(cut, "Paint with block", "A");
        Drag(cut, (0, 1), (1, 1));
        Tool(cut, "Paint line");
        Change(cut, "Paint with line", "yard");
        Drag(cut, (1, 1), (2, 1));
        Tool(cut, "Erase");
        Drag(cut, (3, 1), (3, 2));

        await SaveAsync(cut);
        Assert.That(Sent().Pieces.Select(p => (p.Col, p.Block, p.Line)), Is.EqualTo(new[] {
            (0, (string?)"A", (string?)"main"), (1, "A", "yard"), (2, null, "yard")
        }));
    }

    [Test]
    public async Task Select_picks_the_topmost_piece_and_shows_its_fields() {
        Panels = [Yard with { Pieces = [.. Yard.Pieces, new PieceConfig("label", 1, 1) { Text = "1" }] }, Loft];
        var cut = await RenderAsync("panels/yard");
        Assert.That(cut.FindAll(".dcc-editor-selection"), Is.Empty);

        Press(cut, 1, 1);

        Assert.Multiple(() => {
            Assert.That(cut.Find(".dcc-piece-fields h2").TextContent.Trim(), Is.EqualTo("Label at 1,1"));
            Assert.That(Value(cut, "Words"), Is.EqualTo("1"));
            Assert.That(cut.Find(".dcc-editor-selection").GetAttribute("style"), Does.Contain("left: 40px; top: 40px; width: 40px; height: 40px"));
        });

        Press(cut, 0, 1);

        Assert.Multiple(() => {
            Assert.That(cut.Find(".dcc-piece-fields h2").TextContent.Trim(), Is.EqualTo("Straight at 0,1"));
            Assert.That(Field(cut, "Line").QuerySelector("option[selected]")?.GetAttribute("value") ?? Field(cut, "Line").GetAttribute("value"), Is.EqualTo("main"));
        });

        Press(cut, 2, 0);

        Assert.That(cut.FindAll(".dcc-piece-fields"), Is.Empty, "pressing an empty cell selects nothing");
    }

    [Test]
    public async Task Rotate_and_delete_act_on_the_selection_and_undo() {
        var cut = await RenderAsync("panels/yard");
        Assert.That((Button(cut, "Rotate").HasAttribute("disabled"), Button(cut, "Delete").HasAttribute("disabled")), Is.EqualTo((true, true)));
        Press(cut, 0, 1);

        Click(cut, "Rotate");
        Assert.That(cut.Find(".dcc-piece-fields").TextContent, Does.Contain("Turned 45°"));
        Click(cut, "Delete");
        Assert.That(Drawn(cut), Is.EqualTo(3));
        Assert.That(cut.FindAll(".dcc-piece-fields"), Is.Empty);

        Click(cut, "Undo");
        Assert.That(Drawn(cut), Is.EqualTo(4));
        Click(cut, "Undo");
        await SaveAsync(cut);
        Assert.That(Sent().Pieces, Is.EqualTo(Yard.Pieces));
    }

    [Test]
    public async Task Editing_a_field_is_one_step() {
        Panels = [Yard with { Pieces = [
            new PieceConfig("turnout-left", 0, 1) { Line = "main" }, new PieceConfig("text", 2, 0) { Text = "Up", Width = 2 },
            new PieceConfig("button", 0, 2) { Name = "B1" }
        ] }, Loft];
        var cut = await RenderAsync("panels/yard");

        Press(cut, 0, 1);
        Change(cut, "Turnout", "t1");
        Press(cut, 3, 0);
        Change(cut, "Words", "Down");
        Press(cut, 0, 2);
        Click(cut, "Add a turnout");
        Change(cut, "Turnout 1", "t2");
        Change(cut, "When on 1", "thrown");
        Change(cut, "When off 1", "closed");

        await SaveAsync(cut);
        var sent = Sent().Pieces;
        Assert.Multiple(() => {
            Assert.That(sent[0].Turnout, Is.EqualTo("t1"));
            Assert.That(sent[1].Text, Is.EqualTo("Down"));
            Assert.That(sent[2].Turnouts, Is.EqualTo(new[] { new PieceTurnoutAction("t2") { WhenOn = "thrown", WhenOff = "closed" } }));
        });
        Click(cut, "Undo");
        Assert.That((Field(cut, "When on 1").GetAttribute("value"), Field(cut, "When off 1").GetAttribute("value")), Is.EqualTo(("thrown", "")),
            "the button stays selected, and only its last change is undone");
    }

    [Test]
    public async Task A_scenery_tool_places_and_selects_its_piece() {
        var cut = await RenderAsync("panels/loft");
        Tool(cut, "Text");

        Press(cut, 2, 0);

        Assert.Multiple(() => {
            Assert.That(Drawn(cut), Is.EqualTo(1));
            Assert.That(cut.Find(".dcc-piece-fields h2").TextContent.Trim(), Is.EqualTo("Text at 2,0"));
        });
        Click(cut, "Undo");
        Assert.That((Drawn(cut), Button(cut, "Undo").HasAttribute("disabled")), Is.EqualTo((0, true)));
    }

    [Test]
    public async Task A_link_takes_the_panel_chosen() {
        var cut = await RenderAsync("panels/loft");
        Tool(cut, "Link");
        Change(cut, "New links lead to", "yard");

        Press(cut, 0, 0);

        await SaveAsync(cut);
        Assert.That(Sent().Pieces.Single() is { Type: "link", Panel: "yard" });
    }
}
