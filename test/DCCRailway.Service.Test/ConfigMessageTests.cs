using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Config;
using Serilog.Core;

namespace DCCRailway.Service.Test;

/// <summary>Every checker error says which item it is about, beside its unchanged text.</summary>
[TestFixture]
public class ConfigMessageTests {
    private static ConnectionPluginRegistry Plugins() {
        var r = new ConnectionPluginRegistry(Logger.None);
        r.Register(typeof(SimulatorFactory));
        return r;
    }

    private static readonly RailwayConfig Bad = new() {
        Connections = [new ConnectionConfig { Id = "sim", Plugin = "Simulator" }],
        Turnouts = [new TurnoutConfig("132", "nope", 132), new TurnoutConfig("t2", "sim", 2) { Area = "  " }],
        Lights = [new LightConfig("x", "sim", 5)],
        Sensors = [new SensorConfig("x", "sim", 1, null)],
        Routes = [new RouteConfig("r1", [new RouteTurnout("ghost", "normal")])],
        RouteStepMs = -1
    };

    [Test]
    public void Each_error_carries_its_kind_and_id() {
        var check = ConfigValidator.Check(Bad, Plugins());

        Assert.That(check.ErrorItems.Select(m => m.Text), Is.EqualTo(check.Errors));
        Assert.That(check.ErrorItems, Has.Some.EqualTo(new ConfigMessage("turnout '132': unknown connection 'nope'", "turnouts", "132")));
        Assert.That(check.ErrorItems, Has.Some.Matches<ConfigMessage>(m => m.Kind == "routes" && m.Id == "r1"));
        Assert.That(check.ErrorItems, Has.Some.Matches<ConfigMessage>(m => m.Text.StartsWith("railway:") && m.Kind == "railway" && m.Id is null));
        Assert.That(check.ErrorItems, Has.Some.Matches<ConfigMessage>(m => m.Text.StartsWith("duplicate id 'x': ", StringComparison.Ordinal) && m.Kind is null && m.Id == "x"));
    }

    [Test]
    public void A_blank_field_names_its_item() {
        var check = ConfigValidator.Check(Bad, Plugins());

        Assert.That(check.ErrorItems, Has.Some.EqualTo(
            new ConfigMessage("turnout 't2': area must not be blank; leave it out instead", "turnouts", "t2")));
    }

    [Test]
    public void A_signal_system_name_uses_its_path_name() {
        var c = new RailwayConfig {
            Connections = [new ConnectionConfig { Id = "sim", Plugin = "Simulator" }],
            SignalSystems = [new SignalSystemConfig("s1", new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> {
                ["stop"] = new Dictionary<string, IReadOnlyDictionary<string, string>> { ["top"] = new Dictionary<string, string> { ["red"] = "dim" } }
            })]
        };

        var check = ConfigValidator.Check(c, Plugins());

        Assert.That(check.ErrorItems, Has.Some.Matches<ConfigMessage>(m => m.Kind == "signal-systems" && m.Id == "s1"));
        Assert.That(check.ErrorItems.Select(m => m.Text), Is.EqualTo(check.Errors));
    }

    [Test]
    public void A_mast_finding_names_the_mast() {
        var c = new RailwayConfig {
            Connections = [new ConnectionConfig { Id = "sim", Plugin = "Simulator" }],
            Signals = [new MastConfig("m1", "nowhere", [])]
        };

        var check = ConfigValidator.Check(c, Plugins());

        Assert.That(check.ErrorItems, Has.Some.EqualTo(new ConfigMessage("signal 'm1': unknown system 'nowhere'", "signals", "m1")));
        Assert.That(check.ErrorItems.Select(m => m.Text), Is.EqualTo(check.Errors));
    }
}
