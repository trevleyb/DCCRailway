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
        foreach (var (name, content) in ConfigFolder.Serialise(config)) {
            var path = Path.Combine(folder, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!); // a panel goes in panels/
            File.WriteAllText(path, content);
        }
        return folder;
    }

    [Test]
    public void Folder_RoundTrip_IsIdentical() {
        var original = ConfigLoader.Load(Sample("simulator.json"));
        var folder = Write(original);

        var loaded = ConfigFolder.Load(folder);

        // Compared with plain System.Text.Json, not through ConfigFolder, so the check does not share its code.
        static string Plain<T>(IEnumerable<T> items) => JsonSerializer.Serialize(items);
        Assert.Multiple(() => {
            Assert.That(loaded.IsFolder, Is.True);
            Assert.That(loaded.Name, Is.EqualTo(original.Name));
            Assert.That(loaded.DefaultThrottleConnection, Is.EqualTo(original.DefaultThrottleConnection));
            Assert.That(Plain(loaded.Connections), Is.EqualTo(Plain(original.Connections)));
            Assert.That(Plain(loaded.Locos), Is.EqualTo(Plain(original.Locos)));
            Assert.That(Plain(loaded.Turnouts), Is.EqualTo(Plain(original.Turnouts)));
            Assert.That(Plain(loaded.Lights), Is.EqualTo(Plain(original.Lights)));
            Assert.That(Plain(loaded.Sensors), Is.EqualTo(Plain(original.Sensors)));
            Assert.That(Plain(loaded.Blocks), Is.EqualTo(Plain(original.Blocks)));
            Assert.That(Plain(loaded.SignalSystems), Is.EqualTo(Plain(original.SignalSystems)));
            Assert.That(Plain(loaded.Signals), Is.EqualTo(Plain(original.Signals)));
        });
    }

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
            Assert.That(doc.RootElement.GetProperty("items").GetArrayLength(), Is.EqualTo(2));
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
    public void Folder_MissingVersion_Throws() {
        var folder = Write(new RailwayConfig());
        File.WriteAllText(Path.Combine(folder, "locos.json"), """{ "items": [ { "id": "a", "address": 3 } ] }""");

        var ex = Assert.Throws<JsonException>(() => ConfigFolder.Load(folder));

        Assert.That(ex.Message, Does.Contain("locos.json"));
    }

    [Test]
    public void Folder_MissingVersion_InRailwayJson_Throws() {
        var folder = Write(new RailwayConfig());
        File.WriteAllText(Path.Combine(folder, "railway.json"), """{ "name": "x" }""");

        var ex = Assert.Throws<JsonException>(() => ConfigFolder.Load(folder));

        Assert.That(ex.Message, Does.Contain("railway.json"));
    }

    [Test]
    public void Folder_UnknownTopLevelKey_Throws() {
        var folder = Write(new RailwayConfig());
        File.WriteAllText(Path.Combine(folder, "locos.json"), """{ "version": 1, "item": [ { "id": "a", "address": 3 } ] }""");

        var ex = Assert.Throws<JsonException>(() => ConfigFolder.Load(folder));

        Assert.That(ex.Message, Does.Contain("locos.json").And.Contain("item"));
    }

    [Test]
    public void Folder_UnknownKey_InRailwayJson_Throws() {
        var folder = Write(new RailwayConfig());
        File.WriteAllText(Path.Combine(folder, "railway.json"), """{ "version": 1, "nmae": "x" }""");

        var ex = Assert.Throws<JsonException>(() => ConfigFolder.Load(folder));

        Assert.That(ex.Message, Does.Contain("railway.json").And.Contain("nmae"));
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

    /// <summary>
    /// The layout-demo sample is rules-demo.json split, file for file: its header (railway.json's) and its note included.
    /// Change one, and split it again into the other.
    /// </summary>
    [Test]
    public async Task Split_RulesDemoSample_IsTheLayoutDemoSample() {
        var target = Path.Combine(_tmp, "split");
        var console = new TestConsole();

        var code = await CliApp.RunAsync(["config", "split", Sample("rules-demo.json"), target], console).WaitAsync(Wait);

        Assert.That(code, Is.EqualTo(0), console.Output);
        static Dictionary<string, string> Files(string folder) => Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(folder, f).Replace('\\', '/'), File.ReadAllText);
        var demo = Files(Sample("layout-demo"));
        Assert.Multiple(() => {
            Assert.That(Files(target), Is.EqualTo(demo));
            Assert.That(demo["railway.json"], Does.StartWith("//"), "the sample shows a header");
            Assert.That(demo.Values.Count(t => t.Contains("\"note\": ")), Is.EqualTo(1), "the sample shows a note");
        });
    }

    /// <summary>A folder only loads <c>rules/*.rules</c>: a book under another name is written with that ending.</summary>
    [Test]
    public async Task Split_BookNotNamedRules_IsRenamedSoItLoads() {
        var source = SingleFileWithBooks("my.book.txt");
        var target = Path.Combine(_tmp, "split");
        var console = new TestConsole();

        var code = await CliApp.RunAsync(["config", "split", source, target], console).WaitAsync(Wait);

        Assert.That(code, Is.EqualTo(0), console.Output);
        Assert.That(ConfigLoader.Load(target).RuleBooks, Is.EqualTo(new[] { "rules/my.book.rules" }));
        Assert.That(File.ReadAllText(Path.Combine(target, "rules", "my.book.rules")), Is.EqualTo(File.ReadAllText(Path.Combine(_tmp, "my.book.txt"))));
    }

    [Test]
    public async Task Split_RenamedBookCollides_IsRefused_AndWritesNothing() {
        var source = SingleFileWithBooks("demo.txt", "demo.rules");
        var target = Path.Combine(_tmp, "split");
        var console = new TestConsole { Profile = { Width = 400 } };

        var code = await CliApp.RunAsync(["config", "split", source, target], console).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(code, Is.EqualTo(1), console.Output);
            Assert.That(console.Output, Does.Contain("rule books 'demo.txt' and 'demo.rules' would both be written as 'rules/demo.rules'"));
            Assert.That(Directory.Exists(target), Is.False);
        });
    }

    /// <summary>A single-file config in the temp folder with a small rule book under each file name.</summary>
    private string SingleFileWithBooks(params string[] files) {
        for (var i = 0; i < files.Length; i++)
            File.WriteAllText(Path.Combine(_tmp, files[i]), $"book \"book{i}\"\nstop \"Stop\"\n\naspects\n  Stop = top red\n");
        var config = Path.Combine(_tmp, "layout.json");
        File.WriteAllText(config, $$"""{ "connections": [], "ruleBooks": [ {{string.Join(", ", files.Select(f => $"\"{f}\""))}} ] }""");
        return config;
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
