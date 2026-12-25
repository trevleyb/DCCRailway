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

    private static ConnectionPluginRegistry Registry() {
        var r = new ConnectionPluginRegistry(Logger.None);
        r.Register(typeof(SimulatorFactory));
        r.Register(typeof(NcePowerCabFactory));
        r.Register(typeof(NcePowerProFactory));
        r.Register(typeof(TestFactory)); // no services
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
    public void Load_RulesLayout_ReadsRuleBooksBindingsAndStyle() {
        var path = Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "rules-layout.json");
        var c = ConfigLoader.Load(path);
        Assert.Multiple(() => {
            Assert.That(c.RuleBooks, Is.EqualTo(new[] { "rules-layout.rules" }));
            Assert.That(c.BaseDirectory, Is.EqualTo(Path.GetDirectoryName(Path.GetFullPath(path))));
            var aEast = c.Signals.Single(s => s.Id == "A-east");
            Assert.That(aEast.Rules!["pattern"], Is.EqualTo("turnout-signal"));
            Assert.That(aEast.Rules["divSignal"], Is.EqualTo("C-east"));
            Assert.That(c.Signals.Single(s => s.Id == "C-east").Heads[0].Style, Is.EqualTo("searchlight"));
            Assert.That(c.Signals.Single(s => s.Id == "C-east").Heads[1].Style, Is.Null);
        });
    }

    [Test]
    public void Load_NoRuleBooks_DefaultsToEmpty() {
        var c = Spec();
        Assert.Multiple(() => {
            Assert.That(c.RuleBooks, Is.Empty);
            Assert.That(c.Signals[0].Rules, Is.Null);
        });
    }

    [Test]
    public void Load_LegacySampleSettings_MapsToDefaultConnection() {
        var c = ConfigLoader.Load(Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "legacy.Settings.json"));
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
            Turnouts = [new TurnoutConfig("t1", "x", 1)],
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
    public void Validate_DuplicateId_WithinAKind_SaysAnother() {
        var c = Base() with { Turnouts = [new TurnoutConfig("x", "a", 1), new TurnoutConfig("x", "a", 2)] };
        Assert.That(Errors(c), Does.Contain("duplicate id 'x': another turnout has it already"));
    }

    [Test]
    public void Validate_DuplicateId_AcrossKinds() {
        var c = Base() with { Locos = [new LocoConfig("x", 3, null)], Turnouts = [new TurnoutConfig("x", "a", 1)] };
        Assert.That(Errors(c), Is.EqualTo(new[] { "duplicate id 'x': a loco has it already" }));
    }

    [Test]
    public void Turnout_BadStartupOrFeedback_IsError() {
        var c = Base() with {
            Sensors = [new SensorConfig("fb", "a", 4, null)],
            Turnouts = [
                new TurnoutConfig("ok1", "a", 1, "Thrown", "fb"), new TurnoutConfig("ok2", "a", 2, "none", "2:3"),
                new TurnoutConfig("bad-startup", "a", 3, "open"), new TurnoutConfig("bad-fb", "a", 4, "normal", "nope"),
                new TurnoutConfig("bad-pin", "a", 5, "normal", "0:3")
            ]
        };
        Assert.That(Errors(c), Is.EqualTo(new[] {
            "turnout 'bad-startup': startup must be normal, thrown or none, got 'open'",
            "turnout 'bad-fb': feedback 'nope' must be a sensor id or an aiu 'cab:pin'",
            "turnout 'bad-pin': feedback '0:3' must be a sensor id or an aiu 'cab:pin'"
        }));
    }

    [Test]
    public void Turnout_AiuFeedbackOnConnectionWithoutSensors_IsError() {
        var c = new RailwayConfig {
            Connections = [Conn("a"), Conn("t", "Test")],
            Sensors = [new SensorConfig("fb", "a", 4, null)],
            Turnouts = [new TurnoutConfig("t1", "t", 1, "none", "2:3"), new TurnoutConfig("t2", "t", 2, "none", "fb")]
        };
        Assert.That(Errors(c), Is.EqualTo(new[] {
            "turnout 't1': connection 't' does not support turnout",
            "turnout 't1': connection 't' does not support sensor",
            "turnout 't2': connection 't' does not support turnout"
        }), "a sensor-id feedback is checked on the sensor's own connection");
    }

    [Test]
    public void Turnout_SameConnectionAndAddress_IsError() {
        var c = Base() with {
            Connections = [Conn("a"), Conn("b")],
            Turnouts = [new TurnoutConfig("t1", "a", 5), new TurnoutConfig("t2", "A", 5), new TurnoutConfig("t3", "b", 5)]
        };
        Assert.That(Errors(c), Is.EqualTo(new[] { "turnout 't2': connection 'A' address 5 is already turnout 't1'" }));
    }

    [Test]
    public void Turnout_BadFeedbackSettle_IsError() =>
        Assert.That(Errors(Base() with { Turnouts = [new TurnoutConfig("t1", "a", 1, FeedbackSettleMs: 0)] }),
            Is.EqualTo(new[] { "turnout 't1': feedbackSettleMs must be more than 0, got 0" }));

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

    // ---- plugin-level checks, warnings ----------------------------------------------------------

    private static ConnectionConfig Nce(string name, string adapterType = "NCEUSBSerial", string? port = "/dev/null",
                                        IReadOnlyList<PollerConfig>? pollers = null, Dictionary<string, string>? options = null) => new() {
        Name = name, Plugin = "NCEPowerCab", Adapter = new AdapterConfig { Type = adapterType, Port = port },
        Pollers = pollers ?? [], Options = options ?? new Dictionary<string, string>()
    };

    [Test]
    public void Validate_PluginCreateFails_ReportsReason() {
        var c = new RailwayConfig { Connections = [Nce("n", port: null)] };
        Assert.That(Errors(c), Is.EqualTo(new[] { "connection 'n': choose the port the NCE adapter is on" }));
    }

    [Test]
    public void Validate_AiuCabNotAllowed_IsAnError() {
        var c = new RailwayConfig {
            Connections = [Nce("n", pollers: [new PollerConfig { Cab = 2 }], options: new() { ["aiuAllowedCabs"] = "4-10" })]
        };
        Assert.That(Errors(c).Single(), Is.EqualTo("connection 'n': AIU cab 2 is not one of the cabs the USB interface allows (4, 5, 6, 7, 8, 9, 10)"));
    }

    [Test]
    public void Check_UsbAiuWithoutAllowedCabs_Warns() {
        var c = new RailwayConfig { Connections = [Nce("n", pollers: [new PollerConfig { Cab = 4 }])] };
        var result = ConfigValidator.Check(c, Registry());
        Assert.Multiple(() => {
            Assert.That(result.Errors, Is.Empty);
            Assert.That(result.Warnings, Is.EqualTo(new[] {
                "connection 'n': AIU over USB: set the cab numbers your USB interface allows"
            }));
        });
    }

    [Test]
    public void Check_UsbAiuWithAllowedCabs_OrSerial_NoWarning() {
        var c = new RailwayConfig {
            Connections = [
                Nce("u", pollers: [new PollerConfig { Cab = 4 }], options: new() { ["aiuAllowedCabs"] = "4" }),
                Nce("s", "NCESerial", pollers: [new PollerConfig { Cab = 4 }])
            ]
        };
        Assert.That(ConfigValidator.Check(c, Registry()).Warnings, Is.Empty);
    }

    // ---- rules ---------------------------------------------------------------------------------

    [TestCase(-1)]
    [TestCase(10000)]
    public void Validate_LocoAddressOutOfRange(int address) =>
        Assert.That(Errors(Base() with { Locos = [new LocoConfig("l1", address, "a")] }),
            Is.EqualTo(new[] { $"loco 'l1': address must be 1-9999, got {address}" }));

    [Test] // 2026-12-26: an imported roster entry with no address yet is kept, with a warning
    public void Validate_LocoWithNoAddressIsAWarningNotAnError() {
        var c = Base() with { Locos = [new LocoConfig("l1", 0, "a")] };
        Assert.That(Errors(c), Is.Empty);
        Assert.That(ConfigValidator.Check(c, Registry()).Warnings, Does.Contain("loco 'l1': has no DCC address (0), so it cannot be driven until it has one"));
    }

    [Test]
    public void Validate_LampStateInvalid() {
        var head = new HeadConfig("h", "lamp-outputs", "a", null, null, new Dictionary<string, int> { ["red"] = 1 });
        var c = Base() with {
            SignalSystems = [new SignalSystemConfig("sys", new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> {
                ["Stop"] = new Dictionary<string, IReadOnlyDictionary<string, string>> { ["h"] = new Dictionary<string, string> { ["red"] = "blink" } }
            })],
            Signals = [new MastConfig("m", "sys", [head])],
        };
        Assert.That(Errors(c), Is.EqualTo(new[] { "signal system 'sys' aspect 'Stop' head 'h' lamp 'red': state must be on, off or flash, got 'blink'" }));
    }

    [TestCase(16)]
    [TestCase(-1)]
    [TestCase(29)]
    public void Validate_AspectDecoderNumberInvalid(int number) {
        var head = new HeadConfig("h", "aspect-decoder", "a", 301, new Dictionary<string, int> { ["Stop"] = number }, null);
        var c = Base() with {
            SignalSystems = [new SignalSystemConfig("sys", new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> {
                ["Stop"] = new Dictionary<string, IReadOnlyDictionary<string, string>>()
            })],
            Signals = [new MastConfig("m", "sys", [head])],
        };
        Assert.That(Errors(c), Is.EqualTo(new[] { $"signal 'm' head 'h': aspect 'Stop' number must be 0-15, 30 or 31, got {number}" }));
    }

    [TestCase(0)]
    [TestCase(15)]
    [TestCase(30)]
    [TestCase(31)]
    public void Validate_AspectDecoderNumberValid(int number) {
        var head = new HeadConfig("h", "aspect-decoder", "a", 301, new Dictionary<string, int> { ["Stop"] = number }, null);
        var c = Base() with {
            SignalSystems = [new SignalSystemConfig("sys", new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> {
                ["Stop"] = new Dictionary<string, IReadOnlyDictionary<string, string>>()
            })],
            Signals = [new MastConfig("m", "sys", [head])],
        };
        Assert.That(Errors(c), Is.Empty);
    }

    [Test]
    public void Validate_HeadWithoutConnection() {
        var head = new HeadConfig("h", "lamp-outputs", null!, null, null, new Dictionary<string, int> { ["red"] = 1 });
        var c = Base() with { SignalSystems = [System("sys", "Stop", "h", "red")], Signals = [new MastConfig("m", "sys", [head])] };
        Assert.That(Errors(c), Is.EqualTo(new[] { "signal 'm' head 'h': no connection" }));
    }

    [Test]
    public void Validate_SensorNeedsNumberOrAiu() =>
        Assert.That(Errors(Base() with { Sensors = [new SensorConfig("s1", "a", null, null)] }),
            Is.EqualTo(new[] { "sensor 's1': needs a number or an aiu 'cab:pin'" }));

    [TestCase("0:3")]
    [TestCase("4:0")]
    [TestCase("x:1")]
    public void Validate_SensorAiuInvalid(string aiu) =>
        Assert.That(Errors(Base() with { Sensors = [new SensorConfig("s1", "a", null, aiu)] }),
            Is.EqualTo(new[] { $"sensor 's1': aiu '{aiu}' must be 'cab:pin' with cab and pin 1 or more" }));

    [Test]
    public void SensorNumber_AiuBelowOne_Throws() =>
        Assert.Throws<FormatException>(() => ConfigLoader.SensorNumber(new SensorConfig("s", "c", null, "0:1")));

    [Test]
    public void Validate_AdapterTimeoutMustBePositive() {
        var c = new RailwayConfig { Connections = [Nce("a") with { Adapter = new AdapterConfig { Type = "NCEUSBSerial", Port = "/dev/null", TimeoutMs = 0 } }] };
        Assert.That(Errors(c), Is.EqualTo(new[] { "connection 'a': the answer time must be more than 0 ms, got 0" }));
    }

    [Test]
    public void Validate_ConnectionLacksService() {
        var head = new HeadConfig("h", "aspect-decoder", "t", 301, new Dictionary<string, int> { ["Stop"] = 0 }, null);
        var c = new RailwayConfig {
            Connections = [Conn("a"), Conn("t", "Test")],
            DefaultThrottleConnection = "t",
            Locos = [new LocoConfig("l1", 3, null)],
            Turnouts = [new TurnoutConfig("t1", "t", 1)],
            Lights = [new LightConfig("g1", "t", 2)],
            Sensors = [new SensorConfig("s1", "t", 1, null)],
            SignalSystems = [new SignalSystemConfig("sys", new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> {
                ["Stop"] = new Dictionary<string, IReadOnlyDictionary<string, string>>()
            })],
            Signals = [new MastConfig("m", "sys", [head])],
        };
        Assert.That(Errors(c), Is.EqualTo(new[] {
            "loco 'l1': connection 't' does not support throttle",
            "turnout 't1': connection 't' does not support turnout",
            "light 'g1': connection 't' does not support light",
            "sensor 's1': connection 't' does not support sensor",
            "signal 'm': connection 't' does not support signal",
        }));
    }

    // ---- long addresses, legacy ------------------------------------------------------------------

    [Test]
    public void Load_LocoLong_DefaultsFalse() {
        var path = Path.Combine(Path.GetTempPath(), $"dcc-long-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, """{ "connections": [], "locos": [ { "id": "a", "address": 3 }, { "id": "b", "address": 3, "long": true } ] }""");
        try {
            var c = ConfigLoader.Load(path);
            Assert.That(c.Locos.Select(l => l.Long), Is.EqualTo(new[] { false, true }));
        } finally {
            File.Delete(path);
        }
    }

    [Test]
    public void Load_Legacy_CarriesAdapterPortAndBaud() {
        var path = Path.Combine(Path.GetTempPath(), $"dcc-legacy-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, """
            { "Controller": { "Name": "NCEPowerCab",
                "Adapter": { "Name": "NCEUSBSerial", "Parameters": [
                    { "Name": "PortName", "Value": "/dev/tty.usb1", "ObjType": "System.String" },
                    { "Name": "BaudRate", "Value": "19200", "ObjType": "System.Int32" } ] } } }
            """);
        try {
            var a = ConfigLoader.Load(path).Connections[0].Adapter!;
            Assert.That((a.Type, a.Port, a.Baud), Is.EqualTo(("NCEUSBSerial", "/dev/tty.usb1", 19200)));
        } finally {
            File.Delete(path);
        }
    }

    private static RailwayConfig DemoLayout() => ConfigLoader.Load(Path.Combine(AppContext.BaseDirectory, "Samples", "layout-demo"));

    [Test]
    public void The_demo_layout_checks_clean_and_its_panels_join() {
        var demo = DemoLayout();
        var t = DCCRailway.Service.Topology.TrackTopology.Of(demo);
        Assert.Multiple(() => {
            Assert.That(ConfigValidator.Check(demo, Registry()).Errors, Is.Empty);
            Assert.That(t.Problems, Is.Empty);
            Assert.That(t.LooseEnds, Is.Empty, "every line ends in an end piece or joins the other panel");
        });
    }

    [Test]
    public void The_demo_yard_link_carries_C_into_E() {
        var demo = DemoLayout();
        var t = DCCRailway.Service.Topology.TrackTopology.Of(demo);
        var main = demo.Panels.Single(p => p.Id == "main-line");
        var yard = demo.Panels.Single(p => p.Id == "yard");
        var lastC = main.Pieces.Select((p, i) => (p, i)).Where(x => x.p.Block == "C").MaxBy(x => x.p.Col).i;
        var anE = yard.Pieces.Select((p, i) => (p, i)).First(x => x.p.Block == "E").i;
        Assert.That(t.Trace(new("main-line", lastC), new("yard", anE)), Is.Not.Empty);
    }
}
