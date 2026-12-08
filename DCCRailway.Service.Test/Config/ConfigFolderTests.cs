using System.Text.Json;
using DCCRailway.Cli;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Service.Config;
using Spectre.Console.Testing;

namespace DCCRailway.Service.Test.Config;

[TestFixture]
public class ConfigFolderTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private string _tmp = "";

    private static string Sample(string name) => Path.Combine(AppContext.BaseDirectory, "Samples", name);

    [SetUp]
    public void SetUp() => _tmp = Directory.CreateTempSubdirectory("dcc-config-folder-").FullName;

    [TearDown]
    public void TearDown() {
        if (Directory.Exists(_tmp)) Directory.Delete(_tmp, true);
    }

    private string Write(RailwayConfig config) {
        var folder = Path.Combine(_tmp, "layout");
        Directory.CreateDirectory(folder);
        foreach (var (name, content) in ConfigFolder.Serialise(config)) File.WriteAllText(Path.Combine(folder, name), content);
        return folder;
    }

    [Test]
    public void Folder_RoundTrip_IsIdentical() {
        var original = ConfigLoader.Load(Sample("simulator.json"));
        var folder = Write(original);

        var loaded = ConfigFolder.Load(folder);

        Assert.Multiple(() => {
            Assert.That(ConfigFolder.Serialise(loaded), Is.EqualTo(ConfigFolder.Serialise(original)));
            Assert.That(loaded.IsFolder, Is.True);
            Assert.That(loaded.Name, Is.EqualTo(original.Name));
            Assert.That(loaded.DefaultThrottleConnection, Is.EqualTo(original.DefaultThrottleConnection));
            Assert.That(loaded.Connections, Is.EqualTo(original.Connections).Using<ConnectionConfig>(SameConnection));
            Assert.That(loaded.Locos, Is.EqualTo(original.Locos));
            Assert.That(loaded.Turnouts, Is.EqualTo(original.Turnouts));
            Assert.That(loaded.Lights, Is.EqualTo(original.Lights));
            Assert.That(loaded.Sensors, Is.EqualTo(original.Sensors));
            Assert.That(loaded.Blocks.Select(b => (b.Id, string.Join(",", b.Sensors))), Is.EqualTo(original.Blocks.Select(b => (b.Id, string.Join(",", b.Sensors)))));
            Assert.That(loaded.SignalSystems.Select(s => s.Id), Is.EqualTo(original.SignalSystems.Select(s => s.Id)));
            Assert.That(loaded.Signals.Select(s => s.Id), Is.EqualTo(original.Signals.Select(s => s.Id)));
        });
    }

    private static bool SameConnection(ConnectionConfig a, ConnectionConfig b) =>
        a.Id == b.Id && a.Plugin == b.Plugin && a.Adapter == b.Adapter && a.StopOnDisconnect == b.StopOnDisconnect
        && a.Pollers.SequenceEqual(b.Pollers) && a.Options.OrderBy(o => o.Key).SequenceEqual(b.Options.OrderBy(o => o.Key));

    [Test]
    public void Folder_MissingKindFile_IsEmptyList() {
        var folder = Write(ConfigLoader.Load(Sample("simulator.json")));
        File.Delete(Path.Combine(folder, "lights.json"));

        Assert.That(ConfigFolder.Load(folder).Lights, Is.Empty);
    }

    [Test]
    public void Folder_LoadsEveryRulesFile() {
        var folder = Write(new RailwayConfig());
        Directory.CreateDirectory(Path.Combine(folder, "rules"));
        File.Copy(Sample("rules/demo.rules"), Path.Combine(folder, "rules", "a.rules"));
        File.Copy(Sample("rules/ucor-1970s.rules"), Path.Combine(folder, "rules", "b.rules"));

        var c = ConfigFolder.Load(folder);

        Assert.That(c.RuleBooks, Is.EqualTo(new[] { "rules/a.rules", "rules/b.rules" }));
    }

    [Test]
    public void Folder_FileShape() {
        var folder = Write(ConfigLoader.Load(Sample("rules-demo.json")));

        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "turnouts.json")));

        Assert.Multiple(() => {
            Assert.That(doc.RootElement.GetProperty("version").GetInt32(), Is.EqualTo(1));
            Assert.That(doc.RootElement.GetProperty("items").ValueKind, Is.EqualTo(JsonValueKind.Array));
            Assert.That(doc.RootElement.GetProperty("items").GetArrayLength(), Is.EqualTo(1));
        });
    }

    [Test]
    public void Connection_NameAliasReadsAsId() {
        var folder = Write(new RailwayConfig());
        File.WriteAllText(Path.Combine(folder, "connections.json"), """{ "version": 1, "items": [ { "name": "nce", "plugin": "NCEPowerCab" } ] }""");

        var c = ConfigFolder.Load(folder);

        Assert.Multiple(() => {
            Assert.That(c.Connections[0].Id, Is.EqualTo("nce"));
            Assert.That(c.Connections[0].Name, Is.EqualTo("nce"));
            Assert.That(ConfigFolder.Serialise(c)["connections.json"], Does.Contain("\"id\": \"nce\"").And.Not.Contain("\"name\""));
        });
    }

    [Test]
    public void Connection_IdWinsOverNameAlias_InEitherOrder() {
        var folder = Write(new RailwayConfig());
        File.WriteAllText(Path.Combine(folder, "connections.json"),
            """{ "version": 1, "items": [ { "name": "old", "id": "a", "plugin": "X" }, { "id": "b", "name": "old", "plugin": "X" } ] }""");

        Assert.That(ConfigFolder.Load(folder).Connections.Select(c => c.Id), Is.EqualTo(new[] { "a", "b" }));
    }

    [Test]
    public void Folder_UnsupportedVersion_Throws() {
        var folder = Write(new RailwayConfig());
        File.WriteAllText(Path.Combine(folder, "locos.json"), """{ "version": 2, "items": [] }""");

        Assert.Throws<JsonException>(() => ConfigFolder.Load(folder));
    }

    [Test]
    public void Loader_FolderPath_LoadsFolder_FilePath_IsNotFolder() {
        var folder = Write(ConfigLoader.Load(Sample("simulator.json")));

        Assert.Multiple(() => {
            Assert.That(ConfigLoader.Load(folder).IsFolder, Is.True);
            Assert.That(ConfigLoader.Load(Sample("simulator.json")).IsFolder, Is.False);
        });
    }

    [Test]
    public async Task Split_RulesDemoSample_LoadsEqual() {
        var target = Path.Combine(_tmp, "split");
        var console = new TestConsole();

        var code = await CliApp.RunAsync(["config", "split", Sample("rules-demo.json"), target], console).WaitAsync(Wait);

        Assert.That(code, Is.EqualTo(0), console.Output);
        var original = ConfigLoader.Load(Sample("rules-demo.json"));
        var split = ConfigLoader.Load(target);
        Assert.Multiple(() => {
            Assert.That(ConfigFolder.Serialise(split), Is.EqualTo(ConfigFolder.Serialise(original)));
            Assert.That(split.RuleBooks, Is.EqualTo(new[] { "rules/demo.rules" }));
            Assert.That(File.ReadAllText(Path.Combine(target, "rules", "demo.rules")), Is.EqualTo(File.ReadAllText(Sample("rules/demo.rules"))));
        });

        var check = new TestConsole();
        var checkCode = await CliApp.RunAsync(["config", "check", target], check).WaitAsync(Wait);
        Assert.That(checkCode, Is.EqualTo(0), check.Output);
    }

    [Test]
    public async Task Split_NonEmptyFolder_IsRefused_AndWritesNothing() {
        var target = Path.Combine(_tmp, "busy");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "keep.txt"), "x");
        var console = new TestConsole();

        var code = await CliApp.RunAsync(["config", "split", Sample("simulator.json"), target], console).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(code, Is.EqualTo(1));
            Assert.That(Directory.GetFileSystemEntries(target).Length, Is.EqualTo(1));
        });
    }
}
