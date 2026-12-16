using DCCRailway.Service.Config;
using DCCRailway.Service.Rules;

namespace DCCRailway.Service.Test;

/// <summary><see cref="SignalCatalogs.Of"/>: what each signal system and rule book offers an editor — its aspects, heads and patterns.</summary>
[TestFixture]
public class SignalCatalogTests {
    private static string Sample(string name) => Path.Combine(AppContext.BaseDirectory, "Samples", name);

    private static RailwayConfig DemoConfig() => ConfigLoader.Load(Sample("layout-demo"));

    /// <summary>A config whose only system is a rule book given as text (no files read).</summary>
    private static RailwayConfig WithBook(string path, string text) => new() {
        RuleBooks = [path],
        RuleBookTexts = new Dictionary<string, string>(StringComparer.Ordinal) { [path] = text },
    };

    [Test]
    public void The_demo_book_lists_its_aspects_heads_and_patterns() {
        var catalog = SignalCatalogs.Of(DemoConfig());   // samples/layout-demo loaded as a folder
        var demo = catalog.Systems.Single(s => s.Id == "demo");
        Assert.That(demo.RuleBook, Is.True);
        Assert.That(demo.Aspects, Is.EqualTo(new[] { "Clear", "Approach", "Medium to Clear", "Medium to Approach", "Stop" }));
        Assert.That(demo.Heads.Select(h => (h.Name, string.Join(",", h.Lamps))),
            Is.EqualTo(new[] { ("top", "green,yellow,red"), ("bottom", "red,green,yellow") }));  // first-seen order over the aspects
        Assert.That(demo.Patterns.Single(p => p.Name == "turnout-signal").Slots, Is.EqualTo(new[] {
            new SlotInfo("next", "block"), new SlotInfo("turnout", "turnout"), new SlotInfo("diverging", "block"),
            new SlotInfo("nextSignal", "signal"), new SlotInfo("divSignal", "signal") }));
    }

    [Test]
    public void A_signal_system_lists_its_aspects_and_heads_and_no_patterns() {
        var system = new SignalSystemConfig("three-lamp", new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> {
            ["Clear"] = new Dictionary<string, IReadOnlyDictionary<string, string>> { ["head1"] = new Dictionary<string, string> { ["green"] = "on" } },
            ["Stop"] = new Dictionary<string, IReadOnlyDictionary<string, string>> { ["head1"] = new Dictionary<string, string> { ["red"] = "on" } },
        });
        var config = new RailwayConfig { SignalSystems = [system] };

        var info = SignalCatalogs.Of(config).Systems.Single(s => s.Id == "three-lamp");

        Assert.Multiple(() => {
            Assert.That(info.RuleBook, Is.False);
            Assert.That(info.Aspects, Is.EqualTo(new[] { "Clear", "Stop" }));
            Assert.That(info.Heads.Select(h => (h.Name, string.Join(",", h.Lamps))), Is.EqualTo(new[] { ("head1", "green,red") }));
            Assert.That(info.Patterns, Is.Empty);
        });
    }

    [Test]
    public void Signal_systems_come_first_in_config_order_then_rule_books_by_name() {
        static SignalSystemConfig Empty(string id) => new(id, new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>>());
        const string Zeta = "book \"zeta\"\nstop \"Stop\"\naspects\n  Stop = top red\n";
        const string Alpha = "book \"alpha\"\nstop \"Stop\"\naspects\n  Stop = top red\n";
        var config = new RailwayConfig {
            SignalSystems = [Empty("sysB"), Empty("sysA")],
            RuleBooks = ["rules/zeta.rules", "rules/alpha.rules"],
            RuleBookTexts = new Dictionary<string, string>(StringComparer.Ordinal) {
                ["rules/zeta.rules"] = Zeta, ["rules/alpha.rules"] = Alpha,
            },
        };

        var ids = SignalCatalogs.Of(config).Systems.Select(s => s.Id).ToList();

        Assert.That(ids, Is.EqualTo(new[] { "sysB", "sysA", "alpha", "zeta" }));
    }

    [Test]
    public void A_book_that_does_not_load_is_listed_with_why() {
        const string Good = "book \"good\"\nstop \"Stop\"\naspects\n  Stop = top red\n";
        const string Broken = "book \"broken\"\nthis is not a rule\n";
        var config = new RailwayConfig {
            RuleBooks = ["rules/good.rules", "rules/broken.rules"],
            RuleBookTexts = new Dictionary<string, string>(StringComparer.Ordinal) {
                ["rules/good.rules"] = Good, ["rules/broken.rules"] = Broken,
            },
        };

        var systems = SignalCatalogs.Of(config).Systems;
        var broken = systems.Single(s => s.Id == "broken");

        Assert.Multiple(() => {
            Assert.That(systems.Select(s => s.Id), Does.Contain("good"), "the other books still listed");
            Assert.That(broken.RuleBook, Is.True);
            Assert.That(broken.Error, Is.Not.Null);
            Assert.That(broken.Aspects, Is.Empty);
            Assert.That(broken.Heads, Is.Empty);
            Assert.That(broken.Patterns, Is.Empty);
        });
    }
}
