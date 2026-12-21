using System.Text.Json;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.NCE.Api;
using DCCRailway.Controller.NCE.Connections;
using DCCRailway.Controller.Virtual.Api;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using Serilog.Core;

namespace DCCRailway.Service.Test.Plugins;

/// <summary>Each plugin owns its connection settings: the connection's <c>settings</c>, else its old adapter, pollers and options.</summary>
[TestFixture]
public class ConnectionSettingsTests {
    private static ConnectionConfig OldNce() => new() {
        Id = "pc", Plugin = "NCEPowerCab",
        Adapter = new AdapterConfig { Type = "NCEUSBSerial", Port = "/dev/ttyUSB0", Baud = 19200, TimeoutMs = 3000 },
        Pollers = [new PollerConfig { Type = "AIU", Cab = 8, IntervalMs = 500 }],
        Options = new Dictionary<string, string> { ["aiuAllowedCabs"] = "8,9" }
    };

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static ConnectionPluginRegistry Registry() {
        var registry = new ConnectionPluginRegistry(Logger.None);
        registry.Register(typeof(NcePowerCabFactory));
        registry.Register(typeof(SimulatorFactory));
        return registry;
    }

    [Test]
    public void An_old_style_nce_connection_reads_into_its_settings() {
        var s = NceSettings.Read(OldNce());

        Assert.That((s.Adapter, s.Port, s.Baud, s.TimeoutMs), Is.EqualTo(("NCEUSBSerial", "/dev/ttyUSB0", 19200, 3000)));
        Assert.That(s.Aiu, Is.EqualTo(new[] { new NceAiuPoll(8, 500) }));
        Assert.That(s.AiuAllowedCabs, Is.EqualTo(new[] { 8, 9 }));
        Assert.That((s.Holds, s.AnswerTime), Is.EqualTo(("/dev/ttyUSB0", TimeSpan.FromSeconds(3))));
    }

    [Test]
    public void A_range_of_allowed_cabs_reads_as_each_cab() =>
        Assert.That(NceSettings.Read(OldNce() with { Options = new Dictionary<string, string> { ["AIUALLOWEDCABS"] = "4-6,12" } }).AiuAllowedCabs,
            Is.EqualTo(new[] { 4, 5, 6, 12 }));

    [Test]
    public void Settings_win_over_the_old_fields() {
        var s = NceSettings.Read(OldNce() with { Settings = Json("""{"port":"COM3"}""") });

        Assert.That((s.Port, s.Baud, s.Aiu.Count), Is.EqualTo(("COM3", 9600, 0)), "the old fields are not mixed in");
    }

    [TestCase(typeof(NceSettings))]
    [TestCase(typeof(SimulatorSettings))]
    public void Settings_json_holds_only_the_settings(Type type) {
        var json = JsonSerializer.Serialize(Activator.CreateInstance(type), type, ApiJson.Options);

        Assert.That(json, Does.Not.Contain("\"holds\"").And.Not.Contain("\"summary\"").And.Not.Contain("\"answerTime\""));
    }

    [Test]
    public void Nce_settings_round_trip_through_json() {
        var s = NceSettings.Read(OldNce());
        var json = JsonSerializer.SerializeToElement(s, ApiJson.ConfigOptions);

        var back = NceSettings.Read(new ConnectionConfig { Id = "pc", Plugin = "NCEPowerCab", Settings = json });

        Assert.That(JsonSerializer.Serialize(back, ApiJson.ConfigOptions), Is.EqualTo(json.GetRawText()));
        Assert.That(json.GetRawText(), Does.Contain("\"aiu\":[{\"cab\":8,\"intervalMs\":500}]"));
    }

    [Test]
    public void Nce_problems_are_plain() {
        Assert.That(NceSettings.Read(OldNce() with { Adapter = null }).Problems(), Is.EqualTo(new[] { "choose the port the NCE adapter is on" }));
        Assert.That(NceSettings.Read(OldNce() with { Adapter = OldNce().Adapter! with { TimeoutMs = 0 } }).Problems(),
            Is.EqualTo(new[] { "the answer time must be more than 0 ms, got 0" }));
        Assert.That(NceSettings.Read(OldNce() with { Adapter = OldNce().Adapter! with { Type = "X" } }).Problems(),
            Is.EqualTo(new[] { "unknown NCE adapter 'X' (NCEUSBSerial or NCESerial)" }));
        Assert.That(NceSettings.Read(OldNce() with { Pollers = [new PollerConfig { Type = "AIU", Cab = 5 }] }).Problems(),
            Is.EqualTo(new[] { "AIU cab 5 is not one of the cabs the USB interface allows (8, 9)" }));
        Assert.That(NceSettings.Read(OldNce()).Problems(), Is.Empty);
    }

