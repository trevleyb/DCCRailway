using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;

namespace DCCRailway.Web.Test.Throttle;

/// <summary>The Throttle page's ?loco= (the roster's Drive): which throttle it lands on.</summary>
[TestFixture]
public class ThrottlePageTests {
    private static async Task<(FakeDeviceStore Store, ThrottlePrefs Prefs)> DeviceAsync(params string?[] locos) {
        var store = new FakeDeviceStore();
        await store.SetAsync("dcc.throttle.list", string.Join(',', locos.Select((_, i) => $"t{i + 1}")));
        for (var i = 0; i < locos.Length; i++)
            if (locos[i] is { } loco) await store.SetAsync($"dcc.throttle.t{i + 1}.loco", loco);
        return (store, new ThrottlePrefs(store));
    }

    [Test]
    public async Task It_goes_on_the_first_throttle_with_no_loco() {
        var (store, prefs) = await DeviceAsync("l1", null, null);
        await Pages.Throttle.DriveAsync(prefs, "gp9");
        Assert.That(store.Values["dcc.throttle.t2.loco"], Is.EqualTo("gp9"));
    }

    [Test]
    public async Task A_loco_a_throttle_already_drives_is_left_there() {
        var (store, prefs) = await DeviceAsync("gp9", null);
        await Pages.Throttle.DriveAsync(prefs, "gp9");
        Assert.That(store.Values.ContainsKey("dcc.throttle.t2.loco"), Is.False);
    }

    [Test]
    public async Task With_every_throttle_driving_it_adds_one_rather_than_replace_a_loco() {
        var (store, prefs) = await DeviceAsync("l1", "l2");
        await Pages.Throttle.DriveAsync(prefs, "gp9");
        Assert.Multiple(() => {
            Assert.That(store.Values["dcc.throttle.list"], Is.EqualTo("t1,t2,t3"));
            Assert.That((store.Values["dcc.throttle.t1.loco"], store.Values["dcc.throttle.t3.loco"]), Is.EqualTo(("l1", "gp9")));
        });
    }

    [Test]
    public async Task With_eight_throttles_driving_it_takes_the_first() {
        var (store, prefs) = await DeviceAsync("a", "b", "c", "d", "e", "f", "g", "h");
        await Pages.Throttle.DriveAsync(prefs, "gp9");
        Assert.That(store.Values["dcc.throttle.t1.loco"], Is.EqualTo("gp9"));
    }
}
