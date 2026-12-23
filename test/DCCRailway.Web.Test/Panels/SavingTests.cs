using Bunit;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using static DCCRailway.Web.Test.Fakes.EventuallyExtensions;
using static DCCRailway.Web.Test.Panels.PanelFixtures;

namespace DCCRailway.Web.Test.Panels;

/// <summary>The panel editor saves every change as it is made (§10: "Every change is saved as you make it").</summary>
public class SavingTests : PanelEditorFixture {
    private IEnumerable<IReadOnlyList<ConfigEdit>> Batches() =>
        Control.Calls.Where(c => c.Method == "EditAsync").Select(c => (IReadOnlyList<ConfigEdit>)c.Args[0]!);

    [Test]
    public async Task A_change_is_saved_without_pressing_save() {
        var cut = await RenderAsync("panels/yard");

        Change(cut, "Columns", "6");

        cut.Eventually(() => Assert.That(Batches().Single().OfType<ConfigEdit.Update>().Single().Id, Is.EqualTo("yard")), Wait);
        Assert.That(Sent().Cols, Is.EqualTo(6));
        Assert.That(cut.FindAll("button").Any(b => b.TextContent.Trim() == "Save"), Is.False, "no Save button");
        Assert.That(cut.Find(".dcc-autosave").TextContent.Trim(), Is.EqualTo("Every change is saved as you make it"));
    }

    [Test]
    public async Task Two_changes_save_as_two_updates_of_the_same_panel() {
        var cut = await RenderAsync("panels/yard");

        Change(cut, "Columns", "6");
        cut.Eventually(() => Assert.That(Batches().Count(), Is.EqualTo(1)), Wait);
        Change(cut, "Rows", "5");

        cut.Eventually(() => Assert.That(Batches().Count(), Is.EqualTo(2)), Wait);
        Assert.That(Batches().Last().Single(), Is.TypeOf<ConfigEdit.Update>());
        Assert.That((Sent().Cols, Sent().Rows), Is.EqualTo((6, 5)));
    }

    [Test]
    public async Task A_new_panel_is_added_then_updated() {
        var cut = await RenderAsync("add/panels");

        Type(cut, "Id", "shed");
        cut.Eventually(() => Assert.That(Batches().Single().Single(), Is.TypeOf<ConfigEdit.Add>()), Wait);
        Change(cut, "Columns", "7");

        cut.Eventually(() => Assert.That(Batches().Count(), Is.EqualTo(2)), Wait);
        var update = Batches().Last().OfType<ConfigEdit.Update>().Single();
        Assert.That((update.Id, Sent().Cols), Is.EqualTo(("shed", 7)));
    }

    [Test] // Review Focus 1
    public async Task A_change_made_while_saving_is_saved_after() {
        var cut = await RenderAsync("panels/yard");
        var held = new TaskCompletionSource();
        Control.OnCall = m => m == "EditAsync" ? held.Task : Task.CompletedTask;

        Change(cut, "Columns", "6");
        cut.Eventually(() => Assert.That(Batches().Count(), Is.EqualTo(1)), Wait);
        Change(cut, "Rows", "5");
        Assert.That(Batches().Count(), Is.EqualTo(1), "one save at a time");
        Control.OnCall = null;
        held.SetResult();

        cut.Eventually(() => Assert.That(Batches().Count(), Is.EqualTo(2)), Wait);
        Assert.That((Sent().Cols, Sent().Rows), Is.EqualTo((6, 5)));
    }

    [Test] // Review Focus 2
    public async Task A_refused_save_keeps_the_drawing_and_done_stays() {
        var cut = await RenderAsync("panels/yard");
        Control.EditReply = new EditResult(false, ["panels: yard: too big"], []);

        Change(cut, "Columns", "6");

        cut.Eventually(() => {
            Assert.That(cut.Markup, Does.Contain("too big"));
            Assert.That(cut.Find(".dcc-autosave").TextContent.Trim(), Is.EqualTo("Not saved: see below"));
        }, Wait);
        Assert.That(Value(cut, "Columns"), Is.EqualTo("6"));
        Click(cut, "Done");
        Assert.That(Nav.Uri, Does.EndWith("/panels/yard"));

        Control.EditReply = new EditResult(true, [], []);
        Change(cut, "Rows", "5");
        cut.Eventually(() => Assert.That(cut.Find(".dcc-autosave").TextContent.Trim(), Is.EqualTo("Every change is saved as you make it")), Wait);
    }

    [Test] // Review Focus 3
    public async Task Changed_elsewhere_stops_saving_until_a_choice() {
        var cut = await RenderAsync("panels/yard");
        Control.State = Railway([Yard with { Rows = 9 }, Loft]);
        await Control.RaiseAsync(new ConfigChanged(new HashSet<string> { "panels" }, []));
        cut.Eventually(() => Assert.That(cut.Markup, Does.Contain("changed elsewhere")), Wait);

        Change(cut, "Columns", "6");
        Assert.That(Batches(), Is.Empty);
        Assert.That(cut.Find(".dcc-autosave").TextContent.Trim(), Is.EqualTo("Not saved: it was changed elsewhere"));

        Click(cut, "Keep mine");
        cut.Eventually(() => Assert.That(Batches().Count(), Is.EqualTo(1)), Wait);
        Assert.That(Sent().Cols, Is.EqualTo(6));
    }

    [Test]
    public async Task Done_goes_back_to_the_panels_list() {
        var cut = await RenderAsync("panels/yard");
        Change(cut, "Columns", "6");
        cut.Eventually(() => Assert.That(Batches().Count(), Is.EqualTo(1)), Wait);

        Click(cut, "Done");

        cut.Eventually(() => Assert.That(Nav.Uri, Does.EndWith("/settings/panels")), Wait);
    }
}
