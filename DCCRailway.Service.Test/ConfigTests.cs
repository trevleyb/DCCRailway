using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.NCE.Connections;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Config;
using Serilog.Core;

namespace DCCRailway.Service.Test;

[TestFixture]
public class ConfigTests {
    private static string FixturePath => Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "spec-example.json");

    private static string FindRepoFile(string relative) {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, relative))) dir = dir.Parent;
        return dir is null ? throw new FileNotFoundException(relative) : Path.Combine(dir.FullName, relative);
    }

    private static ConnectionPluginRegistry Registry() {
        var r = new ConnectionPluginRegistry(Logger.None);
        r.Register(typeof(SimulatorFactory));
        r.Register(typeof(NcePowerCabFactory));
        r.Register(typeof(NcePowerProFactory));
        return r;
    }

    private static RailwayConfig Spec() => ConfigLoader.Load(FixturePath);

    private static ConnectionConfig Conn(string name, string plugin = "Simulator") => new() { Name = name, Plugin = plugin };

    private static RailwayConfig Base() => new() { Connections = [Conn("a")] };

    private static IReadOnlyList<string> Errors(RailwayConfig c) => ConfigValidator.Validate(c, Registry());

    private static SignalSystemConfig System(string id, string aspect, string head, string lamp) =>
        new(id, new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> {
            [aspect] = new Dictionary<string, IReadOnlyDictionary<string, string>> {
                [head] = new Dictionary<string, string> { [lamp] = "on" }
            }
        });

    [Test]
    public void Load_SpecExample_ParsesEverything() {
        var c = Spec();
        Assert.Multiple(() => {
            Assert.That(c.Connections, Has.Count.EqualTo(1 + 1));
            Assert.That(c.Connections[0].Pollers[0].Cab, Is.EqualTo(4));
            Assert.That(c.Signals, Has.Count.EqualTo(2));
            Assert.That(c.Blocks[0].Sensors[0], Is.EqualTo("yard-occ"));
            Assert.That(c.DefaultThrottleConnection, Is.EqualTo("nce"));
            Assert.That(c.Sensors[0].Kind, Is.EqualTo("occupancy"));
            Assert.That(c.Lights[0].Invert, Is.False);
            Assert.That(c.Signals[0].Heads[0].FlashPeriodMs, Is.EqualTo(1000));
            Assert.That(c.Signals[1].Heads[0].Lamps!["green"], Is.EqualTo(403));
            Assert.That(c.Locos[0].Address, Is.EqualTo(3204));
        });
    }

    [Test]
    public void Load_LegacySampleSettings_MapsToDefaultConnection() {
        var c = ConfigLoader.Load(FindRepoFile("DCCRailway/Settings/Sample.Settings.json"));
        Assert.That(c.Connections, Has.Count.EqualTo(1));
        Assert.That(c.Connections[0].Name, Is.EqualTo("default"));
        Assert.That(c.Connections[0].Plugin, Is.EqualTo("Virtual"));
        Assert.That(c.DefaultThrottleConnection, Is.EqualTo("default"));
    }

    [Test]
    public void SensorNumber_FromAiu() {
        Assert.Multiple(() => {
            Assert.That(ConfigLoader.SensorNumber(new SensorConfig("s", "c", null, "4:3")), Is.EqualTo(50));
            Assert.That(ConfigLoader.SensorNumber(new SensorConfig("s", "c", 7, "4:3")), Is.EqualTo(7));
            Assert.Throws<FormatException>(() => ConfigLoader.SensorNumber(new SensorConfig("s", "c", null, "x:1")));
        });
    }

    [Test]
    public void Validate_SpecExample_NoErrors() => Assert.That(Errors(Spec()), Is.Empty);

    [Test]
    public void Validate_UnknownPlugin() =>
        Assert.That(Errors(new RailwayConfig { Connections = [Conn("a", "Nope")] }), Is.EqualTo(new[] { "connection 'a': unknown plugin 'Nope'" }));

    [Test]
    public void Validate_DuplicateConnection() =>
        Assert.That(Errors(new RailwayConfig { Connections = [Conn("a"), Conn("a")] }), Is.EqualTo(new[] { "duplicate connection name 'a'" }));

    [Test]
    public void Validate_UnknownConnection_PerKind() {
        var c = Base() with {
            Locos = [new LocoConfig("l1", 3, "x")],
            Turnouts = [new AddressedConfig("t1", "x", 1)],
            Lights = [new LightConfig("g1", "x", 2)],
            Sensors = [new SensorConfig("s1", "x", 1, null)],
        };
        Assert.That(Errors(c), Is.EqualTo(new[] {
            "loco 'l1': unknown connection 'x'", "turnout 't1': unknown connection 'x'",
            "light 'g1': unknown connection 'x'", "sensor 's1': unknown connection 'x'"
        }));
    }

    [Test]
    public void Validate_LocoWithoutConnection_IsFine() =>
        Assert.That(Errors(Base() with { Locos = [new LocoConfig("l1", 3, null)], DefaultThrottleConnection = "a" }), Is.Empty);

    [Test]
    public void Validate_DuplicateId_AcrossKinds() {
        var c = Base() with { Locos = [new LocoConfig("x", 3, null)], Turnouts = [new AddressedConfig("x", "a", 1)] };
        Assert.That(Errors(c), Is.EqualTo(new[] { "duplicate id 'x'" }));
    }

    [Test]
    public void Validate_BlockUnknownSensor() =>
        Assert.That(Errors(Base() with { Blocks = [new BlockConfig("b", ["nope"])] }), Is.EqualTo(new[] { "block 'b': unknown sensor 'nope'" }));

    [Test]
    public void Validate_SignalUnknownSystem() {
        var c = Base() with { Signals = [new MastConfig("m", "sys", [])] };
        Assert.That(Errors(c), Is.EqualTo(new[] { "signal 'm': unknown system 'sys'" }));
    }

    [Test]
    public void Validate_AspectDecoder_MissingAspect() {
        var head = new HeadConfig("h", "aspect-decoder", "a", 301, new Dictionary<string, int> { ["Stop"] = 0 }, null);
        var c = Base() with {
            SignalSystems = [new SignalSystemConfig("sys", new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> {
                ["Stop"] = new Dictionary<string, IReadOnlyDictionary<string, string>>(),
                ["Clear"] = new Dictionary<string, IReadOnlyDictionary<string, string>>(),
            })],
            Signals = [new MastConfig("m", "sys", [head])],
        };
        Assert.That(Errors(c), Is.EqualTo(new[] { "signal 'm' head 'h': no mapping for aspect 'Clear'" }));
    }

    [Test]
    public void Validate_LampOutputs_MissingLamp() {
        var head = new HeadConfig("h", "lamp-outputs", "a", null, null, new Dictionary<string, int> { ["red"] = 1 });
        var c = Base() with {
            SignalSystems = [System("sys", "Clear", "h", "green")],
            Signals = [new MastConfig("m", "sys", [head])],
        };
        Assert.That(Errors(c), Is.EqualTo(new[] { "signal 'm' head 'h': no mapping for aspect 'Clear'" }));
    }

    [Test]
    public void Validate_UnknownDriver() {
        var head = new HeadConfig("h", "magic", "a", 1, null, null);
        var c = Base() with { SignalSystems = [System("sys", "Stop", "h", "red")], Signals = [new MastConfig("m", "sys", [head])] };
        Assert.That(Errors(c), Is.EqualTo(new[] { "signal 'm' head 'h': unknown driver 'magic'" }));
    }

    [Test]
    public void Validate_DefaultThrottleConnectionUnknown() =>
        Assert.That(Errors(Base() with { DefaultThrottleConnection = "zzz" }), Is.EqualTo(new[] { "defaultThrottleConnection: unknown connection 'zzz'" }));
}
