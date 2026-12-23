using System.Text.Json;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using Serilog.Core;

namespace DCCRailway.Service.Test.Config;

/// <summary>Throttle looks (<c>throttles.json</c>) and the icon on a loco's function.</summary>
[TestFixture]
public class ThrottleConfigTests {
    private string _folder = "";

    [SetUp]
    public void SetUp() => _folder = Directory.CreateTempSubdirectory("dcc-throttle-looks-").FullName;

    [TearDown]
    public void TearDown() {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    private static ConnectionPluginRegistry Plugins() {
        var r = new ConnectionPluginRegistry(Logger.None);
        r.Register(typeof(SimulatorFactory));
        return r;
    }

    private static RailwayConfig With(params ThrottleConfig[] looks) => new() {
        Connections = [new ConnectionConfig { Id = "sim", Plugin = "Simulator" }],
        Locos = [new LocoConfig("l1", 3, "sim")],
        Throttles = looks,
    };

    private void Write(RailwayConfig c) {
        foreach (var (name, content) in ConfigFolder.Serialise(c)) File.WriteAllText(Path.Combine(_folder, name), content);
    }

    private static IEnumerable<(string Text, string? Kind, string? Id)> Errors(RailwayConfig c) =>
        ConfigValidator.Check(c, Plugins()).ErrorItems.Select(e => (e.Text, e.Kind, e.Id));

    private static ThrottleConfig Diesel(string id = "yard") => new(id, "Yard switcher", ThrottleLooks.Diesel);

    [Test]
    public void A_diesel_look_with_notches_and_a_brake_passes_the_check() =>
        Assert.That(Errors(With(Diesel() with { Notches = 8, BrakeRate = 30, Controls = ["speed", "direction", "stop", "brake", "horn"] })), Is.Empty);

    [Test]
    public void The_built_in_looks_are_simple_and_diesel_and_pass_the_check() {
        Assert.That(ThrottleLooks.BuiltIn.Select(l => (l.Id, l.Name, l.Cab)),
            Is.EqualTo(new[] { ("simple", "Simple", "simple"), ("diesel", "Diesel cab", "diesel"), ("functions", "Functions", "functions") }));
        Assert.That(ThrottleLooks.DefaultControls("functions"), Is.EqualTo(new[] { "stop", "functions" })); // R7b
        Assert.That(ThrottleLooks.DefaultControls("simple"), Is.EqualTo(new[] { "speed", "direction", "stop", "functions" }));
        Assert.That(ThrottleLooks.DefaultControls("diesel"), Is.EqualTo(new[] { "speed", "direction", "stop", "functions", "brake", "horn", "bell" }));
        var diesel = ThrottleLooks.BuiltIn[1];
        Assert.That((diesel.Notches, diesel.BrakeRate), Is.EqualTo(((int?)8, (int?)20)));
        foreach (var look in ThrottleLooks.BuiltIn) {
            Assert.That(Errors(With(look with { Id = "copy-of-" + look.Id })), Is.Empty, look.Id);
        }
    }

    private static IEnumerable<TestCaseData> BadLooks() {
        yield return new TestCaseData(Diesel() with { Cab = "steam" }, "look 'yard': unknown cab 'steam'; use simple, diesel or functions").SetName("an unknown cab");
        yield return new TestCaseData(Diesel("simple"), "look 'simple': 'simple' is a built-in look").SetName("a built-in id");
        yield return new TestCaseData(Diesel() with { Cab = "simple", Notches = 4 }, "look 'yard': notches are only for a diesel cab").SetName("notches on simple");
        yield return new TestCaseData(Diesel() with { Notches = 0 }, "look 'yard': notches must be 1 to 32, got 0").SetName("no notches");
        yield return new TestCaseData(Diesel() with { Notches = 33 }, "look 'yard': notches must be 1 to 32, got 33").SetName("too many notches");
        yield return new TestCaseData(Diesel() with { BrakeRate = 0 }, "look 'yard': brakeRate must be 1 to 126, got 0").SetName("no brake rate");
        yield return new TestCaseData(Diesel() with { Controls = ["speed"] }, "look 'yard': controls must include stop").SetName("no stop");
        yield return new TestCaseData(Diesel() with { Controls = ["stop", "stop"] }, "look 'yard': control 'stop' is listed twice").SetName("stop twice");
        yield return new TestCaseData(Diesel() with { Controls = ["stop", "whistle"] }, "look 'yard': unknown control 'whistle'").SetName("an unknown control");
        yield return new TestCaseData(Diesel() with { Cab = "simple", Controls = ["stop", "horn"] }, "look 'yard': control 'horn' is only for a diesel cab")
            .SetName("a horn on simple");
        yield return new TestCaseData(Diesel() with { Name = " " }, "look 'yard': a look needs a name").SetName("a blank name");
    }

    [TestCaseSource(nameof(BadLooks))]
    public void Each_bad_look_is_refused_with_its_reason(ThrottleConfig look, string message) =>
        Assert.That(Errors(With(look)), Does.Contain((message, (string?)"throttles", (string?)look.Id)));

    [Test]
    public void Two_looks_with_one_id_are_refused() =>
        Assert.That(Errors(With(Diesel(), Diesel())), Does.Contain(("duplicate look 'yard'", (string?)"throttles", (string?)"yard")));

    [Test]
    public void A_function_icon_must_be_a_known_one() {
        RailwayConfig Loco(string icon) => With() with {
            Locos = [new LocoConfig("l1", 3, "sim") { Functions = [new LocoFunction(0, "Headlight") { Icon = icon }] }]
        };
        Assert.That(Errors(Loco("light")), Is.Empty);
        Assert.That(Errors(Loco("lamp")), Does.Contain((
            "loco 'l1': function 0 has unknown icon 'lamp'; use one of light, horn, bell, sound, mute, coupler, brake, smoke, fan, dim, shunt, door, generic",
            (string?)"locos", (string?)"l1")));
    }

    [Test]
    public async Task A_look_can_be_added_changed_and_removed_live_and_is_saved_to_throttles_json() {
        Write(With());
        await using var store = await ConfigStore.OpenAsync(_folder, Plugins(), Logger.None);
        var file = Path.Combine(_folder, "throttles.json");
        static ConfigEdit Item(ThrottleConfig l, bool add) {
            var body = JsonSerializer.SerializeToElement(l, ApiJson.Options);
            return add ? new ConfigEdit.Add(ConfigKind.Throttles, body) : new ConfigEdit.Update(ConfigKind.Throttles, l.Id, body);
        }

        var added = await store.EditAsync([Item(Diesel() with { Notches = 6 }, add: true)], CancellationToken.None);
        Assert.That(added.Applied, Is.True, string.Join("; ", added.Errors));
        Assert.That(ConfigFolder.Load(_folder).Throttles, Is.EqualTo(store.Config.Throttles));
        Assert.That(File.ReadAllText(file), Does.Contain("\"notches\": 6"));

        var changed = await store.EditAsync([Item(Diesel() with { Notches = 10 }, add: false)], CancellationToken.None);
        Assert.That(changed.Applied, Is.True, string.Join("; ", changed.Errors));
        Assert.That(ConfigFolder.Load(_folder).Throttles.Single().Notches, Is.EqualTo(10));

        var refused = await store.EditAsync([Item(Diesel() with { Notches = 99 }, add: false)], CancellationToken.None);
        Assert.That(refused.Applied, Is.False);
        Assert.That(store.Config.Throttles.Single().Notches, Is.EqualTo(10));

        var removed = await store.EditAsync([new ConfigEdit.Remove(ConfigKind.Throttles, "yard")], CancellationToken.None);
        Assert.That(removed.Applied, Is.True, string.Join("; ", removed.Errors));
        Assert.That(ConfigFolder.Load(_folder).Throttles, Is.Empty);
    }

    [Test]
    public async Task The_snapshot_carries_the_configured_looks() {
        Write(With(Diesel()));
        await using var store = await ConfigStore.OpenAsync(_folder, Plugins(), Logger.None);

        Assert.That(RailwaySnapshots.Of(store).Config.Throttles, Is.EqualTo(store.Config.Throttles).And.Count.EqualTo(1));
    }

    [Test]
    public async Task A_layout_without_looks_leaves_throttles_out_of_the_snapshot() {
        Write(With());
        await using var store = await ConfigStore.OpenAsync(_folder, Plugins(), Logger.None);

        var json = System.Text.Json.JsonSerializer.Serialize(RailwaySnapshots.Of(store), ApiJson.Options);
        Assert.That(json, Does.Not.Contain("\"throttles\""));
    }

    [Test]
    public void A_folder_without_throttles_json_has_no_looks_and_an_icon_round_trips() {
        Write(With() with { Locos = [new LocoConfig("l1", 3, "sim") { Functions = [new LocoFunction(2, "Horn") { Icon = "horn" }] }] });

        File.Delete(Path.Combine(_folder, "throttles.json")); // a layout from before looks existed
        var loaded = ConfigFolder.Load(_folder);
        Assert.That(loaded.Throttles, Is.Empty);
        Assert.That(loaded.Locos.Single().Functions!.Single().Icon, Is.EqualTo("horn"));
        Assert.That(File.ReadAllText(Path.Combine(_folder, "locos.json")), Does.Contain("\"icon\": \"horn\""));
    }

    [Test]
    public void Throttles_is_a_kind_named_throttles() {
        Assert.That(ConfigKinds.FileName(ConfigKind.Throttles), Is.EqualTo("throttles.json"));
        Assert.That(ApiJson.KindPath(ConfigKind.Throttles), Is.EqualTo("throttles"));
    }
}
