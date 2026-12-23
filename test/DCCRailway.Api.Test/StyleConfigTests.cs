using DCCRailway.Service.Config;

namespace DCCRailway.Api.Test;

/// <summary>The built-in styles as the 2026-12-23 prototype draws them (its PG table), their words for states and set-route look.</summary>
[TestFixture]
public class StyleConfigTests {
    private static StyleConfig Built(string id) => Styles.BuiltIn.Single(s => s.Id == id);

    [TestCase("cobalt", "#17202B", "#1B3BB0", "#EAF0FF", "#DCE6FF", "#142C85", "#B7C6F5", "#FFFFFF", "#3F4E63", "#A9B4C4")]
    [TestCase("orange", "#2A2420", "#B4460A", "#FFF0E6", "#FFE1CC", "#8A3406", "#F7C29F", "#FFFFFF", "#4A4440", "#BDB4AD")]
    [TestCase("heritage", "#16352A", "#134A33", "#E7F1EB", "#D3E7DB", "#0F3D2A", "#A8CBB7", "#FFFDF8", "#3B4A3F", "#B5B9A8")]
    [TestCase("transit", "#0E2A33", "#075159", "#E3F3F4", "#CBE9EB", "#06454C", "#9FD1D5", "#FFFFFF", "#0B7480", "#E39AB4")]
    public void Every_built_in_style_has_the_prototypes_shades(string id, string topbar, string edge, string soft, string onBg, string onInk,
                                                               string softEdge, string card, string track, string trackSoft) =>
        Assert.That(Built(id).Shades, Is.EqualTo(new StyleShades(topbar, edge, soft, onBg, onInk, softEdge, card, track, trackSoft)));

    [Test]
    public void Heritage_says_normal_and_reverse() {
        Assert.Multiple(() => {
            Assert.That(WordChoices.Pick(Built("heritage").Words?.Turnout, WordChoices.Turnout), Is.EqualTo("normal-reverse"));
            foreach (var id in new[] { "cobalt", "orange", "transit" })
                Assert.That(WordChoices.Pick(Built(id).Words?.Turnout, WordChoices.Turnout), Is.EqualTo("closed-thrown"), id);
        });
    }

    [Test]
    public void Cobalts_words_are_the_prototypes_table() =>
        Assert.That(WordChoices.Default, Is.EqualTo(new StyleWords {
            Turnout = "closed-thrown", Sensor = "occupied-free", Block = "occupied-free", Light = "on-off", Power = "on-off", NotKnown = "not-known"
        }));

    [Test]
    public void Every_built_in_draws_a_set_route_as_a_soft_band() =>
        Assert.That(Styles.BuiltIn.Select(s => s.RouteLook), Is.All.EqualTo(Styles.Band));

    [Test]
    public void The_word_choices_are_the_prototypes() {
        Assert.Multiple(() => {
            Assert.That(WordChoices.Turnout.Select(c => (c.Key, c.On, c.Off)), Is.EqualTo(new[] {
                ("closed-thrown", "Closed", "Thrown"), ("normal-reverse", "Normal", "Reverse"), ("straight-diverging", "Straight", "Diverging"), ("main-turnout", "Main", "Turnout") }));
            Assert.That(WordChoices.Sensor.Select(c => c.Key), Is.EqualTo(new[] { "on-off", "occupied-free", "active-inactive", "high-low" }));
            Assert.That(WordChoices.Block.Select(c => (c.On, c.Off)), Is.EqualTo(new[] { ("Occupied", "Free"), ("Occupied", "Clear"), ("Busy", "Empty") }));
            Assert.That(WordChoices.Light.Select(c => (c.On, c.Off)), Is.EqualTo(new[] { ("On", "Off"), ("Lit", "Dark") }));
            Assert.That(WordChoices.Power.Select(c => (c.On, c.Off)), Is.EqualTo(new[] { ("On", "Off"), ("Live", "Dead") }));
            Assert.That(WordChoices.NotKnown.Select(c => (c.Key, c.On)), Is.EqualTo(new[] { ("not-known", "Not known"), ("unknown", "Unknown"), ("question", "?") }));
        });
    }

    [Test]
    public void Pick_gives_the_first_choice_for_none_or_one_not_in_the_list() {
        Assert.Multiple(() => {
            Assert.That(WordChoices.Pick(null, WordChoices.Light), Is.EqualTo("on-off"));
            Assert.That(WordChoices.Pick("glowing", WordChoices.Light), Is.EqualTo("on-off"));
            Assert.That(WordChoices.Pick("lit-dark", WordChoices.Light), Is.EqualTo("lit-dark"));
        });
    }
}
