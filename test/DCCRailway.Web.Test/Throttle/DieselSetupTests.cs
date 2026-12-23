using DCCRailway.Service.Config;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;

namespace DCCRailway.Web.Test.Throttle;

/// <summary>R7c: what each diesel cab control sends, per loco or for every diesel, with defaults from the loco's function names.</summary>
[TestFixture]
public class DieselSetupTests {
    private static readonly ThrottleConfig Diesel = ThrottleLooks.BuiltIn.Single(l => l.Id == ThrottleLooks.Diesel);

    private static LocoConfig Loco(string id, params (int N, string Label)[] fns) =>
        new(id, 3, null) { Functions = fns.Select(f => new LocoFunction(f.N, f.Label)).ToList() };

    private static readonly LocoConfig Full = Loco("l1", (0, "Headlight"), (1, "Bell"), (2, "Horn"), (3, "Compressor"), (4, "Dynamic brake"),
                                                   (5, "Mute"), (6, "Dim"), (7, "Ditch lights"), (8, "Sander"));

    [Test]
    public void Defaults_come_from_the_labels_and_unset_stays_unset() {
        var s = DieselSetup.Defaults(Full, Diesel);
        Assert.Multiple(() => {
            Assert.That((s.Horn, s.Bell, s.Aux), Is.EqualTo(((int?)2, (int?)1, (int?)4)));
            Assert.That(s.Front, Is.EqualTo(new LightSwitch(0, 6, 7)));
            Assert.That(s.Rear, Is.EqualTo(new LightSwitch(null, null, null)));
            Assert.That(s.Left, Is.EqualTo(new int?[] { 3, 5, 8 }));
            Assert.That(s.Right, Is.EqualTo(new int?[] { null, null, null }));
            Assert.That((s.Notches, s.TopSpeed, s.Momentum), Is.EqualTo((8, 126, "medium")));
        });
        var bare = DieselSetup.Defaults(Loco("l2", (0, "Headlight")), Diesel);
        Assert.That((bare.Horn, bare.Bell, bare.Aux), Is.EqualTo(((int?)null, (int?)null, (int?)null)));
    }

    [Test]
    public void A_missing_function_is_not_set() {
        var saved = DieselSetup.Defaults(Full, Diesel) with { Horn = 9, Left = [12, 3, null] };
        var s = saved.For(Full);
        Assert.Multiple(() => {
            Assert.That(s.Horn, Is.Null);
            Assert.That(s.Left, Is.EqualTo(new int?[] { null, 3, null }));
        });
    }

    [Test]
    public void Light_positions_send_their_functions() {
        var front = new LightSwitch(0, 6, 7);
        Assert.Multiple(() => {
            Assert.That(front.Functions(LightPosition.Off), Is.EqualTo(new[] { (0, false), (6, false), (7, false) }));
            Assert.That(front.Functions(LightPosition.Dim), Is.EqualTo(new[] { (0, true), (6, true), (7, false) }));
            Assert.That(front.Functions(LightPosition.Bright), Is.EqualTo(new[] { (0, true), (6, false), (7, false) }));
            Assert.That(front.Functions(LightPosition.Ditch), Is.EqualTo(new[] { (0, true), (6, false), (7, true) }));
            Assert.That(new LightSwitch(0, null, null).Functions(LightPosition.Dim), Is.EqualTo(new[] { (0, true) }));
        });
    }

    [Test]
    public void Notches_reach_the_top_speed() {
        var s = DieselSetup.Defaults(Full, Diesel) with { Notches = 8, TopSpeed = 110 };
        Assert.That((s.TargetSpeed(8), s.TargetSpeed(4), s.TargetSpeed(0)), Is.EqualTo((110, 55, 0)));
    }

    [Test]
    public async Task The_loco_beats_every_diesel_beats_the_defaults() {
        var setups = new DieselSetups(new FakeDeviceStore());
        var changed = 0;
        setups.Changed += () => changed++;
        var l2 = Loco("l2", (0, "Headlight"), (1, "Bell"), (2, "Horn"));
        var l1 = Loco("l1", (0, "Headlight"), (1, "Bell"), (2, "Horn"));

        await setups.SaveAsync(null, DieselSetup.Defaults(l1, Diesel) with { Horn = 2 });
        await setups.SaveAsync("l1", DieselSetup.Defaults(l1, Diesel) with { Horn = 1 });

        Assert.Multiple(async () => {
            Assert.That((await setups.ForAsync(l1, Diesel)).Horn, Is.EqualTo(1));
            Assert.That((await setups.ForAsync(l2, Diesel)).Horn, Is.EqualTo(2));
            Assert.That(changed, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task Unreadable_setups_count_as_none() {
        var store = new FakeDeviceStore();
        store.Values["diesel:l1"] = "{not json";
        var s = await new DieselSetups(store).ForAsync(Full, Diesel);
        Assert.That(s.Horn, Is.EqualTo(2), "the defaults");
    }

    [Test]
    public void Momentum_presets() {
        Assert.Multiple(() => {
            Assert.That(MomentumPresets.ValueOf("freight"), Is.EqualTo(7));
            Assert.That(MomentumPresets.ValueOf("x"), Is.EqualTo(0));
            Assert.That(MomentumPresets.All.Select(p => p.Name), Is.EqualTo(new[] { "None", "Light", "Medium", "Heavy freight", "Unit train" }));
        });
    }
}
