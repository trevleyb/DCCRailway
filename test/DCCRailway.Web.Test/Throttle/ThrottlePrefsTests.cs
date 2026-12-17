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
}
