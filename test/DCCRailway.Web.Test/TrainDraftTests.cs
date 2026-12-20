using DCCRailway.Service.Config;
using DCCRailway.Web.State;

namespace DCCRailway.Web.Test;

/// <summary>A train being built: locos and cars added, placed, moved and removed; what can still be added.</summary>
public class TrainDraftTests {
    private static readonly TrainConfig Local = new("local", ["gp9"], ["bx1", "hp1", "cab1"]) { Name = "Local" };

    [Test]
    public void Add_puts_a_loco_at_the_end_of_the_locos_and_a_car_at_the_end_of_the_cars() {
        var t = TrainDraft.Add(TrainDraft.Add(Local, ConfigKind.Locos, "sw1"), ConfigKind.Stock, "tk1");

        Assert.That((t.Locos, t.Stock), Is.EqualTo((new[] { "gp9", "sw1" }, new[] { "bx1", "hp1", "cab1", "tk1" })));
        Assert.That(t.Name, Is.EqualTo("Local"));
    }

    [Test]
    public void Adding_one_already_there_changes_nothing() =>
        Assert.That(TrainDraft.Add(Local, ConfigKind.Stock, "hp1").Stock, Is.EqualTo(new[] { "bx1", "hp1", "cab1" }));

    [Test]
    public void AddBefore_places_it_before_another() =>
        Assert.That(TrainDraft.AddBefore(Local, ConfigKind.Stock, "tk1", "cab1").Stock, Is.EqualTo(new[] { "bx1", "hp1", "tk1", "cab1" }));

    [Test]
    public void MoveBefore_moves_it_before_another() {
        Assert.That(TrainDraft.MoveBefore(Local, ConfigKind.Stock, "cab1", "bx1").Stock, Is.EqualTo(new[] { "cab1", "bx1", "hp1" }));
        Assert.That(TrainDraft.MoveBefore(Local, ConfigKind.Stock, "bx1", "cab1").Stock, Is.EqualTo(new[] { "hp1", "bx1", "cab1" }));
    }

    [Test]
    public void Move_up_and_down_stop_at_the_ends() {
        Assert.That(TrainDraft.Move(Local, ConfigKind.Stock, "hp1", -1).Stock, Is.EqualTo(new[] { "hp1", "bx1", "cab1" }));
        Assert.That(TrainDraft.Move(Local, ConfigKind.Stock, "hp1", 1).Stock, Is.EqualTo(new[] { "bx1", "cab1", "hp1" }));
        Assert.That(TrainDraft.Move(Local, ConfigKind.Stock, "bx1", -1).Stock, Is.EqualTo(new[] { "bx1", "hp1", "cab1" }));
        Assert.That(TrainDraft.Move(Local, ConfigKind.Stock, "cab1", 1).Stock, Is.EqualTo(new[] { "bx1", "hp1", "cab1" }));
    }

    [Test]
    public void Remove_takes_it_out() =>
        Assert.That(TrainDraft.Remove(Local, ConfigKind.Locos, "gp9").Locos, Is.Empty);

    [Test]
    public void Available_leaves_out_other_trains_and_this_one_and_matches_the_search() {
        var c = StockPagesTests.Layout().Config;
        c = c with { Stock = [.. c.Stock!, new StockConfig("tk1") { Type = "tank car", Name = "Tank" }], Trains = [new TrainConfig("local", ["gp9"], ["bx1"])] };
        var draft = new TrainConfig("new", [], ["hp1"]);

        Assert.Multiple(() => {
            Assert.That(TrainDraft.Available(c, draft, null, null).Select(a => (a.Kind, a.Id)), Is.EqualTo(new[] {
                (ConfigKind.Locos, "sw1"), (ConfigKind.Stock, "cab1"), (ConfigKind.Stock, "tk1")
            }));
            Assert.That(TrainDraft.Available(c, draft, null, "tank").Select(a => a.Id), Is.EqualTo(new[] { "tk1" }));
            // Editing "local" itself: its own locos and cars are in the draft, not in another train.
            Assert.That(TrainDraft.Available(c, new TrainConfig("local", [], []), "local", null).Select(a => a.Id), Does.Contain("gp9").And.Contain("bx1"));
        });
    }
}
