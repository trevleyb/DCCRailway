using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DCCRailway.Cli;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Config;
using DCCRailway.Service.Test.Fakes;
using Serilog.Core;
using Spectre.Console.Testing;

namespace DCCRailway.Service.Test.Config;

/// <summary>A new item of each kind for the abcd fixture, with a note. A kind with no sample fails the test that asks for it.</summary>
internal static class NoteSamples {
    public static string Note(ConfigKind kind) => $"note on {kind}: keep me";

    /// <summary>The new item of <paramref name="kind"/> (id <c>Id(kind)</c>), with its note.</summary>
    public static JsonObject Item(ConfigKind kind) {
        var item = kind switch {
            ConfigKind.Connections   => """{ "id": "simN", "plugin": "Simulator" }""",
            ConfigKind.Locos         => """{ "id": "LN", "address": 3, "connection": "sim" }""",
            ConfigKind.Turnouts      => """{ "id": "tN", "connection": "sim", "address": 9 }""",
            ConfigKind.Lights        => """{ "id": "lN", "connection": "sim", "address": 20 }""",
            ConfigKind.Sensors       => """{ "id": "N-occ", "connection": "sim", "number": 30 }""",
            ConfigKind.Blocks        => """{ "id": "N", "sensors": [] }""",
            ConfigKind.SignalSystems => """{ "id": "sysN", "aspects": { "Stop": { "top": { "red": "on" } } } }""",
            ConfigKind.Signals       => """
                { "id": "N-end", "system": "test",
                  "heads": [ { "name": "top", "driver": "lamp-outputs", "connection": "sim", "lamps": { "red": 201, "yellow": 202, "green": 203 } },
                             { "name": "bottom", "driver": "lamp-outputs", "connection": "sim", "lamps": { "red": 204, "yellow": 205, "green": 206 } } ] }
                """,
            ConfigKind.Routes        => """{ "id": "rN", "turnouts": [ { "turnout": "t1", "position": "thrown" } ] }""",
            ConfigKind.Throttles     => """{ "id": "lookN", "name": "Look N", "cab": "diesel" }""",
            ConfigKind.Lines         => """{ "id": "lineN", "color": "#336699", "width": 5 }""",
            ConfigKind.Panels        => """{ "id": "panelN", "cols": 4, "rows": 4, "pieces": [ { "type": "straight", "col": 0, "row": 0 } ] }""",
            ConfigKind.Stock         => """{ "id": "carN", "type": "boxcar" }""",
            ConfigKind.Trains        => """{ "id": "trainN", "locos": [], "stock": [] }""",
            ConfigKind.Styles        => """{ "id": "styleN", "name": "Style", "accent": "#2952E3", "background": "#EDF1F7" }""",
            ConfigKind.Turntables    => """{ "id": "ttN", "connection": "sim", "bays": [ { "number": 1, "angle": 0, "address": 301, "state": "closed" } ] }""",
            _ => throw new AssertionException($"no note sample for {kind}: add one"),
        };
        var node = JsonNode.Parse(item)!.AsObject();
        node["note"] = Note(kind);
        return node;
    }

    public static string Id(ConfigKind kind) => (string)Item(kind)["id"]!;

    public static JsonElement Element(JsonObject node) => JsonDocument.Parse(node.ToJsonString()).RootElement.Clone();

    /// <summary>The single-file property of <paramref name="kind"/>: <c>connections</c>, <c>signalSystems</c>, ...</summary>
    public static string Property(ConfigKind kind) => JsonNamingPolicy.CamelCase.ConvertName(kind.ToString());
}

