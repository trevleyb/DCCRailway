using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;

namespace DCCRailway.Web.Test.Throttle;

/// <summary>The throttle's rules that need no screen: looks, notches, horn and bell, functions, icons.</summary>
[TestFixture]
public class CabTests {
    private static readonly ThrottleConfig Club = new("club", "Club diesel", ThrottleLooks.Diesel) { Notches = 4 };

    private static ConfigSnapshot Config(IReadOnlyList<ThrottleConfig>? looks = null) => FakeControl.SnapshotOf().Config with { Throttles = looks };

    [Test]
    public void A_look_is_found_by_id_and_an_unknown_one_is_simple() {
        var c = Config([Club]);
        Assert.Multiple(() => {
            Assert.That(Cab.Look(c, "club"), Is.EqualTo(Club));
            Assert.That(Cab.Look(c, "diesel").Id, Is.EqualTo("diesel"));
            Assert.That(Cab.Look(c, null).Id, Is.EqualTo("simple"));
            Assert.That(Cab.Look(c, "gone").Id, Is.EqualTo("simple"));
            Assert.That(Cab.Looks(c).Select(l => l.Id), Is.EqualTo(new[] { "simple", "diesel", "functions", "club" }));
            Assert.That(Cab.Looks(Config()).Select(l => l.Id), Is.EqualTo(new[] { "simple", "diesel", "functions" })); // R7b: the functions kind
        });
    }

    [Test]
    public void Notches_map_to_speeds_and_back() {
        Assert.Multiple(() => {
            Assert.That(Cab.SpeedOf(4, 8), Is.EqualTo(63));
            Assert.That(Cab.SpeedOf(8, 8), Is.EqualTo(126));
            Assert.That(Cab.SpeedOf(0, 8), Is.EqualTo(0));
            Assert.That(Cab.NotchOf(40, 8), Is.EqualTo(3));
            Assert.That(Cab.NotchOf(0, 8), Is.EqualTo(0));
            Assert.That(Cab.NotchOf(126, 8), Is.EqualTo(8));
        });
    }

    [Test]
    public void Horn_and_bell_are_found_by_icon_then_by_label() {
        var byIcon = new LocoConfig("a", 3, null) { Functions = [new LocoFunction(3, "Horn"), new LocoFunction(2, "Airhorn") { Icon = "horn" }, new LocoFunction(1, "BELL")] };
        var none = new LocoConfig("b", 4, null) { Functions = [new LocoFunction(0, "Headlight") { Icon = "light" }] };
        Assert.Multiple(() => {
            Assert.That(Cab.Horn(byIcon)?.Number, Is.EqualTo(2));
            Assert.That(Cab.Bell(byIcon)?.Number, Is.EqualTo(1));
            Assert.That(Cab.Horn(none), Is.Null);
            Assert.That(Cab.Bell(new LocoConfig("c", 5, null)), Is.Null);
        });
    }

    [Test]
    public void A_loco_with_no_functions_gets_f0_to_f12_and_others_are_in_number_order() {
        var bare = Cab.Functions(new LocoConfig("a", 3, null));
        Assert.That(bare.Select(f => (f.Number, f.Label, f.Momentary)), Is.EqualTo(Enumerable.Range(0, 13).Select(n => (n, $"F{n}", false))));
        var listed = Cab.Functions(new LocoConfig("b", 4, null) { Functions = [new LocoFunction(2, "Horn", true), new LocoFunction(0, "Light")] });
        Assert.That(listed.Select(f => f.Number), Is.EqualTo(new[] { 0, 2 }));
    }

    [Test]
    public void Icons_have_material_names_and_stop_always_shows() {
        Assert.Multiple(() => {
            Assert.That(Cab.IconName("horn"), Is.EqualTo("campaign"));
            Assert.That(Cab.IconName("light"), Is.EqualTo("lightbulb"));
            Assert.That(Cab.IconName(null), Is.Null);
            Assert.That(FunctionIcons.Names.Select(Cab.IconName), Has.None.Null, "every icon the checker allows has a name");
            Assert.That(Cab.Shows(ThrottleLooks.BuiltIn[0] with { Controls = ["speed"] }, "stop"), Is.True);
            Assert.That(Cab.Shows(ThrottleLooks.BuiltIn[0], "brake"), Is.False);
            Assert.That(Cab.Shows(Club, "brake"), Is.True, "no controls listed: the cab's own");
        });
    }
}
