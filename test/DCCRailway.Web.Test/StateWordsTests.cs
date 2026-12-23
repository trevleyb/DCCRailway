using DCCRailway.Common.Types;
using DCCRailway.Service.Config;
using DCCRailway.Web.Components.Parts;
using DCCRailway.Web.State;

namespace DCCRailway.Web.Test;

/// <summary>The words a style uses for states (prototype §6): every chip, the plan and the power button ask StateWords.</summary>
[TestFixture]
public class StateWordsTests {
    private static StateWords With(StyleWords words, IReadOnlyList<SensorConfig>? sensors = null) =>
        StateWords.Of(Styles.Default with { Id = "mine", Words = words }, sensors);

    [TestCase("closed-thrown", "Closed", "Thrown")]
    [TestCase("normal-reverse", "Normal", "Reverse")]
    [TestCase("straight-diverging", "Straight", "Diverging")]
    [TestCase("main-turnout", "Main", "Turnout")]
    public void Turnout_words_follow_the_choice(string key, string closed, string thrown) {
        var w = With(new StyleWords { Turnout = key });
        Assert.That((w.Turnout(DCCTurnoutState.Closed), w.Turnout(DCCTurnoutState.Thrown)), Is.EqualTo((closed, thrown)));
    }

    [TestCase("not-known", "Not known")]
    [TestCase("unknown", "Unknown")]
    [TestCase("question", "?")]
    public void Not_known_words_follow_the_choice(string key, string word) {
        var w = With(new StyleWords { NotKnown = key });
        Assert.Multiple(() => {
            Assert.That(w.NotKnown, Is.EqualTo(word));
            Assert.That(w.Turnout(null), Is.EqualTo(word));
            Assert.That(w.Turnout(DCCTurnoutState.Unknown), Is.EqualTo(word));
            Assert.That(w.Block(null), Is.EqualTo(word));
            Assert.That(w.Light(null), Is.EqualTo(word));
            Assert.That(w.Power(null), Is.EqualTo(word));
            Assert.That(w.Sensor("s1", null), Is.EqualTo(word));
        });
    }

    [Test]
    public void Block_light_power_and_sensor_words_follow_their_choices() {
        var w = With(new StyleWords { Block = "busy-empty", Light = "lit-dark", Power = "live-dead", Sensor = "high-low" });
        Assert.That(new[] { w.Block(true), w.Block(false), w.Light(true), w.Light(false), w.Power(true), w.Power(false), w.Sensor("s1", true), w.Sensor("s1", false) },
            Is.EqualTo(new[] { "Busy", "Empty", "Lit", "Dark", "Live", "Dead", "High", "Low" }));
    }

    [Test]
    public void A_style_with_no_words_uses_cobalts() {
        var w = StateWords.Of(Styles.Default with { Id = "mine", Words = null });
        Assert.That(new[] { w.Turnout(DCCTurnoutState.Closed), w.Sensor("s1", true), w.Block(false), w.Light(true), w.Power(false), w.NotKnown },
            Is.EqualTo(new[] { "Closed", "Occupied", "Free", "On", "Off", "Not known" }));
    }

    [Test]
    public void Heritage_says_normal_and_reverse() =>
        Assert.That(StateWords.Of(Styles.Find(null, "heritage")).Turnout(DCCTurnoutState.Thrown), Is.EqualTo("Reverse"));

    [Test]
    public void A_sensors_own_words_win() {
        var w = With(new StyleWords { Sensor = "occupied-free" }, [new SensorConfig("button", "sim", 1, null) { Words = "on-off" }]);
        Assert.Multiple(() => {
            Assert.That((w.Sensor("button", true), w.Sensor("button", false)), Is.EqualTo(("On", "Off")), "its own");
            Assert.That((w.Sensor("detector", true), w.Sensor("detector", false)), Is.EqualTo(("Occupied", "Free")), "the style's");
            Assert.That((w.SensorLamp("button", true), w.SensorLamp("button", false)), Is.EqualTo((LampState.On, LampState.Off)));
        });
    }

    [Test]
    public void Occupied_free_sensors_take_the_block_colours() {
        var w = With(new StyleWords { Sensor = "occupied-free" });
        Assert.That(new[] { w.SensorLamp("s1", true), w.SensorLamp("s1", false), w.SensorLamp("s1", null) },
            Is.EqualTo(new[] { LampState.Occupied, LampState.On, LampState.Unknown }), "amber occupied, green free, grey not known");
    }

    [Test]
    public void Lower_keeps_a_question_mark() =>
        Assert.That(new[] { StateWords.Lower("Closed"), StateWords.Lower("Not known"), StateWords.Lower("?") }, Is.EqualTo(new[] { "closed", "not known", "?" }));

    [Test]
    public void The_default_is_cobalts() => Assert.That(StateWords.Default.Turnout(DCCTurnoutState.Thrown), Is.EqualTo("Thrown"));
}
