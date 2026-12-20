using DCCRailway.Service.Config;
using DCCRailway.Web.Editing;

namespace DCCRailway.Web.Test;

/// <summary>A signal system as a grid: heads and their lamps, and aspects in order, each lamp off, on or flash.</summary>
public class SystemGridTests {
    private static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Head(string head, params (string Lamp, string State)[] lamps) =>
        new Dictionary<string, IReadOnlyDictionary<string, string>> { [head] = lamps.ToDictionary(l => l.Lamp, l => l.State) };

    private static SignalSystemConfig Saved() => new("three", new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> {
        ["Clear"] = Head("main", ("green", "on")),
        ["Stop"] = Head("main", ("red", "on"), ("yellow", "off"))
    });

    [Test]
    public void From_takes_heads_and_lamps_in_first_seen_order_and_the_union() {
        var g = SystemGrid.From(Saved());

        Assert.Multiple(() => {
            Assert.That(g.Heads.Select(h => h.Name), Is.EqualTo(new[] { "main" }));
            Assert.That(g.Heads[0].Lamps, Is.EqualTo(new[] { "green", "red", "yellow" }));
            Assert.That(g.Aspects.Select(a => a.Name), Is.EqualTo(new[] { "Clear", "Stop" }));
            Assert.That(g.State(g.Aspects[0], "main", "red"), Is.EqualTo("off"));
            Assert.That(g.State(g.Aspects[1], "main", "red"), Is.EqualTo("on"));
        });
    }

    [Test]
    public void ToConfig_writes_every_lamp_of_every_aspect_in_row_order() {
        var g = SystemGrid.From(Saved());
        (g.Aspects[0], g.Aspects[1]) = (g.Aspects[1], g.Aspects[0]);

        var c = g.ToConfig();

        Assert.Multiple(() => {
            Assert.That(c.Id, Is.EqualTo("three"));
            Assert.That(c.Aspects.Keys, Is.EqualTo(new[] { "Stop", "Clear" }));
            Assert.That(c.Aspects["Clear"]["main"], Is.EquivalentTo(new Dictionary<string, string> { ["green"] = "on", ["red"] = "off", ["yellow"] = "off" }));
            Assert.That(c.Aspects["Clear"]["main"].Keys, Is.EqualTo(new[] { "green", "red", "yellow" }));
        });
    }

    [Test]
    public void Renaming_a_lamp_carries_its_states() {
        var g = SystemGrid.From(Saved());
        g.RenameLamp(g.Heads[0], 1, "Red");

        Assert.Multiple(() => {
            Assert.That(g.Heads[0].Lamps, Is.EqualTo(new[] { "green", "Red", "yellow" }));
            Assert.That(g.State(g.Aspects[1], "main", "Red"), Is.EqualTo("on"));
        });
    }

    [Test]
    public void Renaming_a_head_carries_its_states() {
        var g = SystemGrid.From(Saved());
        g.RenameHead(g.Heads[0], "top");

        Assert.That(g.ToConfig().Aspects["Stop"]["top"]["red"], Is.EqualTo("on"));
    }

    [Test]
    public void Removing_a_lamp_or_head_drops_its_states() {
        var g = SystemGrid.From(Saved());
        g.RemoveLamp(g.Heads[0], 1);
        Assert.That(g.ToConfig().Aspects["Stop"]["main"].Keys, Is.EqualTo(new[] { "green", "yellow" }));

        g.RemoveHead(g.Heads[0]);
        Assert.That(g.ToConfig().Aspects["Stop"], Is.Empty);
    }

    [Test]
    public void Setting_a_state_is_kept() {
        var g = SystemGrid.From(Saved());
        g.Set(g.Aspects[0], "main", "yellow", "flash");

        Assert.That(g.ToConfig().Aspects["Clear"]["main"]["yellow"], Is.EqualTo("flash"));
    }

    [Test]
    public void Aspect_names_repeat_as_the_runtime_compares_them() {
        var g = SystemGrid.From(Saved());
        g.Aspects[0].Name = "Approach  Clear";
        g.Aspects[1].Name = " approach clear";

        Assert.That(g.Problem(), Is.EqualTo("two aspects are called Approach  Clear"));
    }

    [Test]
    public void Heads_with_no_aspects_cannot_be_saved() {
        var g = SystemGrid.From(Saved());
        g.Aspects.Clear();

        Assert.That(g.Problem(), Is.EqualTo("add an aspect: a signal system keeps its heads and lamps only in its aspects"));
    }

    [Test]
    public void Problem_names_blank_and_repeated_names() {
        string? With(Action<SystemGrid> change) {
            var g = SystemGrid.From(Saved());
            change(g);
            return g.Problem();
        }

        Assert.Multiple(() => {
            Assert.That(With(_ => { }), Is.Null);
            Assert.That(With(g => g.Id = " "), Is.EqualTo("the signal system has no id"));
            Assert.That(With(g => g.Aspects[0].Name = ""), Is.EqualTo("an aspect has no name"));
            Assert.That(With(g => g.Aspects[0].Name = "Stop"), Is.EqualTo("two aspects are called Stop"));
            Assert.That(With(g => g.Heads.Add(new SystemGrid.Head { Name = "main" })), Is.EqualTo("two heads are called main"));
            Assert.That(With(g => g.Heads.Add(new SystemGrid.Head { Name = " " })), Is.EqualTo("a head has no name"));
            Assert.That(With(g => g.RenameLamp(g.Heads[0], 0, "red")), Is.EqualTo("head main has two lamps called red"));
            Assert.That(With(g => g.Heads[0].Lamps.Add("")), Is.EqualTo("head main has a lamp with no colour"));
        });
    }
}