/// <summary>
/// Notes on items (kept through every load and save, never affecting the railway) and file header comments (everything
/// before a list file's or railway.json's opening brace, kept exactly and written back with the file).
/// </summary>
[TestFixture]
public class NotesAndHeadersTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(2);
    private static readonly DateTime Old = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private string _folder = "";

    private static string FixturePath => Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "abcd-layout.json");

    private static ConnectionPluginRegistry Plugins() {
        var r = new ConnectionPluginRegistry(Logger.None);
        r.Register(typeof(SimulatorFactory));
        return r;
    }

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    [SetUp]
    public void SetUp() {
        _folder = Directory.CreateTempSubdirectory("dcc-notes-headers-").FullName;
        var abcd = ConfigLoader.Load(FixturePath);
        foreach (var (name, content) in ConfigFolder.Serialise(abcd)) File.WriteAllText(PathOf(name), content);
        Directory.CreateDirectory(PathOf("rules"));
        foreach (var book in abcd.RuleBooks) File.Copy(Path.GetFullPath(book, abcd.BaseDirectory), PathOf($"rules/{Path.GetFileName(book)}"));
    }

    [TearDown]
    public void TearDown() {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    private string PathOf(string file) => Path.Combine(_folder, file);

    private Task<ConfigStore> Open() => ConfigStore.OpenAsync(_folder, Plugins(), Logger.None, new CountingTimeProvider()).WaitAsync(Wait);

    private static ConfigEdit AddTurnout(string id, int address) =>
        new ConfigEdit.Add(ConfigKind.Turnouts, Json($$"""{ "id": "{{id}}", "connection": "sim", "address": {{address}} }"""));

    private static void Applied(EditResult r) => Assert.That(r.Applied, Is.True, string.Join("; ", r.Errors));

    private void AssertNotes(string when, Func<ConfigKind, string>? id = null) {
        var loaded = ConfigFolder.Load(_folder);
        var files = ConfigFolder.Serialise(loaded); // from the loaded records: the note was read into them
        Assert.Multiple(() => {
            foreach (var kind in Enum.GetValues<ConfigKind>()) {
                var itemId = (id ?? NoteSamples.Id)(kind);
                // A panel is a file of its own; every other kind is an item in its list file.
                using var doc = JsonDocument.Parse(files[ConfigKinds.IsFolder(kind) ? ConfigKinds.PanelFile(itemId) : ConfigKinds.FileName(kind)]);
                var item = ConfigKinds.IsFolder(kind) ? doc.RootElement
                    : doc.RootElement.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("id").GetString() == itemId);
                Assert.That(item.TryGetProperty("note", out var note) ? note.GetString() : null, Is.EqualTo(NoteSamples.Note(kind)), $"{kind}, {when}");
            }
        });
    }

    // ---- notes ----------------------------------------------------------------------------------

    /// <summary>Every kind (looped, so a new kind can't be missed) takes a note through add, an unrelated edit, update, rename, save and restart.</summary>
    [Test]
    public async Task Note_RoundTrip_EveryKind() {
        await using var store = await Open();
        var kinds = Enum.GetValues<ConfigKind>();

        Applied(await store.EditAsync(kinds.Select(k => (ConfigEdit)new ConfigEdit.Add(k, NoteSamples.Element(NoteSamples.Item(k)))).ToList(),
            CancellationToken.None).WaitAsync(Wait));
        AssertNotes("added");
        Assert.That(File.ReadAllText(PathOf("lights.json")), Does.Contain("\"note\": \"note on Lights: keep me\""));
        Assert.That(File.ReadAllText(PathOf("locos.json")), Does.Not.Contain("\"note\": null"));

        Applied(await store.EditAsync([AddTurnout("t9", 19)], CancellationToken.None).WaitAsync(Wait));
        AssertNotes("after an edit to another item");

        Applied(await store.EditAsync(kinds.Select(k => (ConfigEdit)new ConfigEdit.Update(k, NoteSamples.Id(k), NoteSamples.Element(NoteSamples.Item(k)))).ToList(),
            CancellationToken.None).WaitAsync(Wait));
        AssertNotes("updated");

        Applied(await store.EditAsync(kinds.Select(k => (ConfigEdit)new ConfigEdit.Rename(k, NoteSamples.Id(k), NoteSamples.Id(k) + "2")).ToList(),
            CancellationToken.None).WaitAsync(Wait));
        AssertNotes("renamed", k => NoteSamples.Id(k) + "2");

        Applied(await store.SaveAllAsync(CancellationToken.None).WaitAsync(Wait));
        AssertNotes("saved", k => NoteSamples.Id(k) + "2");

        Applied(await store.RestartAsync(CancellationToken.None).WaitAsync(Wait));
        Applied(await store.SaveAllAsync(CancellationToken.None).WaitAsync(Wait));
        AssertNotes("restarted and saved", k => NoteSamples.Id(k) + "2");
    }

    /// <summary>A single file takes notes on every kind, and <c>config split</c> keeps them.</summary>
    [Test]
    public async Task Note_SingleFileAndSplit_EveryKind() {
        var single = JsonNode.Parse(File.ReadAllText(FixturePath))!.AsObject();
        foreach (var kind in Enum.GetValues<ConfigKind>()) {
            var list = single[NoteSamples.Property(kind)]?.AsArray();
            if (list is null) single[NoteSamples.Property(kind)] = list = [];
            list.Add(NoteSamples.Item(kind));
        }
        var file = Path.Combine(Path.GetDirectoryName(FixturePath)!, $"notes-{Guid.NewGuid():N}.json"); // beside the fixture: its rule book path is relative
        File.WriteAllText(file, single.ToJsonString());
        Directory.Delete(_folder, true);
        try {
            var console = new TestConsole { Profile = { Width = 300 } };
            var code = await CliApp.RunAsync(["config", "split", file, _folder], console).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.That(code, Is.EqualTo(0), console.Output);
            Assert.That(ConfigFolder.Serialise(ConfigLoader.Load(file)), Is.EqualTo(ConfigFolder.Serialise(ConfigLoader.Load(_folder))));
            AssertNotes("split");
        } finally {
            File.Delete(file);
        }
    }

    // ---- headers --------------------------------------------------------------------------------

    private const string TurnoutsHeader = "// Turnouts of the abcd layout.\r\n/* A { here, and } there: \"version\": 2 */\r\n\r\n// {\r\n";
    private const string RailwayHeader = "/*\n * The abcd layout.\n */\n";

    /// <summary>turnouts.json and railway.json get a header (railway.json also names simB, so renaming it writes the file).</summary>
    private void WriteHeaders(bool bom = false) {
        var encoding = new UTF8Encoding(bom);
        File.WriteAllText(PathOf("turnouts.json"), TurnoutsHeader + File.ReadAllText(PathOf("turnouts.json")), encoding);
        File.WriteAllText(PathOf("railway.json"), RailwayHeader + """{ "version": 1, "defaultThrottleConnection": "simB" }""" + "\n", encoding);
        foreach (var f in Directory.GetFiles(_folder, "*", SearchOption.AllDirectories)) File.SetLastWriteTimeUtc(f, Old);
    }

    private string[] Touched() => Directory.GetFiles(_folder, "*", SearchOption.AllDirectories)
        .Where(f => File.GetLastWriteTimeUtc(f) != Old).Select(f => Path.GetRelativePath(_folder, f).Replace('\\', '/')).Order(StringComparer.Ordinal).ToArray();

    private void AssertHeaders(string when) {
        Assert.Multiple(() => {
            Assert.That(File.ReadAllText(PathOf("turnouts.json")), Does.StartWith(TurnoutsHeader + "{"), when);
            Assert.That(File.ReadAllText(PathOf("railway.json")), Does.StartWith(RailwayHeader + "{"), when);
            Assert.That(() => ConfigFolder.Load(_folder), Throws.Nothing, when);
        });
    }

    [Test]
    public async Task Header_KeptThroughEditSaveAndRestart_ListFileAndRailwayJson() {
        WriteHeaders();
        await using var store = await Open();

        Applied(await store.EditAsync([AddTurnout("t2", 2)], CancellationToken.None).WaitAsync(Wait));
        Assert.That(Touched(), Is.EqualTo(new[] { "turnouts.json" }), "a header never causes a write");
        Applied(await store.EditAsync([new ConfigEdit.Rename(ConfigKind.Connections, "simB", "simC")], CancellationToken.None).WaitAsync(Wait));
        Assert.That(File.ReadAllText(PathOf("railway.json")), Does.Contain("simC"), "the rename wrote railway.json");
        AssertHeaders("after edits");
        Assert.That(File.ReadAllText(PathOf("sensors.json")), Does.StartWith("{"), "a file with no header gets none");

        Applied(await store.SaveAllAsync(CancellationToken.None).WaitAsync(Wait));
        AssertHeaders("after config save");

        Applied(await store.RestartAsync(CancellationToken.None).WaitAsync(Wait));
        Applied(await store.EditAsync([AddTurnout("t3", 3)], CancellationToken.None).WaitAsync(Wait));
        AssertHeaders("after restart and an edit");
        Assert.That(ConfigFolder.Load(_folder).Turnouts.Select(t => t.Id), Is.EqualTo(new[] { "t1", "t2", "t3" }));
    }

    /// <summary>
    /// Written with a BOM and CRLF: two edits in a row both apply (no false disk-check refusal), and the file keeps its BOM
    /// and the header byte for byte. The JSON after the header is written with LF.
    /// </summary>
    [Test]
    public async Task Header_BomAndCrlf_TwoEditsInARow() {
        WriteHeaders(bom: true);
        await using var store = await Open();

        Applied(await store.EditAsync([AddTurnout("t2", 2)], CancellationToken.None).WaitAsync(Wait));
        Applied(await store.EditAsync([AddTurnout("t3", 3)], CancellationToken.None).WaitAsync(Wait));

        byte[] bom = [0xEF, 0xBB, 0xBF];
        var start = bom.Concat(Encoding.UTF8.GetBytes(TurnoutsHeader + "{\n")).ToArray();
        Assert.That(File.ReadAllBytes(PathOf("turnouts.json")).Take(start.Length), Is.EqualTo(start), "the BOM and the header's CRLFs are kept");
        AssertHeaders("after two edits");

        Applied(await store.SaveAllAsync(CancellationToken.None).WaitAsync(Wait));
        Applied(await store.EditAsync([AddTurnout("t4", 4)], CancellationToken.None).WaitAsync(Wait));
        Assert.Multiple(() => {
            Assert.That(File.ReadAllBytes(PathOf("turnouts.json")).Take(start.Length), Is.EqualTo(start), "after config save and an edit");
            Assert.That(File.ReadAllBytes(PathOf("railway.json")).Take(3), Is.EqualTo(bom), "railway.json keeps its BOM through config save");
            Assert.That(File.ReadAllBytes(PathOf("sensors.json")).Take(1), Is.EqualTo(new[] { (byte)'{' }), "a file without one gets none");
        });
    }

    /// <summary>A file with a BOM and no comments keeps its BOM, and still has no header.</summary>
    [Test]
    public async Task Bom_WithoutHeader_Kept() {
        File.WriteAllText(PathOf("turnouts.json"), File.ReadAllText(PathOf("turnouts.json")), new UTF8Encoding(true));
        await using var store = await Open();

        Applied(await store.EditAsync([AddTurnout("t2", 2)], CancellationToken.None).WaitAsync(Wait));
        Applied(await store.EditAsync([AddTurnout("t3", 3)], CancellationToken.None).WaitAsync(Wait));

        Assert.That(File.ReadAllBytes(PathOf("turnouts.json")).Take(4), Is.EqualTo(new byte[] { 0xEF, 0xBB, 0xBF, (byte)'{' }));
    }

    [Test]
    public async Task Header_HandEditToHeaderAlone_Refused() {
        WriteHeaders();
        await using var store = await Open();
        var text = File.ReadAllText(PathOf("turnouts.json"));
        File.WriteAllText(PathOf("turnouts.json"), "// one more line\n" + text);

        var result = await store.EditAsync([AddTurnout("t2", 2)], CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(result.Applied, Is.False);
            Assert.That(result.Errors, Has.Some.StartWith("turnouts.json changed on disk"));
            Assert.That(File.ReadAllText(PathOf("turnouts.json")), Is.EqualTo("// one more line\n" + text));
        });
    }

    /// <summary>A refused or rolled-back edit leaves the header; a restart loads a new one.</summary>
    [Test]
    public async Task Header_RefusedEditKeepsIt_RestartLoadsANewOne() {
        WriteHeaders();
        await using var store = await Open();
        var refused = await store.EditAsync([AddTurnout("t2", 1)], CancellationToken.None).WaitAsync(Wait); // address in use
        Assert.That(refused.Applied, Is.False);
        Assert.That(store.Config.FileHeaders["turnouts.json"], Is.EqualTo(TurnoutsHeader));

        const string newHeader = "// a new header\n";
        File.WriteAllText(PathOf("turnouts.json"), newHeader + File.ReadAllText(PathOf("turnouts.json"))[TurnoutsHeader.Length..]);
        Applied(await store.RestartAsync(CancellationToken.None).WaitAsync(Wait));
        Applied(await store.EditAsync([AddTurnout("t2", 2)], CancellationToken.None).WaitAsync(Wait));

        Assert.That(File.ReadAllText(PathOf("turnouts.json")), Does.StartWith(newHeader + "{"));
    }

    /// <summary>A file the server creates gets no header.</summary>
    [Test]
    public async Task Header_CreatedFile_HasNone() {
        File.Delete(PathOf("lights.json"));
        await using var store = await Open();

        Applied(await store.EditAsync([new ConfigEdit.Add(ConfigKind.Lights, Json("""{ "id": "l1", "connection": "sim", "address": 20 }"""))],
            CancellationToken.None).WaitAsync(Wait));

        Assert.That(File.ReadAllText(PathOf("lights.json")), Does.StartWith("{"));
    }

    [TestCase("// x\n{ \"version\": 1 }", "// x\n")]
    [TestCase("/* { */ { \"version\": 1 }", "/* { */ ")]
    [TestCase("/* a // b\n } */\n// c /* d\n{ \"version\": 1 }", "/* a // b\n } */\n// c /* d\n")]
    [TestCase("{ \"version\": 1 } // after", "")]
    [TestCase("// unterminated /*\r\n{ \"version\": 1 }", "// unterminated /*\r\n")]
    [TestCase("/* never closed { \"version\": 1 }", "")]
    [TestCase("[ 1 ]", "")]
    public void Header_Read(string text, string header) => Assert.That(ConfigFolder.Header(text), Is.EqualTo(header));

    /// <summary><c>config split</c> gives the single file's header to railway.json.</summary>
    [Test]
    public async Task Header_Split_GoesToRailwayJson() {
        var file = Path.Combine(Path.GetDirectoryName(FixturePath)!, $"header-{Guid.NewGuid():N}.json");
        File.WriteAllText(file, RailwayHeader + File.ReadAllText(FixturePath));
        Directory.Delete(_folder, true);
        try {
            var console = new TestConsole { Profile = { Width = 300 } };
            var code = await CliApp.RunAsync(["config", "split", file, _folder], console).WaitAsync(TimeSpan.FromSeconds(5));

            Assert.That(code, Is.EqualTo(0), console.Output);
            Assert.That(File.ReadAllText(PathOf("railway.json")), Does.StartWith(RailwayHeader + "{"));
            Assert.That(File.ReadAllText(PathOf("turnouts.json")), Does.StartWith("{"));
        } finally {
            File.Delete(file);
        }
    }
}