    [Test]
    public void An_aiu_over_usb_without_allowed_cabs_warns() {
        var s = NceSettings.Read(OldNce() with { Options = new Dictionary<string, string>() });

        Assert.That(s.Warnings(), Is.EqualTo(new[] { "AIU over USB: set the cab numbers your USB interface allows" }));
        Assert.That(NceSettings.Read(OldNce()).Warnings(), Is.Empty);
    }

    [Test]
    public void Old_simulator_options_read_into_its_settings() {
        var s = SimulatorSettings.Read(new ConnectionConfig {
            Id = "sim", Plugin = "Simulator",
            Options = new Dictionary<string, string> { ["programmingDelayMs"] = "40", ["ThrowDelayMs"] = "5", ["randomSensors"] = "1:2" }
        });

        Assert.That((s.ProgrammingDelayMs, s.ThrowDelayMs, s.MomentumMsPerStep, s.RandomSensors), Is.EqualTo((40, 5, 0, "1:2")));
        Assert.That((s.Holds, s.Problems()), Is.EqualTo(((string?)null, (IReadOnlyList<string>)[])));
    }

    [Test]
    public void The_registry_reads_a_connections_settings_through_its_plugin() {
        var registry = Registry();

        Assert.That(registry.Settings(OldNce()), Is.TypeOf<NceSettings>());
        Assert.That(registry.Settings(new ConnectionConfig { Id = "s", Plugin = "virtual" }), Is.TypeOf<SimulatorSettings>());
        Assert.Throws<FormatException>(() => registry.Settings(OldNce() with { Settings = Json("""{"baud":"fast"}""") }));
    }

    [Test]
    public void Malformed_settings_are_a_problem_not_a_crash() {
        var config = new RailwayConfig {
            Connections = [
                new ConnectionConfig { Id = "pc", Plugin = "NCEPowerCab", Settings = Json("""{"baud":"fast"}""") },
                new ConnectionConfig { Id = "sim", Plugin = "Simulator" }
            ]
        };

        var check = ConfigValidator.Check(config, Registry());

        var errors = check.Errors.ToList();
        Assert.That(errors, Has.Count.EqualTo(1), string.Join("\n", errors));
        Assert.That(errors[0], Does.StartWith("connection 'pc': settings: "));
    }

    [TestCase("""{"aiu":[null]}""")]
    [TestCase("""{"port":"/dev/x","aiu":[{"cab":8},null]}""")]
    public void A_null_in_the_settings_lists_is_a_problem_not_a_crash(string settings) {
        var config = new RailwayConfig {
            Connections = [new ConnectionConfig { Id = "pc", Plugin = "NCEPowerCab", Settings = Json(settings) }, new ConnectionConfig { Id = "sim", Plugin = "Simulator" }]
        };

        var check = ConfigValidator.Check(config, Registry());

        Assert.That(check.Errors.ToList(), Is.EqualTo(new[] { "connection 'pc': settings: aiu: each AIU must be an object with its cab" }));
    }

    [Test]
    public void A_null_aiu_list_reads_as_none() {
        var settings = NceSettings.Read(new ConnectionConfig { Id = "pc", Plugin = "NCEPowerCab", Settings = Json("""{"port":"/dev/x","aiu":null}""") });

        Assert.That((settings.Aiu, settings.Problems()), Is.EqualTo(((IReadOnlyList<NceAiuPoll>)[], (IReadOnlyList<string>)[])));
    }

    [Test]
    public void Settings_that_differ_only_in_spacing_are_the_same_connection() {
        var saved = new ConnectionConfig { Id = "pc", Plugin = "NCEPowerCab", Settings = Json("{\n  \"port\": \"/dev/x\",\n  \"baud\": 9600\n}") };

        Assert.That(ConfigCompare.SameConnection(saved, saved with { Settings = Json("""{"port":"/dev/x","baud":9600}""") }), Is.True);
        Assert.That(ConfigCompare.SameConnection(saved, saved with { Settings = Json("""{"port":"/dev/y","baud":9600}""") }), Is.False);
    }

    [Test]
    public void A_connection_saved_with_settings_loads_and_runs() {
        var json = """{"connections":[{"id":"sim","plugin":"Simulator","settings":{"programmingDelayMs":30}}]}""";
        var config = JsonSerializer.Deserialize<RailwayConfig>(json, ApiJson.ConfigOptions)!;

        var settings = Registry().Settings(config.Connections[0]);

        Assert.That(((SimulatorSettings)settings!).ProgrammingDelayMs, Is.EqualTo(30));
        Assert.That(JsonSerializer.Serialize(config, ApiJson.ConfigOptions), Does.Contain("\"settings\":{\"programmingDelayMs\":30}"));
        Assert.That(ConfigValidator.Check(config, Registry()).Errors, Is.Empty);
    }
}
