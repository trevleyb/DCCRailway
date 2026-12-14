using System.Text.Json;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Config;
using Serilog.Core;

namespace DCCRailway.Service.Test.Config;

/// <summary>The server's port as a setting in <c>railway.json</c>: optional, written back with the settings, checked for range.</summary>
[TestFixture]
public class PortSettingTests {
    private string _folder = "";

    [SetUp]
    public void SetUp() => _folder = Directory.CreateTempSubdirectory("dcc-port-").FullName;

    [TearDown]
    public void TearDown() {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    private static ConnectionPluginRegistry Plugins() {
        var r = new ConnectionPluginRegistry(Logger.None);
        r.Register(typeof(SimulatorFactory));
        return r;
    }

    private static RailwayConfig Layout(int? port = null) => new() {
        Connections = [new ConnectionConfig { Id = "sim", Plugin = "Simulator" }],
        Turnouts = [new TurnoutConfig("t1", "sim", 1)],
        Port = port,
    };

    private void Write(RailwayConfig c) {
        foreach (var (name, content) in ConfigFolder.Serialise(c)) File.WriteAllText(Path.Combine(_folder, name), content);
    }

    [Test]
    public void Port_FolderRoundTrip() {
        Write(Layout(8080) with { RouteStepMs = 400 });

        var railway = File.ReadAllText(Path.Combine(_folder, "railway.json"));
        var loaded = ConfigFolder.Load(_folder);

        Assert.Multiple(() => {
            Assert.That(railway, Does.Contain("\"port\": 8080"));
            Assert.That(loaded.Port, Is.EqualTo(8080));
            Assert.That(loaded.RouteStepMs, Is.EqualTo(400));
            Assert.That(ConfigFolder.Serialise(loaded)["railway.json"], Is.EqualTo(railway));
        });
    }

    [Test]
    public void No_port_is_not_written_and_loads_as_none() {
        Write(Layout());

        Assert.That(File.ReadAllText(Path.Combine(_folder, "railway.json")), Does.Not.Contain("port"));
        Assert.That(ConfigFolder.Load(_folder).Port, Is.Null);
    }

    [Test]
    public void A_single_file_config_carries_its_port() {
        var file = Path.Combine(_folder, "layout.json");
        File.WriteAllText(file, """
            { "connections": [ { "id": "sim", "plugin": "Simulator" } ],
              "port": 8123 }
            """);

        var loaded = ConfigLoader.Load(file);

        Assert.That(loaded.Port, Is.EqualTo(8123));
        Assert.That(ConfigFolder.Serialise(loaded)["railway.json"], Does.Contain("\"port\": 8123"), "and config split writes it to railway.json");
    }

    [Test]
    public void The_settings_edit_sets_and_clears_the_port() {
        var set = ConfigEdits.Apply(Layout(), [new ConfigEdit.SetSettings(JsonDocument.Parse("""{ "name": "x", "port": 8080 }""").RootElement.Clone())]);
        Assert.Multiple(() => {
            Assert.That(set.Next.Port, Is.EqualTo(8080));
            Assert.That(set.SettingsChanged, Is.True, "so railway.json is written");
        });

        var cleared = ConfigEdits.Apply(set.Next, [new ConfigEdit.SetSettings(JsonDocument.Parse("""{ "name": "x" }""").RootElement.Clone())]);
        Assert.Multiple(() => {
            Assert.That(cleared.Next.Port, Is.Null, "a field left out takes its default, as the other settings do");
            Assert.That(cleared.SettingsChanged, Is.True);
        });
    }

    [TestCase(0)]
    [TestCase(-1)]
    [TestCase(65536)]
    public void Config_check_rejects_a_port_out_of_range(int port) =>
        Assert.That(ConfigValidator.Check(Layout(port), Plugins()).Errors,
            Is.EqualTo(new[] { $"railway: port must be from 1 to 65535, got {port}" }));

    [TestCase(1)]
    [TestCase(80)]
    [TestCase(65535)]
    public void Config_check_takes_a_port_in_range(int port) =>
        Assert.That(ConfigValidator.Check(Layout(port), Plugins()).Errors, Is.Empty);
}
