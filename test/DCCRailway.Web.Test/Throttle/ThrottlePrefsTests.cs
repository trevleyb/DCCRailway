using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;

namespace DCCRailway.Web.Test.Throttle;

/// <summary>What this device remembers about its throttles.</summary>
[TestFixture]
public class ThrottlePrefsTests {
    [Test]
    public async Task The_name_defaults_to_web_throttle_and_is_kept() {
        var store = new FakeDeviceStore();
        var prefs = new ThrottlePrefs(store);

        Assert.That(await prefs.NameAsync(), Is.EqualTo("Web throttle"));
        await prefs.SetNameAsync("Trevor's phone");
        Assert.That((await prefs.NameAsync(), store.Values["dcc.throttle.name"]), Is.EqualTo(("Trevor's phone", "Trevor's phone")));
    }

    [Test]
    public async Task Look_and_loco_are_kept_per_slot_and_null_forgets_them() {
        var store = new FakeDeviceStore();
        var prefs = new ThrottlePrefs(store);

        await prefs.SetLookAsync("phone", "diesel");
        await prefs.SetLocoAsync("phone", "gp9");
        await prefs.SetLocoAsync("run-1", "switcher");

        Assert.That(store.Values, Is.EquivalentTo(new Dictionary<string, string> {
            ["dcc.throttle.phone.look"] = "diesel", ["dcc.throttle.phone.loco"] = "gp9", ["dcc.throttle.run-1.loco"] = "switcher"
        }));
        Assert.That((await prefs.LookAsync("phone"), await prefs.LocoAsync("run-1"), await prefs.LookAsync("run-2")), Is.EqualTo(("diesel", "switcher", (string?)null)));
        await prefs.SetLocoAsync("phone", null);
        Assert.That(store.Values.ContainsKey("dcc.throttle.phone.loco"), Is.False);
    }

    [Test]
    public async Task A_new_device_has_one_throttle() {
        var prefs = new ThrottlePrefs(new FakeDeviceStore());
        Assert.That(await prefs.SlotsAsync(), Is.EqualTo(new[] { "t1" }));
    }

    [Test]
    public async Task The_throttles_used_before_the_list_carry_over_in_order() {
        var store = new FakeDeviceStore();
        await store.SetAsync("dcc.throttle.phone.loco", "gp9");
        await store.SetAsync("dcc.throttle.run-1.look", "diesel");
        await store.SetAsync("dcc.throttle.run-2.loco", "sw1");
        var prefs = new ThrottlePrefs(store);

        Assert.That(await prefs.SlotsAsync(), Is.EqualTo(new[] { "t1", "t2", "t3" }));
        Assert.Multiple(async () => {
            Assert.That(store.Values["dcc.throttle.list"], Is.EqualTo("t1,t2,t3"), "kept, so it is read once");
            Assert.That((await prefs.LookAsync("t1"), await prefs.LocoAsync("t2"), await prefs.LocoAsync("t3")), Is.EqualTo(("diesel", "sw1", "gp9")),
                "R13: copied into slots of their own");
            Assert.That(await prefs.LocoAsync("phone"), Is.EqualTo("gp9"), "the driver page keeps its own");
        });
    }

    [Test]
    public async Task Adding_gives_a_new_slot_at_the_end_and_removing_forgets_its_loco_and_look() {
        var store = new FakeDeviceStore();
        var prefs = new ThrottlePrefs(store);
        var added = await prefs.AddAsync();
        await prefs.SetLocoAsync(added, "gp9");
        await prefs.SetLookAsync(added, "diesel");

        Assert.That((added, await prefs.SlotsAsync()), Is.EqualTo(("t2", (IReadOnlyList<string>)new[] { "t1", "t2" })));
        await prefs.RemoveAsync(added);
        Assert.Multiple(() => {
            Assert.That(store.Values["dcc.throttle.list"], Is.EqualTo("t1"));
            Assert.That(store.Values.Keys.Where(k => k.StartsWith("dcc.throttle.t2")), Is.Empty);
        });
    }

    [Test]
    public async Task The_last_throttle_is_not_removed_and_there_are_at_most_eight() {
        var prefs = new ThrottlePrefs(new FakeDeviceStore());
        await prefs.RemoveAsync("t1");
        Assert.That(await prefs.SlotsAsync(), Is.EqualTo(new[] { "t1" }));
        for (var i = 0; i < 10; i++) await prefs.AddAsync();
        Assert.That(await prefs.SlotsAsync(), Has.Count.EqualTo(ThrottlePrefs.Most).And.Count.EqualTo(8));
    }

    [Test]
    public async Task A_removed_slot_number_is_not_given_again_while_a_later_one_is_in_use() {
        var prefs = new ThrottlePrefs(new FakeDeviceStore());
        await prefs.AddAsync(); // t2
        await prefs.AddAsync(); // t3
        await prefs.RemoveAsync("t2");
        Assert.That(await prefs.AddAsync(), Is.EqualTo("t4"));
    }

    [TestCase("t1,t1,t2", new[] { "t1", "t2" })]
    [TestCase("t1,,t2", new[] { "t1", "t2" })]
    [TestCase(",", new[] { "t1" })]
    [TestCase(" t3 ", new[] { "t3" })]
    public async Task A_damaged_list_is_mended(string stored, string[] expected) {
        var store = new FakeDeviceStore();
        await store.SetAsync("dcc.throttle.list", stored);
        Assert.That(await new ThrottlePrefs(store).SlotsAsync(), Is.EqualTo(expected));
    }
}
