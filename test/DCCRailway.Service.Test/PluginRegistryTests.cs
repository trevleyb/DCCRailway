using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Controllers;
using DCCRailway.Controller.NCE;
using DCCRailway.Controller.NCE.Actions.Commands;
using DCCRailway.Service.Test.Fakes;
using Serilog.Core;

namespace DCCRailway.Service.Test;

[ConnectionPlugin("Test", Aliases = ["T1"])]
public sealed class TestFactory : IConnectionFactory {
    public IConnection Create(ConnectionConfig config, Serilog.ILogger logger) => new FakeConnection(name: config.Name);
}

[ConnectionPlugin("Test")]
public sealed class DuplicateNameFactory : IConnectionFactory {
    public IConnection Create(ConnectionConfig config, Serilog.ILogger logger) => throw new NotSupportedException();
}

public class NotAFactory { }

[TestFixture]
public class PluginRegistryTests {
    private static ConnectionPluginRegistry NewRegistry() => new(Logger.None);

    [Test]
    public void A_plugin_says_its_adapters_and_whether_it_is_a_simulator() {
        var registry = NewRegistry();
        registry.Register(typeof(DCCRailway.Controller.NCE.Connections.NcePowerCabFactory));
        registry.Register(typeof(DCCRailway.Controller.Virtual.Simulation.SimulatorFactory));
        registry.Register(typeof(TestFactory));

        Assert.That(registry.TryGet("NCEPowerCab", out var cab) ? (cab.Adapters, cab.Simulator) : default,
            Is.EqualTo(((IReadOnlyList<string>)new[] { "NCEUSBSerial", "NCESerial" }, false)));
        Assert.That(registry.TryGet("Simulator", out var sim) ? (sim.Adapters.Count, sim.Simulator) : default, Is.EqualTo((0, true)));
        Assert.That(registry.TryGet("Test", out var test) ? (test.Adapters.Count, test.Simulator) : default, Is.EqualTo((0, false)));
    }

    [Test]
    public void Register_FindsByNameAndAlias_CaseInsensitive() {
        var registry = NewRegistry();
        registry.Register(typeof(TestFactory));

        Assert.Multiple(() => {
            Assert.That(registry.TryGet("test", out var byName), Is.True);
            Assert.That(byName!.FactoryType, Is.EqualTo(typeof(TestFactory)));
            Assert.That(registry.TryGet("t1", out var byAlias), Is.True);
            Assert.That(byAlias!.Name, Is.EqualTo("Test"));
            Assert.That(registry.TryGet("nope", out _), Is.False);
        });
    }

    [Test]
    public void Register_DuplicateName_Throws() {
        var registry = NewRegistry();
        registry.Register(typeof(TestFactory));
        Assert.Throws<ArgumentException>(() => registry.Register(typeof(DuplicateNameFactory)));
    }

    [Test]
    public void Register_InvalidType_Throws() {
        var registry = NewRegistry();
        Assert.Throws<ArgumentException>(() => registry.Register(typeof(NotAFactory)));
    }

    [Test]
    public void Create_KnownPlugin_UsesFactory() {
        var registry = NewRegistry();
        registry.Register(typeof(TestFactory));
        var connection = registry.Create(new ConnectionConfig { Name = "c1", Plugin = "t1" });
        Assert.That(connection, Is.InstanceOf<FakeConnection>());
    }

    [Test]
    public void Create_UnknownPlugin_ListsKnownPlugins() {
        var registry = NewRegistry();
        registry.Register(typeof(TestFactory));
        var ex = Assert.Throws<ArgumentException>(() => registry.Create(new ConnectionConfig { Name = "x", Plugin = "Nope" }));
        Assert.Multiple(() => {
            Assert.That(ex!.Message, Does.Contain("Unknown plugin 'Nope'"));
            Assert.That(ex.Message, Does.Contain("Test"));
        });
    }

    [Test]
    public void ScanFolder_SkipsUnloadableDll() {
        var folder = Path.Combine(Path.GetTempPath(), "dccr-scan-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try {
            File.WriteAllText(Path.Combine(folder, "DCCRailway.Controller.Bad.dll"), "not a dll");
            var registry = NewRegistry();
            Assert.That(registry.ScanFolder(folder), Is.EqualTo(0));
        } finally {
            Directory.Delete(folder, true);
        }
    }

    [Test]
    public void ScanFolder_FindsPluginsAndIsRepeatable() {
        var registry = NewRegistry();
        var first = registry.ScanFolder(AppContext.BaseDirectory, "DCCRailway.Service.Test.dll");
        var second = registry.ScanFolder(AppContext.BaseDirectory, "DCCRailway.Service.Test.dll");
        Assert.Multiple(() => {
            Assert.That(first, Is.EqualTo(7), "TestFactory, SensorFakeFactory (BlockTests), LampFakeFactory (SignalRulesAcceptanceTests), HangFakeFactory (BoundedWaitTests), GateFakeFactory (TurnoutTests), FakeListenerFactory (HeardStateTests) and VersionFakeFactory (ConnectionVersionTests); DuplicateNameFactory is skipped");
            Assert.That(second, Is.EqualTo(0));
        });
    }

    [Test]
    public void CommandManager_CreateByName_ReturnsCommand() {
        var cab = new NcePowerCab(Logger.None) { Adapter = new FakeAdapter() };
        var manager = new CommandManager(Logger.None, cab, typeof(NcePowerCab).Assembly);

        var command = manager.Create("LocoSetSpeed", cab.Adapter!);

        Assert.That(command, Is.InstanceOf<NCELocoSetSpeed>());
    }

    [Test]
    public void CommandManager_CreateByName_Unknown_Throws() {
        var cab = new NcePowerCab(Logger.None) { Adapter = new FakeAdapter() };
        var manager = new CommandManager(Logger.None, cab, typeof(NcePowerCab).Assembly);
        Assert.Throws<ApplicationException>(() => manager.Create("NoSuchCommand", cab.Adapter!));
    }
}
