using System.Diagnostics;
using System.Text.Json;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Config;
using DCCRailway.Service.Test.Fakes;
using Serilog.Core;

namespace DCCRailway.Service.Test.Config;

/// <summary>
/// Phase 1 acceptance: live edits through a <see cref="ConfigStore"/> on a config folder (the abcd fixture written out as
/// one), seen end to end in the running service and on disk, and a crash at every step of a save.
/// </summary>
[TestFixture]
public class LiveConfigAcceptanceTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(2);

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
        _folder = Directory.CreateTempSubdirectory("dcc-live-config-").FullName;
        var abcd = ConfigLoader.Load(FixturePath);
        foreach (var (name, content) in ConfigFolder.Serialise(abcd)) File.WriteAllText(Path.Combine(_folder, name), content);
        Directory.CreateDirectory(Path.Combine(_folder, ConfigKinds.RulesFolder));
        foreach (var book in abcd.RuleBooks) {
            File.Copy(Path.GetFullPath(book, abcd.BaseDirectory), Path.Combine(_folder, ConfigKinds.RulesFolder, Path.GetFileName(book)));
        }
    }

    [TearDown]
    public void TearDown() {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    private Task<ConfigStore> Open(IFileSystemSteps? steps = null, string? path = null) =>
        (steps is null
            ? ConfigStore.OpenAsync(path ?? _folder, Plugins(), Logger.None, new CountingTimeProvider())
            : ConfigStore.OpenAsync(path ?? _folder, Plugins(), Logger.None, steps, new CountingTimeProvider())).WaitAsync(Wait);

    /// <summary>Every file of the folder (relative path → text): what a fresh process would read.</summary>
    private static Dictionary<string, string> Snapshot(string folder) =>
        Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(folder, f).Replace('\\', '/'), File.ReadAllText);

    private static async Task WaitUntil(Func<bool> condition, string because) {
        var sw = Stopwatch.StartNew();
        while (!condition()) {
            if (sw.Elapsed > Wait) Assert.Fail($"Timed out waiting: {because}");
            await Task.Delay(5);
        }
    }

    private static async Task SettleAsync(ConfigStore store) {
        await store.Service.SetSignalAsync("D-end", "Clear").WaitAsync(Wait);
        await store.Service.SetSignalAsync("E-end", "Clear").WaitAsync(Wait);
        await store.Service.WhenSignalsIdleAsync().WaitAsync(Wait);
    }

    private const string LiveBook = """
        book "live"
        stop "Stop"

        aspects
          Clear = top green
          Stop  = top red

        pattern watch(next)
          when next is occupied -> Stop
          otherwise             -> Clear
        """;

    /// <summary>One batch: a sensor, a block on it, a new rule book and a mast on the book reading the new block.</summary>
    private static ConfigEdit[] AddSignalWithRules() => [
        new ConfigEdit.Add(ConfigKind.Sensors, Json("""{ "id": "F-occ", "connection": "sim", "number": 6 }""")),
        new ConfigEdit.Add(ConfigKind.Blocks, Json("""{ "id": "F", "sensors": [ "F-occ" ] }""")),
        new ConfigEdit.SetRuleBook("live", LiveBook),
        new ConfigEdit.Add(ConfigKind.Signals, Json("""
            { "id": "F-end", "system": "live",
              "heads": [ { "name": "top", "driver": "lamp-outputs", "connection": "sim", "lamps": { "red": 161, "green": 162 } } ],
              "rules": { "pattern": "watch", "next": "F" } }
            """)),
    ];

    [Test]
    public async Task Live_AddSignalWithRules_WhileRunning_EvaluatesFromLiveBlocks() {
        await using var store = await Open();
        var service = store.Service;

        var result = await store.EditAsync(AddSignalWithRules(), CancellationToken.None).WaitAsync(Wait);
        await service.WhenSignalsIdleAsync().WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(result.Applied, Is.True, string.Join("; ", result.Errors));
            Assert.That(store.Service, Is.SameAs(service), "no restart");
            Assert.That(service.State.Block("F"), Is.False, "the edit read its new sensor: clear on the simulator");
            Assert.That(service.ExplainSignal("F-end").Aspect, Is.EqualTo("Clear"));
        });

        await service.SetSimBlockAsync("F", true).WaitAsync(Wait);
        await WaitUntil(() => service.State.Block("F") == true, "F occupied");
        await service.WhenSignalsIdleAsync().WaitAsync(Wait);
        Assert.That(service.ExplainSignal("F-end").Aspect, Is.EqualTo("Stop"), "follows the block");

        await service.SetSimBlockAsync("F", false).WaitAsync(Wait);
        await WaitUntil(() => service.State.Block("F") == false, "F clear");
        await service.WhenSignalsIdleAsync().WaitAsync(Wait);
        Assert.Multiple(() => {
            Assert.That(service.ExplainSignal("F-end").Aspect, Is.EqualTo("Clear"), "evaluated from the live block");
            Assert.That(service.State.Mast("F-end"), Is.EqualTo("Clear"));
            Assert.That(service.State.Light("sim", 162), Is.True, "the lamp is lit");
        });

        var saved = ConfigFolder.Load(_folder);
        Assert.Multiple(() => {
            Assert.That(saved.Signals.Select(s => s.Id), Has.Member("F-end"));
            Assert.That(File.Exists(Path.Combine(_folder, "rules", "live.rules")), Is.True, "the new book is saved under rules/");
            Assert.That(ConfigValidator.Check(saved, Plugins()).Errors, Is.Empty);
        });
    }

    [Test]
    public async Task Live_RenameBlock_ThenOccupyIt_SignalsFollow() {
        await using var store = await Open();
        await SettleAsync(store);
        var service = store.Service;
        Assert.That(service.ExplainSignal("A-end").Aspect, Is.EqualTo("Clear"), "before the edit");

        var result = await store.EditAsync([new ConfigEdit.Rename(ConfigKind.Blocks, "B", "B1")], CancellationToken.None).WaitAsync(Wait);
        await service.WhenSignalsIdleAsync().WaitAsync(Wait);

        Assert.That(result.Applied, Is.True, string.Join("; ", result.Errors));
        Assert.That(service.ExplainSignal("A-end").Aspect, Is.EqualTo("Clear"), "a rename changes no aspect");

        await service.SetSimBlockAsync("B1", true).WaitAsync(Wait);
        await WaitUntil(() => service.State.Block("B1") == true, "B1 occupied");
        await service.WhenSignalsIdleAsync().WaitAsync(Wait);

        var saved = ConfigFolder.Load(_folder);
        Assert.Multiple(() => {
            Assert.That(service.ExplainSignal("A-end").Aspect, Is.EqualTo("Stop"), "the mast reading B now reads B1");
            Assert.That(service.ExplainSignal("before-A").Aspect, Is.EqualTo("Approach"), "and the mast behind it follows");
            Assert.That(service.State.Block("B"), Is.Null, "no block B any more");
            Assert.That(saved.Blocks.Select(b => b.Id), Does.Contain("B1").And.Not.Contain("B"));
            Assert.That(saved.Signals.Single(s => s.Id == "A-end").Rules!["next"], Is.EqualTo("B1"), "the binding is rewritten on disk");
        });
    }

    /// <summary>Counts every file-system step of a save, and (when <c>failFrom</c> is set) throws on call <c>failFrom</c> and every call after it,
    /// as a process that died there would never run another.</summary>
    private sealed class CrashingSteps(int failFrom = int.MaxValue) : IFileSystemSteps {
        private readonly IFileSystemSteps _real = new DiskSteps();
        public List<string> Calls { get; } = [];
        public bool Armed { get; set; }

        private void Gate(string name) {
            if (!Armed) return;
            Calls.Add(name);
            if (Calls.Count >= failFrom) throw new IOException($"injected crash at step {Calls.Count} ({name})");
        }

        public void WriteTemp(string path, string content) { Gate(nameof(WriteTemp)); _real.WriteTemp(path, content); }
        public void WriteManifest(string path, string content) { Gate(nameof(WriteManifest)); _real.WriteManifest(path, content); }
        public void Rename(string from, string to) { Gate(nameof(Rename)); _real.Rename(from, to); }
        public void DeleteFile(string path) { Gate(nameof(DeleteFile)); _real.DeleteFile(path); }
        public void DeleteManifest(string path) { Gate(nameof(DeleteManifest)); _real.DeleteManifest(path); }
    }

    /// <summary>
    /// Review Focus 1. One edit touches three list files and adds a rule book (and removes nothing). A crash at each step of
    /// its save, in turn: a fresh load (as a restarted process would do) gives the whole old folder before the commit
    /// point (the manifest write) and the whole new one from it on, never a mix.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public async Task Live_CrashMidSave_RestartLoadsOneWholeVersion(bool headers) {
        const string header = "// kept through the save\r\n/* { */\r\n";
        if (headers) {
            foreach (var file in Directory.GetFiles(_folder, "*.json")) File.WriteAllText(file, header + File.ReadAllText(file));
        }
        var oldFiles = Snapshot(_folder);
        // The reference run: the same edit with no fault, counting its steps.
        var counting = new CrashingSteps();
        var reference = Directory.CreateTempSubdirectory("dcc-live-config-ref-").FullName;
        Dictionary<string, string> newFiles;
        try {
            CopyFolder(_folder, reference);
            await using var refStore = await Open(counting, reference);
            counting.Armed = true;
            var result = await refStore.EditAsync(AddSignalWithRules(), CancellationToken.None).WaitAsync(Wait);
            Assert.That(result.Applied, Is.True, string.Join("; ", result.Errors));
            newFiles = Snapshot(reference);
        } finally {
            Directory.Delete(reference, true);
        }
        var steps = counting.Calls;
        Assert.That(newFiles, Is.Not.EqualTo(oldFiles));
        if (headers) Assert.That(newFiles.Where(f => f.Key.EndsWith(".json")).Select(f => f.Value), Is.All.StartWith(header + "{"), "every file keeps its header");
        Assert.That(newFiles.Keys.Except(oldFiles.Keys), Does.Contain("rules/live.rules"), "the edit adds a rule book");
        Assert.That(steps.Count(s => s == nameof(IFileSystemSteps.WriteTemp)), Is.GreaterThanOrEqualTo(4), "at least two files plus a rule book");
        var commitPoint = steps.IndexOf(nameof(IFileSystemSteps.WriteManifest)) + 1; // 1-based call number of the manifest write
        Assert.That(commitPoint, Is.GreaterThan(0));

        for (var call = 1; call <= steps.Count; call++) {
            var label = $"crash at step {call} of {steps.Count} ({steps[call - 1]})";
            RestoreOld(oldFiles);

            var crashing = new CrashingSteps(call);
            await using (var store = await Open(crashing)) {
                crashing.Armed = true;
                try {
                    await store.EditAsync(AddSignalWithRules(), CancellationToken.None).WaitAsync(Wait);
                } catch (Exception) {
                    // The process is gone; only the folder matters.
                }
            }

            // A fresh process loads the folder.
            await using var reloaded = await Open();
            var onDisk = Snapshot(_folder);
            var expected = call <= commitPoint ? oldFiles : newFiles;
            Assert.Multiple(() => {
                Assert.That(onDisk, Is.EqualTo(expected), $"{label}: the folder is the whole {(call <= commitPoint ? "old" : "new")} version");
                Assert.That(ConfigFolder.Serialise(reloaded.Config), Is.EqualTo(ConfigFolder.Serialise(ConfigFolder.Load(_folder))), label);
                Assert.That(reloaded.Config.Signals.Any(s => s.Id == "F-end"), Is.EqualTo(call > commitPoint), label);
                Assert.That(reloaded.Config.RuleBooks.Any(b => b.EndsWith("live.rules")), Is.EqualTo(call > commitPoint), label);
            });
        }
    }

    /// <summary>The folder contents as they were (a crashed run may have left anything in the folder), written back to a clean one.</summary>
    private void RestoreOld(Dictionary<string, string> files) {
        Directory.Delete(_folder, true);
        _folder = Directory.CreateTempSubdirectory("dcc-live-config-").FullName;
        foreach (var (name, content) in files) {
            var path = Path.Combine(_folder, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }
    }

    private static void CopyFolder(string from, string to) {
        if (Path.GetFullPath(from) == Path.GetFullPath(to)) return;
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories)) {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, true);
        }
    }
}
