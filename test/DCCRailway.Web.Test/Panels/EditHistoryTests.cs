using DCCRailway.Service.Config;
using DCCRailway.Web.Panels;

namespace DCCRailway.Web.Test.Panels;

/// <summary>The editor's undo and redo, kept for the page visit.</summary>
[TestFixture]
public class EditHistoryTests {
    private static PanelConfig P(int cols) => new("p", cols, 2, []);

    [Test]
    public void Do_then_undo_then_redo() {
        var h = new EditHistory(P(1));
        Assert.That((h.CanUndo, h.CanRedo), Is.EqualTo((false, false)));

        h.Do(P(2));
        h.Do(P(3));
        h.Undo();
        Assert.That((h.Current.Cols, h.CanUndo, h.CanRedo), Is.EqualTo((2, true, true)));
        h.Undo();
        Assert.That((h.Current.Cols, h.CanUndo), Is.EqualTo((1, false)));
        h.Undo(); // nothing to undo: nothing happens
        Assert.That(h.Current.Cols, Is.EqualTo(1));
        h.Redo();
        h.Redo();
        Assert.That((h.Current.Cols, h.CanRedo), Is.EqualTo((3, false)));
    }

    [Test]
    public void A_new_change_clears_redo() {
        var h = new EditHistory(P(1));
        h.Do(P(2));
        h.Undo();

        h.Do(P(5));

        Assert.That((h.Current.Cols, h.CanRedo), Is.EqualTo((5, false)));
    }

    [Test]
    public void The_same_panel_again_is_not_a_step() {
        var h = new EditHistory(P(1));

        h.Do(P(1)); // equal, though not the same object

        Assert.That(h.CanUndo, Is.False);
    }

    [Test]
    public void At_most_100_steps_are_kept() {
        var h = new EditHistory(P(1));
        for (var i = 2; i <= 150; i++) h.Do(P(i));

        var undone = 0;
        while (h.CanUndo) {
            h.Undo();
            undone++;
        }

        Assert.That((undone, h.Current.Cols), Is.EqualTo((100, 50)));
    }

    [Test]
    public void Typing_in_one_field_is_one_step() {
        var h = new EditHistory(P(1));

        h.Do(P(2), "name");
        h.Do(P(3), "name");
        h.Do(P(4), "id");
        h.Undo();

        Assert.That(h.Current.Cols, Is.EqualTo(3));
        h.Undo();
        Assert.That((h.Current.Cols, h.CanUndo), Is.EqualTo((1, false)));
    }

    [Test]
    public void Typing_after_an_undo_is_a_new_step() {
        var h = new EditHistory(P(1));
        h.Do(P(2), "name");
        h.Undo();

        h.Do(P(3), "name");
        h.Undo();

        Assert.That(h.Current.Cols, Is.EqualTo(1));
    }
}
