using Bunit;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using static DCCRailway.Web.Test.Fakes.EventuallyExtensions;
using static DCCRailway.Web.Test.Panels.PanelFixtures;

namespace DCCRailway.Web.Test.Panels;

/// <summary>The panel editor's page: opened from the config, its fields, its drawing, undo and redo, saved as one batch.</summary>
[TestFixture]
public class PanelItemTests : PanelEditorFixture {
    [Test]
    public async Task Opening_a_panel_shows_its_fields_and_drawing() {
        var cut = await RenderAsync("panels/yard");

        Assert.Multiple(() => {
            Assert.That(cut.Find("h1").TextContent.Trim(), Is.EqualTo("Editing panel · Yard"));
            Assert.That(Field(cut, "Id").GetAttribute("value"), Is.EqualTo("yard"));
            Assert.That(Field(cut, "Name").GetAttribute("value"), Is.EqualTo("Yard"));
            Assert.That(Field(cut, "Columns").GetAttribute("value"), Is.EqualTo("4"));
            Assert.That(Field(cut, "Rows").GetAttribute("value"), Is.EqualTo("3"));
            Assert.That(cut.Find(".dcc-editor-sheet").GetAttribute("style"), Does.Contain("width: 160px"));
            Assert.That(cut.FindAll(".dcc-editor-sheet [inert] svg.dcc-panel [data-piece]"), Has.Count.EqualTo(4));
            Assert.That(cut.FindAll(".dcc-editor-grid pattern circle.dcc-pe-dot"), Has.Count.EqualTo(1), "a dot at every crossing");
            Assert.That(cut.FindAll(".dcc-editor-sheet [stroke-dasharray]"), Is.Empty, "the grid is solid: dashed means hidden track");
        });
    }

    [Test]
    public async Task Adding_a_panel_saves_one_add_edit() {
        var cut = await RenderAsync("add/panels");

        Type(cut, "Id", " loft ");
        await SaveAsync(cut);
        Type(cut, "Name", "Loft");
        cut.Eventually(() => Assert.That(Control.Calls.Count(c => c.Method == "EditAsync"), Is.EqualTo(2)), Wait);

        var first = (IReadOnlyList<ConfigEdit>)Control.Calls.First(c => c.Method == "EditAsync").Args[0]!;
        var edit = first.Single();
        Assert.That(edit, Is.InstanceOf<ConfigEdit.Add>());
        Assert.That(((ConfigEdit.Add)edit).Kind, Is.EqualTo(ConfigKind.Panels));
        Assert.That(SentEdits().Single(), Is.InstanceOf<ConfigEdit.Update>(), "the name, once added, is an update");
        Assert.That(Sent() is { Id: "loft", Name: "Loft", Cols: 12, Rows: 6 });
        Assert.That(Sent().Pieces, Is.Empty);
    }

    [Test]
    public async Task Renaming_and_resizing_save_one_batch() {
        var cut = await RenderAsync("panels/yard");

        Type(cut, "Id", "yard-2");
        await SaveAsync(cut);
        Assert.That(SentEdits().First(), Is.InstanceOf<ConfigEdit.Rename>());
        Change(cut, "Columns", "6");
        cut.Eventually(() => Assert.That(Control.Calls.Count(c => c.Method == "EditAsync"), Is.EqualTo(2)), Wait);

        Assert.That(SentEdits().Single(), Is.InstanceOf<ConfigEdit.Update>(), "renamed once: the next save updates yard-2");
        Assert.That(Sent() is { Id: "yard-2", Cols: 6, Rows: 3 });
        Assert.That(Sent().Pieces, Is.EqualTo(Yard.Pieces));
    }

    [Test]
    public async Task A_refused_save_shows_the_checker_and_keeps_the_drawing() {
        Control.EditReply = EditResult.Refused([new ConfigMessage("panel 'yard': piece 4 (straight) at 3,1 is outside the 2 × 3 grid", "panels", "yard")]);
        var cut = await RenderAsync("panels/yard");
        Change(cut, "Columns", "2");
        var address = Nav.Uri;

        cut.Eventually(() => Assert.That(cut.Find(".dcc-checker").TextContent, Does.Contain("piece 4 (straight) at 3,1 is outside the 2 × 3 grid")), Wait);
        Assert.Multiple(() => {
            Assert.That(Nav.Uri, Is.EqualTo(address), "the page stays");
            Assert.That(Field(cut, "Columns").GetAttribute("value"), Is.EqualTo("2"));
            Assert.That(Button(cut, "Undo").HasAttribute("disabled"), Is.False, "the history is kept");
        });
    }

    [Test]
    public async Task Shrinking_the_grid_lists_the_pieces_left_outside() {
        var cut = await RenderAsync("panels/yard");

        Change(cut, "Columns", "2");
        Act(() => cut.Find(".dcc-plan-check h2 button").Click()); // the plan check starts folded away

        var check = cut.Find(".dcc-plan-check");
        Assert.That(check.TextContent, Does.Contain("piece 3 (straight) at 2,1 is outside the 2 × 3 grid")
                                          .And.Contain("piece 4 (straight) at 3,1 is outside the 2 × 3 grid"));
    }

    [Test]
    public async Task Undo_and_redo_step_through_field_changes() {
        var cut = await RenderAsync("panels/yard");
        Assert.That(Button(cut, "Undo").HasAttribute("disabled"), Is.True);

        Change(cut, "Columns", "6");
        Change(cut, "Rows", "5");
        Act(() => Button(cut, "Undo").Click());
        Assert.That((Value(cut, "Columns"), Value(cut, "Rows")), Is.EqualTo(("6", "3")));
        Act(() => Button(cut, "Undo").Click());
        Assert.That((Value(cut, "Columns"), Value(cut, "Rows")), Is.EqualTo(("4", "3")));
        Assert.That(Button(cut, "Undo").HasAttribute("disabled"), Is.True);
        Act(() => Button(cut, "Redo").Click());
        Assert.That(Value(cut, "Columns"), Is.EqualTo("6"));
        Assert.That(cut.Find(".dcc-editor-sheet").GetAttribute("style"), Does.Contain("width: 240px"));
    }

    [Test]
    public async Task Undo_and_redo_save_the_drawing_as_it_is() {
        var cut = await RenderAsync("panels/yard");

        Change(cut, "Columns", "6");
        Act(() => Button(cut, "Undo").Click());
        cut.Eventually(() => Assert.That(Sent().Cols, Is.EqualTo(4)), Wait);
        Act(() => Button(cut, "Redo").Click());

        cut.Eventually(() => Assert.That(Sent().Cols, Is.EqualTo(6)), Wait);
        Assert.That(Control.Calls.Count(c => c.Method == "EditAsync"), Is.EqualTo(3));
    }

    [Test]
    public async Task A_change_elsewhere_shows_the_notice() {
        var cut = await RenderAsync("panels/yard");

        Control.State = Railway([Yard with { Cols = 9 }, Loft]);
        await Control.RaiseAsync(new ConfigChanged(new HashSet<string> { "panels" }, []));

        cut.Eventually(() => Assert.That(cut.Markup, Does.Contain("This panel was changed elsewhere after you opened it.")), Wait);
    }

    [Test]
    public async Task A_missing_panel_says_so() {
        var cut = await RenderAsync("panels/gone");

        cut.Eventually(() => Assert.That(cut.Markup, Does.Contain("There is no panel gone on this layout.")), Wait);
    }
}
