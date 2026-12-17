using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.Editing;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;

namespace DCCRailway.Web.Test;

[TestFixture]
public class ItemEditorTests {
    private FakeControl _control = null!;
    private RailwaySession _session = null!;

    [SetUp]
    public async Task SetUp() {
        _control = new FakeControl(FakeControl.SnapshotOf(turnouts: [T1()]));
        _session = Sessions.New(_control, new FakeServerHandler { TokenRequired = false });
        await _session.StartAsync(CancellationToken.None);
    }

    [TearDown]
    public async Task TearDown() {
        await _session.DisposeAsync();
        await _control.DisposeAsync();
    }

    private static TurnoutConfig T1() => new("t1", "sim", 1) { Name = "Main crossover", Note = "keep" };

    private static ConfigSnapshot With(params TurnoutConfig[] turnouts) => FakeControl.SnapshotOf(turnouts: turnouts).Config;

    private static ItemEditor<TurnoutConfig> Open(ConfigSnapshot opened, string? id = "t1") =>
        new(ConfigKind.Turnouts, id, (c, i) => c.Turnouts.FirstOrDefault(t => t.Id == i), opened);

    [Test]
    public void compareAs_hides_a_difference_it_removes() {
        var editor = new ItemEditor<TurnoutConfig>(ConfigKind.Turnouts, "t1", (c, i) => c.Turnouts.FirstOrDefault(t => t.Id == i), With(T1()),
            compareAs: t => t with { Note = null });

        editor.Refresh(With(T1() with { Note = "changed" }));
        Assert.That(editor.ChangedElsewhere, Is.False, "a difference compareAs removes is not a change");

        editor.Refresh(With(T1() with { Name = "Other" }));
        Assert.That(editor.ChangedElsewhere, Is.True, "any other difference still is");
    }

    [Test]
    public async Task beforeSave_is_applied_to_the_item_sent() {
        var form = new ItemForm<TurnoutConfig>(ConfigKind.Turnouts, "t1", With(T1()), (c, i) => c.Turnouts.FirstOrDefault(t => t.Id == i),
            _ => new TurnoutConfig("", "sim", 1), t => t.Id, t => t with { Name = Fields.Optional(t.Name) },
            beforeSave: (now, t) => t with { Note = now.Turnouts.First(x => x.Id == "t1").Note });
        form.Refresh(With(T1() with { Note = "from elsewhere" }));
        form.Item = form.Item with { Name = "  " };

        Assert.That((await form.SaveAsync(_session)).Saved, Is.True);

        var update = (ConfigEdit.Update)((IReadOnlyList<ConfigEdit>)_control.Calls.Last(c => c.Method == "EditAsync").Args[0]!).Single();
        Assert.That(update.Item.GetRawText(), Is.EqualTo(Edits.Item(T1() with { Name = null, Note = "from elsewhere" }).GetRawText()),
            "cleaned, then beforeSave with the config as last seen");
    }

    [Test]
    public void Opening_reads_the_item_and_a_missing_id_is_missing() {
        var editor = Open(With(T1()));
        var missing = Open(With(T1()), "t9");
        var adding = Open(With(T1()), null);

        Assert.Multiple(() => {
            Assert.That(editor.Original, Is.EqualTo(T1()));
            Assert.That(editor.Missing, Is.False);
            Assert.That(missing.Missing, Is.True);
            Assert.That(adding.OriginalId, Is.Null);
            Assert.That(adding.Missing, Is.False, "adding is not missing");
        });
    }

    [Test]
    public void Refresh_after_another_change_sets_changed_elsewhere_and_after_a_removal_removed_elsewhere() {
        var editor = Open(With(T1()));

        editor.Refresh(With(T1()));
        Assert.That(editor.ChangedElsewhere, Is.False, "the same item is no change");

        editor.Refresh(With(T1() with { Name = "Other" }));
        Assert.That(editor.ChangedElsewhere, Is.True);

        editor.Refresh(With());
        Assert.That(editor.RemovedElsewhere, Is.True);
    }

    [Test]
    public void While_busy_refresh_changes_nothing() {
        var editor = Open(With(T1()));
        _control.OnCall = _ => {
            editor.Refresh(With(T1() with { Name = "Saved by us" }));
            editor.Refresh(With());
            return Task.CompletedTask;
        };

        Assert.That(editor.SaveAsync(_session, "t1", T1() with { Name = "Saved by us" }, CancellationToken.None).Result, Is.True);
        Assert.Multiple(() => {
            Assert.That(editor.ChangedElsewhere, Is.False);
            Assert.That(editor.RemovedElsewhere, Is.False);
        });
    }

    [Test]
    public void Take_new_version_reads_the_item_again_and_clears_both() {
        var editor = Open(With(T1()));
        editor.Refresh(With(T1() with { Name = "Other" }));
        editor.TakeNewVersion(With(T1() with { Name = "Other" }));
        Assert.Multiple(() => {
            Assert.That(editor.ChangedElsewhere, Is.False);
            Assert.That(editor.Original!.Name, Is.EqualTo("Other"));
        });

        editor.Refresh(With());
        editor.TakeNewVersion(With());
        Assert.Multiple(() => {
            Assert.That(editor.RemovedElsewhere, Is.False);
            Assert.That(editor.ChangedElsewhere, Is.False);
        });
    }

    [Test]
    public async Task A_thrown_edit_gives_a_refused_result_with_its_message_and_false() {
        var editor = Open(With(T1()));
        _control.OnCall = _ => throw new HttpRequestException("the server did not answer");

        var saved = await editor.SaveAsync(_session, "t1", T1(), CancellationToken.None);

        Assert.Multiple(() => {
            Assert.That(saved, Is.False);
            Assert.That(editor.Result!.Applied, Is.False);
            Assert.That(editor.Result.Errors, Is.EqualTo(new[] { "the server did not answer" }));
            Assert.That(editor.Busy, Is.False);
        });
    }

    [Test]
    public async Task A_save_after_a_removal_sends_one_add() {
        var editor = Open(With(T1()));
        editor.Refresh(With());

        Assert.That(await editor.SaveAsync(_session, "t1", T1() with { Name = "Back" }, CancellationToken.None), Is.True);

        var edits = (IReadOnlyList<ConfigEdit>)_control.Calls.Single(c => c.Method == "EditAsync").Args[0]!;
        Assert.That(edits, Has.Count.EqualTo(1));
        Assert.That(edits[0], Is.InstanceOf<ConfigEdit.Add>());
    }

    [Test]
    public async Task Remove_sends_one_remove_of_the_original_id_and_a_refusal_is_kept() {
        var editor = Open(With(T1()));
        _control.EditReply = EditResult.Refused([new ConfigMessage("route A uses t1", "routes", "A")]);

        Assert.That(await editor.RemoveAsync(_session, CancellationToken.None), Is.False);

        var edits = (IReadOnlyList<ConfigEdit>)_control.Calls.Single(c => c.Method == "EditAsync").Args[0]!;
        Assert.Multiple(() => {
            Assert.That(edits, Is.EqualTo(new ConfigEdit[] { new ConfigEdit.Remove(ConfigKind.Turnouts, "t1") }));
            Assert.That(editor.Result!.Errors, Is.EqualTo(new[] { "route A uses t1" }));
        });
    }
}
