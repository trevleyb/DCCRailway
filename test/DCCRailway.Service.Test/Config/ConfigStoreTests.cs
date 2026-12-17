using System.Text.Json;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Config;
using DCCRailway.Service.Test.Fakes;
using Serilog.Core;

namespace DCCRailway.Service.Test.Config;

/// <summary>
/// <see cref="ConfigStore"/> on a config folder made from the abcd fixture (see <see cref="ApplyConfigTests"/>): checked
/// live edits saved all-or-nothing, rollback when the save fails, restart and save-all.
/// </summary>
[TestFixture]
public class ConfigStoreTests {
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

    /// <summary>The abcd fixture written out as a folder (as <c>dcc config split</c> does), every file dated <see cref="Old"/>.</summary>
    [SetUp]
    public void SetUp() {
        _folder = Directory.CreateTempSubdirectory("dcc-config-store-").FullName;
        var abcd = ConfigLoader.Load(FixturePath);
        foreach (var (name, content) in ConfigFolder.Serialise(abcd)) File.WriteAllText(Path.Combine(_folder, name), content);
        Directory.CreateDirectory(Path.Combine(_folder, ConfigKinds.RulesFolder));
        foreach (var book in abcd.RuleBooks) {
            var source = Path.GetFullPath(book, abcd.BaseDirectory);
            File.Copy(source, Path.Combine(_folder, ConfigKinds.RulesFolder, Path.GetFileName(source)));
        }
        foreach (var file in Files()) File.SetLastWriteTimeUtc(Path.Combine(_folder, file), Old);
    }

    [TearDown]
    public void TearDown() {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    private string[] Files() => Directory.GetFiles(_folder, "*", SearchOption.AllDirectories)
        .Select(f => Path.GetRelativePath(_folder, f).Replace('\\', '/')).Order(StringComparer.Ordinal).ToArray();

    private Dictionary<string, string> Snapshot() => Files().ToDictionary(f => f, f => File.ReadAllText(Path.Combine(_folder, f)));

    private string[] Touched() => Files().Where(f => File.GetLastWriteTimeUtc(Path.Combine(_folder, f)) != Old).ToArray();

    private Task<ConfigStore> Open(IFileSystemSteps? steps = null) =>
        (steps is null
            ? ConfigStore.OpenAsync(_folder, Plugins(), Logger.None, new CountingTimeProvider())
            : ConfigStore.OpenAsync(_folder, Plugins(), Logger.None, steps, new CountingTimeProvider())).WaitAsync(Wait);

    private static ConfigEdit AddTurnout(string id, int address) =>
        new ConfigEdit.Add(ConfigKind.Turnouts, Json($$"""{ "id": "{{id}}", "connection": "sim", "address": {{address}} }"""));

    private static ConfigEdit AddLoco(string id, int address) =>
        new ConfigEdit.Add(ConfigKind.Locos, Json($$"""{ "id": "{{id}}", "address": {{address}}, "connection": "sim" }"""));

    private const string ExtraBook = "book \"extra\"\nstop \"Stop\"\n\naspects\n  Stop = top red\n";

    /// <summary>Does the real work, but throws on every call of <paramref name="step"/> from call <paramref name="nth"/>.</summary>
    private sealed class FaultySteps(string step, int nth = 1) : IFileSystemSteps {
        private readonly IFileSystemSteps _real = new DiskSteps();
        private readonly Dictionary<string, int> _calls = [];
        public bool Armed { get; set; } = true;

        private void Gate(string name) {
            if (!Armed) return;
            var n = _calls[name] = _calls.GetValueOrDefault(name) + 1;
            if (name == step && n >= nth) throw new IOException($"injected failure in {name} #{n}");
        }

        public void WriteTemp(string path, string content) { Gate(nameof(WriteTemp)); _real.WriteTemp(path, content); }
        public void WriteManifest(string path, string content) { Gate(nameof(WriteManifest)); _real.WriteManifest(path, content); }
        public void Rename(string from, string to) { Gate(nameof(Rename)); _real.Rename(from, to); }
        public void DeleteFile(string path) { Gate(nameof(DeleteFile)); _real.DeleteFile(path); }
        public void DeleteManifest(string path) { Gate(nameof(DeleteManifest)); _real.DeleteManifest(path); }
    }

    /// <summary>Writes each temp file, then waits at <see cref="Entered"/> until <see cref="Go"/> is released: a save caught half way.</summary>
    private sealed class HeldSteps : IFileSystemSteps {
        private readonly IFileSystemSteps _real = new DiskSteps();
        public readonly ManualResetEventSlim Entered = new(), Go = new();
        public string? TempWritten;

        public void WriteTemp(string path, string content) {
            _real.WriteTemp(path, content);
            TempWritten = path;
            Entered.Set();
            Go.Wait(Wait);
        }

        public void WriteManifest(string path, string content) => _real.WriteManifest(path, content);
        public void Rename(string from, string to) => _real.Rename(from, to);
        public void DeleteFile(string path) => _real.DeleteFile(path);
        public void DeleteManifest(string path) => _real.DeleteManifest(path);
    }

    [Test]
    public async Task Checking_the_loaded_folder_during_a_save_leaves_the_save_alone() {
        var steps = new HeldSteps();
        await using var store = await Open(steps);
        var edit = Task.Run(() => store.EditAsync([AddTurnout("t2", 2)], CancellationToken.None));
        Assert.That(steps.Entered.Wait(Wait), Is.True, "the save has written its temp file");

        var errors = ConfigStore.CheckFolder(_folder, Plugins());
        Assert.That(File.Exists(steps.TempWritten), Is.True, "the check deleted the save's temp file");
        steps.Go.Set();
        var result = await edit.WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(errors, Is.Empty);
            Assert.That(result.Applied, Is.True, string.Join("; ", result.Errors));
            Assert.That(ConfigFolder.Load(_folder).Turnouts.Select(t => t.Id), Is.EqualTo(new[] { "t1", "t2" }), "saved");
        });
    }

    [Test]
    public async Task An_edit_made_from_the_config_is_made_from_it_as_it_is_once_the_store_is_held() {
        var steps = new HeldSteps();
        await using var store = await Open(steps);
        var t1 = store.Config.Turnouts.Single(t => t.Id == "t1");
        var first = Task.Run(() => store.EditAsync([Update(t1 with { Name = "Named meanwhile" })], CancellationToken.None));
        Assert.That(steps.Entered.Wait(Wait), Is.True);

        var second = store.EditAsync(c => [Update(c.Turnouts.Single(t => t.Id == "t1") with { Note = "mine" })], CancellationToken.None);
        steps.Go.Set();
        await first.WaitAsync(Wait);
        var result = await second.WaitAsync(Wait);

        Assert.That(result.Applied, Is.True, string.Join("; ", result.Errors));
        var now = store.Config.Turnouts.Single(t => t.Id == "t1");
        Assert.That((now.Name, now.Note), Is.EqualTo(("Named meanwhile", "mine")), "the change made meanwhile is kept");
    }

    [Test]
    public async Task An_edit_made_from_the_config_that_throws_a_config_edit_error_is_refused_with_it() {
        await using var store = await Open();

        var result = await store.EditAsync(_ => throw new ConfigEditException("no loco 'x'", EditFailure.NotFound), CancellationToken.None);

        Assert.That((result.Applied, result.Failure, result.Errors.Single()), Is.EqualTo((false, EditFailure.NotFound, "no loco 'x'")));
    }

    private static ConfigEdit Update(TurnoutConfig t) =>
        new ConfigEdit.Update(ConfigKind.Turnouts, t.Id, JsonSerializer.SerializeToElement(t, DCCRailway.Service.Api.ApiJson.Options));

    [Test]
    public async Task Exclusive_work_waits_for_a_save_in_progress() {
        var steps = new HeldSteps();
        await using var store = await Open(steps);
        var edit = Task.Run(() => store.EditAsync([AddTurnout("t2", 2)], CancellationToken.None));
        Assert.That(steps.Entered.Wait(Wait), Is.True);

        var ran = false;
        var work = store.ExclusiveAsync(() => ran = true, CancellationToken.None);
        await Task.Delay(200);
        Assert.That(ran, Is.False, "it ran while the save held the store");

        steps.Go.Set();
        await edit.WaitAsync(Wait);
        Assert.That(await work.WaitAsync(Wait), Is.True);
    }

    [Test]
    public async Task Edit_Valid_AppliedAndSaved_OnlyChangedFilesWritten() {
        await using var store = await Open();
        var service = store.Service;

        var result = await store.EditAsync([AddTurnout("t2", 2)], CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(result.Applied, Is.True, string.Join("; ", result.Errors));
            Assert.That(result.Errors, Is.Empty);
            Assert.That(store.Service, Is.SameAs(service), "an edit does not replace the service");
            Assert.That(service.Config.Turnouts.Select(t => t.Id), Is.EqualTo(new[] { "t1", "t2" }), "running");
            Assert.That(store.Config.Turnouts.Select(t => t.Id), Is.EqualTo(new[] { "t1", "t2" }));
            Assert.That(ConfigFolder.Load(_folder).Turnouts.Select(t => t.Id), Is.EqualTo(new[] { "t1", "t2" }), "saved");
            Assert.That(Touched(), Is.EqualTo(new[] { "turnouts.json" }), "only the changed file is written");
            Assert.That(service.State.TurnoutPosition("t2"), Is.EqualTo(DCCTurnoutState.Unknown), "an edit moves no hardware");
        });
    }

    [Test]
    public async Task Edit_CheckerError_NothingChanges() {
        await using var store = await Open();
        var before = store.Config;
        var running = store.Service.Config;
        var disk = Snapshot();

        var result = await store.EditAsync(
            [new ConfigEdit.Add(ConfigKind.Blocks, Json("""{ "id": "F", "sensors": [ "no-such-sensor" ] }"""))], CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(result.Applied, Is.False);
            Assert.That(result.Errors, Has.Some.Contains("no-such-sensor"));
            Assert.That(store.Config, Is.SameAs(before), "memory unchanged");
            Assert.That(store.Service.Config, Is.SameAs(running), "running config unchanged");
            Assert.That(Snapshot(), Is.EqualTo(disk), "disk unchanged");
            Assert.That(Touched(), Is.Empty);
        });
    }

    [Test]
    public async Task Edit_Malformed_RefusedWithReason() {
        await using var store = await Open();
        var before = store.Config;

        var result = await store.EditAsync([new ConfigEdit.Remove(ConfigKind.Turnouts, "nope")], CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(result.Applied, Is.False);
            Assert.That(result.Errors, Has.Count.EqualTo(1));
            Assert.That(store.Config, Is.SameAs(before));
            Assert.That(Touched(), Is.Empty);
        });
    }

    /// <summary>The save fails before its commit point: the running config is reconciled back, renames reversed.</summary>
    [Test]
    public async Task Edit_SaveFails_RolledBack() {
        await using var store = await Open(new FaultySteps(nameof(IFileSystemSteps.WriteManifest)));
        await store.Service.SetSimBlockAsync("B", true).WaitAsync(Wait);
        await WaitUntil(() => store.Service.State.Block("B") == true, "B occupied");
        var before = store.Config;
        var beforeJson = ConfigFolder.Serialise(before);
        var disk = Snapshot();

        var result = await store.EditAsync([new ConfigEdit.Rename(ConfigKind.Blocks, "B", "B2"), AddTurnout("t2", 2)], CancellationToken.None)
            .WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(result.Applied, Is.False);
            Assert.That(result.Errors, Has.Some.Contains("injected failure"));
            Assert.That(store.Config, Is.SameAs(before));
            Assert.That(ConfigFolder.Serialise(store.Service.Config), Is.EqualTo(beforeJson), "the running config equals the previous one");
            Assert.That(store.Service.State.Block("B"), Is.True, "the rename was reversed: block B keeps its state");
            Assert.That(store.Service.State.Block("B2"), Is.Null);
            Assert.That(Snapshot(), Is.EqualTo(disk), "disk unchanged");
        });
    }

    /// <summary>A header is kept by an edit that is rolled back, and written by the next one.</summary>
    [Test]
    public async Task Edit_SaveFails_RolledBack_HeaderKept() {
        const string header = "// the turnouts\n";
        File.WriteAllText(PathOf("turnouts.json"), header + File.ReadAllText(PathOf("turnouts.json")));
        var steps = new FaultySteps(nameof(IFileSystemSteps.WriteManifest));
        await using var store = await Open(steps);
        var disk = Snapshot();

        var failed = await store.EditAsync([AddTurnout("t2", 2)], CancellationToken.None).WaitAsync(Wait);
        var unchanged = Snapshot();
        steps.Armed = false;
        var next = await store.EditAsync([AddTurnout("t2", 2)], CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(failed.Applied, Is.False);
            Assert.That(unchanged, Is.EqualTo(disk));
            Assert.That(store.Config.FileHeaders["turnouts.json"], Is.EqualTo(header));
            Assert.That(next.Applied, Is.True, string.Join("; ", next.Errors));
            Assert.That(File.ReadAllText(PathOf("turnouts.json")), Does.StartWith(header + "{"));
        });
    }

    /// <summary>The save fails after its commit point: the new config is adopted (the next load completes it), with a warning.</summary>
    [Test]
    public async Task Edit_SaveCommittedButIncomplete_Adopted() {
        await using var store = await Open(new FaultySteps(nameof(IFileSystemSteps.Rename)));

        var result = await store.EditAsync([AddTurnout("t2", 2)], CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(result.Applied, Is.True);
            Assert.That(result.Warnings, Has.Some.Contains("committed"));
            Assert.That(store.Config.Turnouts.Select(t => t.Id), Is.EqualTo(new[] { "t1", "t2" }));
            Assert.That(store.Service.Config.Turnouts.Select(t => t.Id), Is.EqualTo(new[] { "t1", "t2" }), "not rolled back");
            Assert.That(ConfigFolder.Load(_folder).Turnouts.Select(t => t.Id), Is.EqualTo(new[] { "t1", "t2" }), "the next load completes it");
        });
    }

    /// <summary>Review Focus 5: two edits at once apply one after the other; the second needs the first's sensor.</summary>
    [Test]
    public async Task Edits_Concurrent_AppliedInOrder() {
        await using var store = await Open();
        var second = new ConfigEdit.Add(ConfigKind.Blocks, Json("""{ "id": "F", "sensors": [ "F-occ" ] }"""));
        Assert.That(ConfigValidator.Check(ConfigEdits.Apply(store.Config, [second]).Next, Plugins()).Errors, Is.Not.Empty,
            "alone, the second edit fails the check");

        var a = store.EditAsync([new ConfigEdit.Add(ConfigKind.Sensors, Json("""{ "id": "F-occ", "connection": "sim", "number": 6 }"""))],
            CancellationToken.None);
        var b = store.EditAsync([second], CancellationToken.None);
        var results = await Task.WhenAll(a, b).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(results[0].Applied, Is.True, string.Join("; ", results[0].Errors));
            Assert.That(results[1].Applied, Is.True, string.Join("; ", results[1].Errors));
            Assert.That(store.Service.Config.Blocks.Select(x => x.Id), Has.Member("F"));
            var saved = ConfigFolder.Load(_folder);
            Assert.That(saved.Sensors.Select(x => x.Id), Has.Member("F-occ"));
            Assert.That(saved.Blocks.Select(x => x.Id), Has.Member("F"));
        });
    }

    [Test]
    public async Task Edit_SingleFile_RefusedWithSplitHint() {
        await using var store = await ConfigStore.OpenAsync(FixturePath, Plugins(), Logger.None, new CountingTimeProvider()).WaitAsync(Wait);
        var before = store.Config;

        var edit = await store.EditAsync([AddTurnout("t2", 2)], CancellationToken.None).WaitAsync(Wait);
        var save = await store.SaveAllAsync(CancellationToken.None).WaitAsync(Wait);
        var restart = await store.RestartAsync(CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(store.ReadOnly, Is.True);
            Assert.That(edit.Applied, Is.False);
            Assert.That(edit.Errors, Is.EqualTo(new[] { "this config is a single file; run `dcc config split <file> <folder>` to edit it live" }));
            Assert.That(store.Config.Turnouts.Select(t => t.Id), Is.EqualTo(before.Turnouts.Select(t => t.Id)));
            Assert.That(save.Applied, Is.False, "a single file is not saved");
            Assert.That(restart.Applied, Is.True, "a single file may restart");
            Assert.That(store.ReadOnly, Is.True, "still read-only after restart");
        });
    }

    [Test]
    public async Task Restart_ValidDisk_NewServiceStarted_HoldsDropped_StartupSetRun() {
        await using var store = await Open();
        var old = store.Service;
        await old.SetSignalAsync("B-end", "Approach").WaitAsync(Wait);
        await old.SetTurnoutAsync("t1", DCCTurnoutState.Thrown).WaitAsync(Wait);
        Assert.That(old.ExplainSignal("B-end").Held, Is.True);
        Assert.That(old.State.TurnoutPosition("t1"), Is.EqualTo(DCCTurnoutState.Thrown));
        RailwayService? replaced = null;
        store.ServiceReplaced += (_, s) => replaced = s;
        // A hand edit on disk, which the restart picks up.
        var edited = ConfigFolder.Load(_folder);
        edited = edited with { Turnouts = [..edited.Turnouts, new TurnoutConfig("t9", "sim", 9, "thrown")] };
        File.WriteAllText(Path.Combine(_folder, "turnouts.json"), ConfigFolder.Serialise(edited)["turnouts.json"]);

        var result = await store.RestartAsync(CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(result.Applied, Is.True, string.Join("; ", result.Errors));
            Assert.That(store.Service, Is.Not.SameAs(old), "a new service");
            Assert.That(replaced, Is.SameAs(store.Service), "ServiceReplaced names it");
            Assert.That(store.Service.Config.Turnouts.Select(t => t.Id), Is.EqualTo(new[] { "t1", "t9" }), "reloaded from disk");
            Assert.That(store.Config.Turnouts.Select(t => t.Id), Is.EqualTo(new[] { "t1", "t9" }));
            Assert.That(store.Service.ExplainSignal("B-end").Held, Is.False, "holds dropped");
            Assert.That(store.Service.State.TurnoutPosition("t1"), Is.EqualTo(DCCTurnoutState.Closed), "start-up set run");
            Assert.That(store.Service.State.TurnoutPosition("t9"), Is.EqualTo(DCCTurnoutState.Thrown), "start-up set run");
            Assert.That(store.DiskDiverged, Is.False);
            Assert.That(() => old.ApplyConfigAsync(old.Config, [], IdentityMap.Unchanged(old.Config), CancellationToken.None), Throws.TypeOf<ObjectDisposedException>(),
                "the old service is stopped and disposed");
        });
    }

    /// <summary>Review Focus 4: a hand-edited folder that fails the check.</summary>
    [Test]
    public async Task Restart_InvalidDisk_Refused_EditsRefused_SaveAllRecovers() {
        await using var store = await Open();
        var service = store.Service;
        var running = store.Config;
        File.WriteAllText(Path.Combine(_folder, "blocks.json"), """{ "version": 1, "items": [ { "id": "A", "sensors": [ "no-such-sensor" ] } ] }""");
        File.WriteAllText(Path.Combine(_folder, "rules", "stray.rules"), "this is not a rule book");

        var restart = await store.RestartAsync(CancellationToken.None).WaitAsync(Wait);
        var edit = await store.EditAsync([AddTurnout("t2", 2)], CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(restart.Applied, Is.False);
            Assert.That(restart.Errors, Has.Some.Contains("no-such-sensor"));
            Assert.That(store.DiskDiverged, Is.True);
            Assert.That(store.Service, Is.SameAs(service), "the running layout is untouched");
            Assert.That(store.Config, Is.SameAs(running));
            Assert.That(edit.Applied, Is.False);
            Assert.That(edit.Errors, Is.EqualTo(new[] { "the files on disk fail the check; fix them and restart, or `config save` to write the running config" }));
        });

        var save = await store.SaveAllAsync(CancellationToken.None).WaitAsync(Wait);
        var onDisk = ConfigFolder.Load(_folder);
        var after = await store.EditAsync([AddTurnout("t2", 2)], CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(save.Applied, Is.True, string.Join("; ", save.Errors));
            Assert.That(ConfigFolder.Serialise(onDisk), Is.EqualTo(ConfigFolder.Serialise(running)), "the running config is on disk");
            Assert.That(onDisk.RuleBooks, Is.EqualTo(running.RuleBooks), "the stray book is gone");
            Assert.That(ConfigValidator.Check(onDisk, Plugins()).Errors, Is.Empty);
            Assert.That(after.Applied, Is.True, string.Join("; ", after.Errors));
        });
    }

    /// <summary>A hand edit the checker can't judge (a null list item) or can't read (bad JSON) refuses the restart.</summary>
    [TestCase("blocks.json", """{ "version": 1, "items": [ null ] }""")]
    [TestCase("turnouts.json", "{ not json")]
    public async Task Restart_UnreadableDisk_Refused_DiskDiverged(string file, string content) {
        await using var store = await Open();
        var service = store.Service;
        File.WriteAllText(Path.Combine(_folder, file), content);

        var restart = await store.RestartAsync(CancellationToken.None).WaitAsync(Wait);
        var edit = await store.EditAsync([AddTurnout("t2", 2)], CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(restart.Applied, Is.False);
            Assert.That(restart.Errors, Has.Some.Contains(file));
            Assert.That(store.DiskDiverged, Is.True);
            Assert.That(store.Service, Is.SameAs(service));
            Assert.That(edit.Errors, Is.EqualTo(new[] { ConfigStore.DiskDivergedRefusal }));
            Assert.That(File.ReadAllText(Path.Combine(_folder, file)), Is.EqualTo(content), "nothing written over it");
        });
    }

    private const string RestartRequiredRefusal =
        "the running layout may not match the config after a failed apply; run `restart` to recover";

    /// <summary>An apply that throws may have half changed the layout: edits and saves wait for a restart.</summary>
    [Test]
    public async Task Edit_ApplyThrows_RestartRequired_RestartClears() {
        await using var store = await Open();
        var real = store.ApplyConfig;
        store.ApplyConfig = (_, _, _, _) => throw new InvalidOperationException("injected apply failure");
        var disk = Snapshot();

        var failed = await store.EditAsync([AddTurnout("t2", 2)], CancellationToken.None).WaitAsync(Wait);
        store.ApplyConfig = real;
        var edit = await store.EditAsync([AddTurnout("t3", 3)], CancellationToken.None).WaitAsync(Wait);
        var save = await store.SaveAllAsync(CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(failed.Applied, Is.False);
            Assert.That(failed.Errors, Has.Some.Contains("injected apply failure"));
            Assert.That(store.RestartRequired, Is.True);
            Assert.That(edit.Applied, Is.False);
            Assert.That(edit.Errors, Is.EqualTo(new[] { RestartRequiredRefusal }));
            Assert.That(save.Applied, Is.False);
            Assert.That(save.Errors, Is.EqualTo(new[] { RestartRequiredRefusal }));
            Assert.That(Snapshot(), Is.EqualTo(disk), "nothing saved");
        });

        var restart = await store.RestartAsync(CancellationToken.None).WaitAsync(Wait);
        var after = await store.EditAsync([AddTurnout("t3", 3)], CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(restart.Applied, Is.True, string.Join("; ", restart.Errors));
            Assert.That(store.RestartRequired, Is.False);
            Assert.That(after.Applied, Is.True, string.Join("; ", after.Errors));
        });
    }

    /// <summary>The save fails and so does the rollback: the service may be running the new config, so restart is required.</summary>
    [Test]
    public async Task Edit_RollbackThrows_RestartRequired() {
        await using var store = await Open(new FaultySteps(nameof(IFileSystemSteps.WriteManifest)));
        var real = store.ApplyConfig;
        var calls = 0;
        store.ApplyConfig = (s, c, r, i) => ++calls == 1 ? real(s, c, r, i) : throw new InvalidOperationException("injected rollback failure");

        var result = await store.EditAsync([AddTurnout("t2", 2)], CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(result.Applied, Is.False);
            Assert.That(result.Errors, Has.Some.Contains("injected failure"));
            Assert.That(result.Errors, Has.Some.Contains("injected rollback failure"));
            Assert.That(store.RestartRequired, Is.True);
        });
    }

    [Test]
    public async Task Edit_RuleBook_SavedUnderRules() {
        await using var store = await Open();
        const string extra = "book \"extra\"\nstop \"Stop\"\n\naspects\n  Stop = top red\n";

        var added = await store.EditAsync([new ConfigEdit.SetRuleBook("extra", extra)], CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(added.Applied, Is.True, string.Join("; ", added.Errors));
            Assert.That(File.ReadAllText(Path.Combine(_folder, "rules", "extra.rules")), Is.EqualTo(extra));
            Assert.That(Touched(), Is.EqualTo(new[] { "rules/extra.rules" }));
            Assert.That(store.Config.RuleBookTexts["rules/extra.rules"], Is.EqualTo(extra), "the running text is kept");
            Assert.That(store.Config.RuleBooks, Has.Member("rules/extra.rules"));
            Assert.That(DCCRailway.Service.Rules.RuleLibrary.Load(store.Config).Library.TryGetBook("extra", out _), Is.True, "the snapshot still loads the book");
            Assert.That(ConfigFolder.Load(_folder).RuleBooks, Is.EquivalentTo(store.Config.RuleBooks));
        });

        var removed = await store.EditAsync([new ConfigEdit.SetRuleBook("extra", null)], CancellationToken.None).WaitAsync(Wait);
        // Added and removed in one batch: a delete of a file that never existed.
        var both = await store.EditAsync([new ConfigEdit.SetRuleBook("other", extra.Replace("extra", "other")), new ConfigEdit.SetRuleBook("other", null)],
            CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(removed.Applied, Is.True, string.Join("; ", removed.Errors));
            Assert.That(File.Exists(Path.Combine(_folder, "rules", "extra.rules")), Is.False);
            Assert.That(both.Applied, Is.True, string.Join("; ", both.Errors));
            Assert.That(File.Exists(Path.Combine(_folder, "rules", "other.rules")), Is.False);
            Assert.That(ConfigFolder.Load(_folder).RuleBooks, Is.EquivalentTo(store.Config.RuleBooks));
        });
    }

    /// <summary>A rule book edited by hand takes effect at a restart, never through an unrelated edit, and saving writes
    /// the book that is running.</summary>
    [Test]
    public async Task Edit_RuleBookEditedByHand_RunningBookStays_UntilRestart() {
        await using var store = await Open();
        var book = Path.Combine(_folder, "rules", "test.rules");
        var original = File.ReadAllText(book);
        var line = store.Service.ExplainSignal("A-end").Reason!.Line;
        ConfigEdit loco = new ConfigEdit.Add(ConfigKind.Locos, Json("""{ "id": "L9", "address": 9, "connection": "sim" }"""));

        File.WriteAllText(book, "# a hand edit\n# in progress\n" + original);
        var added = await store.EditAsync([loco], CancellationToken.None).WaitAsync(Wait);
        var afterEdit = store.Service.ExplainSignal("A-end").Reason!.Line;
        File.WriteAllText(book, "half-finished");
        var removed = await store.EditAsync([new ConfigEdit.Remove(ConfigKind.Locos, "L9")], CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(added.Applied, Is.True, string.Join("; ", added.Errors));
            Assert.That(afterEdit, Is.EqualTo(line), "the running book is unchanged");
            Assert.That(removed.Applied, Is.True, string.Join("; ", removed.Errors));
            Assert.That(File.ReadAllText(book), Is.EqualTo("half-finished"), "an unrelated edit leaves the file alone");
        });

        var save = await store.SaveAllAsync(CancellationToken.None).WaitAsync(Wait);
        Assert.That(save.Applied, Is.True, string.Join("; ", save.Errors));
        Assert.That(File.ReadAllText(book), Is.EqualTo(original), "the running book is written");

        File.WriteAllText(book, "# a hand edit\n# finished\n" + original);
        var restart = await store.RestartAsync(CancellationToken.None).WaitAsync(Wait);
        Assert.That(restart.Applied, Is.True, string.Join("; ", restart.Errors));
        await store.Service.WhenSignalsIdleAsync().WaitAsync(Wait);
        Assert.That(store.Service.ExplainSignal("A-end").Reason!.Line, Is.EqualTo(line + 2), "a restart loads it");
    }

    /// <summary><see cref="ConfigChanged"/> names <c>rules</c> only for the edit that changed a book.</summary>
    [Test]
    public async Task Edit_AfterRuleBookSaved_ConfigChangedDoesNotNameRules() {
        await using var store = await Open();
        var changed = new List<ConfigChanged>();
        store.Service.EventRaised += (_, e) => {
            if (e is ConfigChanged c) lock (changed) changed.Add(c);
        };

        await store.EditAsync([new ConfigEdit.SetRuleBook("extra", "book \"extra\"\nstop \"Stop\"\n\naspects\n  Stop = top red\n")], CancellationToken.None)
            .WaitAsync(Wait);
        await store.EditAsync([AddTurnout("t2", 2)], CancellationToken.None).WaitAsync(Wait);

        lock (changed) {
            Assert.That(changed.Select(c => string.Join(",", c.Kinds)), Is.EqualTo(new[] { "rules", "turnouts" }));
        }
    }

    /// <summary>A restart that throws once the check has passed is refused, leaves nothing half started, and can be retried.</summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task Restart_Throws_Refused_RestartRequired_RetryRecovers(bool stopping) {
        await using var store = await Open();
        var old = store.Service;
        var (stop, start) = (store.StopService, store.StartService);
        RailwayService? next = null;
        if (stopping) store.StopService = _ => throw new InvalidOperationException("injected stop failure");
        else store.StartService = async s => {
            next = s;
            await start(s);
            throw new InvalidOperationException("injected start failure");
        };

        var failed = await store.RestartAsync(CancellationToken.None).WaitAsync(Wait);
        var edit = await store.EditAsync([AddTurnout("t2", 2)], CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(failed.Applied, Is.False);
            Assert.That(failed.Errors, Has.Some.Contains("injected"));
            Assert.That(failed.Errors, Has.Member(RestartRequiredRefusal));
            Assert.That(store.RestartRequired, Is.True);
            Assert.That(edit.Errors, Is.EqualTo(new[] { RestartRequiredRefusal }));
            Assert.That(old.Connections.Values.Select(c => c.State), Is.All.EqualTo(ConnectionState.Disconnected), "the old service holds no port");
            if (next != null)
                Assert.That(next.Connections.Values.Select(c => c.State), Is.All.EqualTo(ConnectionState.Disconnected), "nor does the new one");
        });

        (store.StopService, store.StartService) = (stop, start);
        var retry = await store.RestartAsync(CancellationToken.None).WaitAsync(Wait);

        Assert.That(retry.Applied, Is.True, string.Join("; ", retry.Errors));
        Assert.That(store.RestartRequired, Is.False);
        Assert.That(store.Service.Connections["sim"].State, Is.EqualTo(ConnectionState.Connected));
    }

    [Test]
    public async Task ResetTurnouts_RunsTheStartupSet() {
        await using var store = await Open();
        await store.Service.SetTurnoutAsync("t1", DCCTurnoutState.Thrown).WaitAsync(Wait);

        await store.ResetTurnoutsAsync(null, CancellationToken.None).WaitAsync(Wait);

        Assert.That(store.Service.State.TurnoutPosition("t1"), Is.EqualTo(DCCTurnoutState.Closed));
    }

    private string PathOf(string file) => Path.Combine(_folder, file);

    private static string ChangedOnDisk(string file) =>
        $"{file} changed on disk since it was loaded; `restart` to load it, or `config save` to overwrite it with the running config";

    /// <summary>The turnouts file as a person might change it: t1 gets another address. The check still passes.</summary>
    private string HandEditTurnouts(RailwayConfig? from = null) {
        var config = from ?? ConfigFolder.Load(_folder); // loading finishes a pending save: pass the config to avoid it
        var text = ConfigFolder.Serialise(config with { Turnouts = [.. config.Turnouts.Select(t => t with { Address = 77 })] })["turnouts.json"];
        File.WriteAllText(PathOf("turnouts.json"), text);
        return text;
    }

    [Test]
    public async Task Edit_FileChangedByHand_Refused_NothingChanges() {
        await using var store = await Open();
        var (before, running) = (store.Config, store.Service.Config);
        HandEditTurnouts();
        var disk = Snapshot();
        var applied = 0;
        store.ApplyConfig = (_, _, _, _) => { applied++; return Task.CompletedTask; };

        // The batch also writes locos.json, which was not changed by hand: it must not be written either.
        var result = await store.EditAsync([AddTurnout("t2", 2), AddLoco("L9", 9)], CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(result.Applied, Is.False);
            Assert.That(result.Errors, Is.EqualTo(new[] { ChangedOnDisk("turnouts.json") }));
            Assert.That(applied, Is.Zero, "refused before the service is touched");
            Assert.That(store.Config, Is.SameAs(before), "memory unchanged");
            Assert.That(store.Service.Config, Is.SameAs(running), "running config unchanged");
            Assert.That(Snapshot(), Is.EqualTo(disk), "the hand edit and the other files are untouched");
            Assert.That(store.DiskDiverged, Is.False);
            Assert.That(store.RestartRequired, Is.False);
        });
    }

    [Test]
    public async Task Edit_OtherFileChangedByHand_Applies() {
        await using var store = await Open();
        var byHand = HandEditTurnouts();

        var result = await store.EditAsync([AddLoco("L9", 9)], CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(result.Applied, Is.True, string.Join("; ", result.Errors));
            Assert.That(File.ReadAllText(PathOf("turnouts.json")), Is.EqualTo(byHand), "the hand edit is untouched");
        });
    }

    [Test]
    public async Task Edit_FileChangedByHand_RestartLoadsIt_ThenEditApplies() {
        await using var store = await Open();
        HandEditTurnouts();
        var refused = await store.EditAsync([AddTurnout("t2", 2)], CancellationToken.None).WaitAsync(Wait);

        var restart = await store.RestartAsync(CancellationToken.None).WaitAsync(Wait);
        var edit = await store.EditAsync([AddTurnout("t2", 2)], CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(refused.Applied, Is.False);
            Assert.That(restart.Applied, Is.True, string.Join("; ", restart.Errors));
            Assert.That(edit.Applied, Is.True, string.Join("; ", edit.Errors));
            Assert.That(ConfigFolder.Load(_folder).Turnouts.Select(t => (t.Id, t.Address)), Is.EqualTo(new[] { ("t1", 77), ("t2", 2) }));
        });
    }

    [Test]
    public async Task Edit_FileChangedByHand_SaveAllOverwrites_ThenEditApplies() {
        await using var store = await Open();
        var address = store.Config.Turnouts[0].Address;
        HandEditTurnouts();
        var refused = await store.EditAsync([AddTurnout("t2", 2)], CancellationToken.None).WaitAsync(Wait);

        var save = await store.SaveAllAsync(CancellationToken.None).WaitAsync(Wait);
        var edit = await store.EditAsync([AddTurnout("t2", 2)], CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(refused.Applied, Is.False);
            Assert.That(save.Applied, Is.True, string.Join("; ", save.Errors));
            Assert.That(edit.Applied, Is.True, string.Join("; ", edit.Errors));
            Assert.That(ConfigFolder.Load(_folder).Turnouts.Select(t => (t.Id, t.Address)), Is.EqualTo(new[] { ("t1", address), ("t2", 2) }));
        });
    }

    [Test]
    public async Task Edit_RuleBookChangedByHand_SetRuleBook_Refused() {
        await using var store = await Open();
        var original = File.ReadAllText(PathOf("rules/test.rules"));
        var name = store.Config.RuleBookFiles.Single(f => f.Value == "rules/test.rules").Key;
        var before = store.Config;
        File.WriteAllText(PathOf("rules/test.rules"), "# by hand\n" + original);
        var disk = Snapshot();

        var result = await store.EditAsync([new ConfigEdit.SetRuleBook(name, "# live\n" + original)], CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(result.Applied, Is.False);
            Assert.That(result.Errors, Is.EqualTo(new[] { ChangedOnDisk("rules/test.rules") }));
            Assert.That(store.Config, Is.SameAs(before));
            Assert.That(Snapshot(), Is.EqualTo(disk));
        });
    }

    [Test]
    public async Task Edit_FileDeletedOrCreatedByHand_Refused() {
        var locos = File.ReadAllText(PathOf("locos.json"));
        File.Delete(PathOf("locos.json"));
        await using var store = await Open();
        File.WriteAllText(PathOf("locos.json"), locos);
        File.Delete(PathOf("turnouts.json"));
        File.WriteAllText(PathOf("rules/extra.rules"), ExtraBook);
        var disk = Snapshot();

        var result = await store.EditAsync([AddLoco("L9", 9), AddTurnout("t2", 2), new ConfigEdit.SetRuleBook("extra", ExtraBook)],
            CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(result.Applied, Is.False);
            Assert.That(result.Errors, Is.EqualTo(new[] { ChangedOnDisk("locos.json"), ChangedOnDisk("turnouts.json"), ChangedOnDisk("rules/extra.rules") }));
            Assert.That(Snapshot(), Is.EqualTo(disk));
        });
    }

    /// <summary>A file written by hand (BOM, CRLF, comments, trailing commas) differs from what we would write, but hasn't changed.</summary>
    [Test]
    public async Task Edit_HandFormattedFolder_TwoEditsInARow_BothApply() {
        File.WriteAllText(PathOf("turnouts.json"),
            "// my turnouts\r\n{ \"version\": 1,\r\n  \"items\": [\r\n    { \"id\": \"t1\", \"connection\": \"sim\", \"address\": 1 },\r\n  ],\r\n}",
            new System.Text.UTF8Encoding(true));
        var book = File.ReadAllText(PathOf("rules/test.rules")).ReplaceLineEndings("\r\n");
        File.WriteAllText(PathOf("rules/test.rules"), book, new System.Text.UTF8Encoding(true));
        await using var store = await Open();
        var name = store.Config.RuleBookFiles.Single(f => f.Value == "rules/test.rules").Key;

        // The second text starts with a BOM character, which reading the file back drops.
        var first = await store.EditAsync([AddTurnout("t2", 2), new ConfigEdit.SetRuleBook(name, "\uFEFF" + book)], CancellationToken.None).WaitAsync(Wait);
        var second = await store.EditAsync([AddTurnout("t3", 3), new ConfigEdit.SetRuleBook(name, book)], CancellationToken.None).WaitAsync(Wait);

        Assert.That(first.Applied, Is.True, string.Join("; ", first.Errors));
        Assert.That(second.Applied, Is.True, string.Join("; ", second.Errors));
    }

    /// <summary>The save is committed but the files are still the old ones: the next edit finishes it, then compares.</summary>
    [TestCase(nameof(IFileSystemSteps.Rename))]
    [TestCase(nameof(IFileSystemSteps.DeleteManifest))]
    public async Task Edit_AfterCommitIncomplete_NextEditApplies(string step) {
        var steps = new FaultySteps(step);
        await using var store = await Open(steps);
        var incomplete = await store.EditAsync([AddTurnout("t2", 2)], CancellationToken.None).WaitAsync(Wait);
        Assert.That(incomplete.Applied, Is.True, string.Join("; ", incomplete.Errors));
        Assert.That(incomplete.Warnings, Is.Not.Empty, "left incomplete");

        var blocked = await store.EditAsync([AddTurnout("t3", 3)], CancellationToken.None).WaitAsync(Wait);
        steps.Armed = false;
        var next = await store.EditAsync([AddTurnout("t3", 3)], CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(blocked.Applied, Is.False);
            Assert.That(blocked.Errors, Has.Count.EqualTo(1).And.Some.StartsWith("save failed: "), "still can't be finished");
            Assert.That(next.Applied, Is.True, string.Join("; ", next.Errors));
            Assert.That(ConfigFolder.Load(_folder).Turnouts.Select(t => t.Id), Is.EqualTo(new[] { "t1", "t2", "t3" }));
        });
    }

    [Test]
    public async Task Edit_AfterRollback_FileChangedByHand_StillRefused_OthersApply() {
        var steps = new FaultySteps(nameof(IFileSystemSteps.WriteManifest));
        await using var store = await Open(steps);
        var failed = await store.EditAsync([AddTurnout("t2", 2), AddLoco("L9", 9)], CancellationToken.None).WaitAsync(Wait);
        steps.Armed = false;

        var loco = await store.EditAsync([AddLoco("L9", 9)], CancellationToken.None).WaitAsync(Wait);
        HandEditTurnouts();
        var turnout = await store.EditAsync([AddTurnout("t2", 2)], CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(failed.Applied, Is.False);
            Assert.That(loco.Applied, Is.True, string.Join("; ", loco.Errors));
            Assert.That(turnout.Errors, Is.EqualTo(new[] { ChangedOnDisk("turnouts.json") }));
        });
    }

    [Test]
    public async Task Edit_FileUnreadable_RefusedWithOneLine() {
        await using var store = await Open();
        var before = store.Config;
        File.Delete(PathOf("turnouts.json"));
        Directory.CreateDirectory(PathOf("turnouts.json")); // reading a folder as a file fails on every platform

        var result = await store.EditAsync([AddTurnout("t2", 2)], CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(result.Applied, Is.False);
            Assert.That(result.Errors, Has.Count.EqualTo(1));
            Assert.That(result.Errors[0], Does.StartWith("cannot read turnouts.json: ").And.Not.Contain("\n"));
            Assert.That(store.Config, Is.SameAs(before));
            Assert.That(store.RestartRequired, Is.False);
        });
    }

    /// <summary>The rule books on disk, by name as listed.</summary>
    private string[] Books() => Directory.GetFiles(PathOf("rules"), "*.rules").Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal).ToArray();

    /// <summary>
    /// Where file names ignore case, the new book's file is the old one: our own file, not one made by hand. Where they
    /// don't, the old file is deleted. Either way one file holds the book, and it still edits and loads.
    /// </summary>
    [Test]
    public async Task Edit_RuleBookReplacedByNameInAnotherCase_Applies() {
        await using var store = await Open();
        var added = await store.EditAsync([new ConfigEdit.SetRuleBook("extra", ExtraBook)], CancellationToken.None).WaitAsync(Wait);
        var upper = ExtraBook.Replace("\"extra\"", "\"Extra\"");

        var replaced = await store.EditAsync([new ConfigEdit.SetRuleBook("extra", null), new ConfigEdit.SetRuleBook("Extra", upper)],
            CancellationToken.None).WaitAsync(Wait);
        var books = Books();
        var next = await store.EditAsync([new ConfigEdit.SetRuleBook("Extra", "# again\n" + upper)], CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(added.Applied, Is.True, string.Join("; ", added.Errors));
            Assert.That(replaced.Applied, Is.True, string.Join("; ", replaced.Errors));
            Assert.That(books.Count(b => b.Equals("extra.rules", StringComparison.OrdinalIgnoreCase)), Is.EqualTo(1), string.Join(", ", books));
            Assert.That(next.Applied, Is.True, string.Join("; ", next.Errors));
            Assert.That(ConfigFolder.Load(_folder).RuleBookFiles.ContainsKey("Extra"), Is.True, "a reload has the book");
            Assert.That(File.ReadAllText(PathOf("rules/Extra.rules")), Is.EqualTo("# again\n" + upper));
        });
    }

    /// <summary>Saving writes the running book over a file renamed by hand in case only, and never deletes the book.</summary>
    [Test]
    public async Task SaveAll_RuleBookRenamedByHandInCaseOnly_BookKept() {
        await using var store = await Open();
        var name = store.Config.RuleBookFiles.Single(f => f.Value == "rules/test.rules").Key;
        var text = store.Config.RuleBookTexts["rules/test.rules"];
        File.Move(PathOf("rules/test.rules"), PathOf("rules/tmp.rules"));
        File.Move(PathOf("rules/tmp.rules"), PathOf("rules/Test.rules"));

        var save = await store.SaveAllAsync(CancellationToken.None).WaitAsync(Wait);
        var books = Books();
        var edit = await store.EditAsync([new ConfigEdit.SetRuleBook(name, "# again\n" + text)], CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(save.Applied, Is.True, string.Join("; ", save.Errors));
            Assert.That(books.Count(b => b.Equals("test.rules", StringComparison.OrdinalIgnoreCase)), Is.EqualTo(1), string.Join(", ", books));
            Assert.That(edit.Applied, Is.True, string.Join("; ", edit.Errors));
            Assert.That(ConfigFolder.Load(_folder).RuleBookFiles.ContainsKey(name), Is.True, "a reload has the book");
            Assert.That(File.ReadAllText(PathOf("rules/test.rules")), Is.EqualTo("# again\n" + text));
        });
    }

    /// <summary>A book replaced by one named in another case, then saved: the book's file is kept.</summary>
    [Test]
    public async Task SaveAll_AfterBookReplacedByNameInAnotherCase_BookKept() {
        await using var store = await Open();
        await store.EditAsync([new ConfigEdit.SetRuleBook("extra", ExtraBook)], CancellationToken.None).WaitAsync(Wait);
        var upper = ExtraBook.Replace("\"extra\"", "\"Extra\"");
        var replaced = await store.EditAsync([new ConfigEdit.SetRuleBook("extra", null), new ConfigEdit.SetRuleBook("Extra", upper)],
            CancellationToken.None).WaitAsync(Wait);
        // Which name the file has now depends on the disk. Give it the old book's spelling, as a disk that keeps the first
        // name of a file would: where names ignore case, saving rules/Extra.rules then lands on rules/extra.rules.
        var onDisk = Books().Single(b => b.Equals("extra.rules", StringComparison.OrdinalIgnoreCase));
        File.Move(PathOf($"rules/{onDisk}"), PathOf("rules/tmp.rules"));
        File.Move(PathOf("rules/tmp.rules"), PathOf("rules/extra.rules"));
        if (!File.Exists(PathOf("rules/Extra.rules"))) Assert.Ignore("file names keep case apart here: the hand rename removed the running book's file");

        var save = await store.SaveAllAsync(CancellationToken.None).WaitAsync(Wait);
        var books = Books();
        var edit = await store.EditAsync([new ConfigEdit.SetRuleBook("Extra", "# again\n" + upper)], CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(replaced.Applied, Is.True, string.Join("; ", replaced.Errors));
            Assert.That(save.Applied, Is.True, string.Join("; ", save.Errors));
            Assert.That(books.Count(b => b.Equals("extra.rules", StringComparison.OrdinalIgnoreCase)), Is.EqualTo(1), string.Join(", ", books));
            Assert.That(edit.Applied, Is.True, string.Join("; ", edit.Errors));
            Assert.That(ConfigFolder.Load(_folder).RuleBookFiles.ContainsKey("Extra"), Is.True, "a reload has the book");
        });
    }

    /// <summary>
    /// A book replaced by one named in another case: the edit writes the new name and deletes the old one. Decided from the
    /// configs alone; whether the delete is then dropped as the same file is the writer's business (and the disk's).
    /// </summary>
    [Test]
    public void EditFiles_BookReplacedByNameInAnotherCase_DeletesTheOldFile() {
        var config = ConfigLoader.Load(_folder);
        var added = ConfigEdits.Apply(config, [new ConfigEdit.SetRuleBook("extra", ExtraBook)]).Next;
        var outcome = ConfigEdits.Apply(added,
            [new ConfigEdit.SetRuleBook("extra", null), new ConfigEdit.SetRuleBook("Extra", ExtraBook.Replace("\"extra\"", "\"Extra\""))]);

        var (writes, deletes) = ConfigStore.EditFiles(added, outcome);

        Assert.That(writes.Keys, Is.EqualTo(new[] { "rules/Extra.rules" }));
        Assert.That(deletes, Is.EqualTo(new[] { "rules/extra.rules" }));
    }

    /// <summary>
    /// Saving writes the running book over a file renamed by hand to another Unicode normalisation of its name (NFC to
    /// NFD), and never deletes the book. Where the disk keeps the two names apart, the old one is simply deleted.
    /// </summary>
    [Test]
    public async Task SaveAll_RuleBookRenamedByHandInNormalisationOnly_BookKept() {
        var nfc = "caf\u00e9";
        var nfd = "cafe\u0301";
        File.WriteAllText(PathOf($"rules/{nfc}.rules"), ExtraBook.Replace("\"extra\"", $"\"{nfc}\""));
        await using var store = await Open();
        var path = $"rules/{nfc}.rules";
        Assert.That(store.Config.RuleBooks, Has.Member(path));
        File.Move(PathOf(path), PathOf("rules/tmp.rules"));
        File.Move(PathOf("rules/tmp.rules"), PathOf($"rules/{nfd}.rules"));

        var save = await store.SaveAllAsync(CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(save.Applied, Is.True, string.Join("; ", save.Errors));
            Assert.That(File.Exists(PathOf(path)), Is.True, "the running book's file is there");
            Assert.That(Books().Count(b => b.Normalize() == $"{nfc}.rules"), Is.EqualTo(1), string.Join(", ", Books()));
            Assert.That(ConfigFolder.Load(_folder).RuleBookFiles.ContainsKey(nfc), Is.True, "a reload has the book");
        });
    }

    /// <summary>A save left incomplete and then finished, with no hand edit in between: nothing to warn about.</summary>
    [Test]
    public async Task Edit_AfterCommitIncomplete_NoHandEdit_NoWarning() {
        var sink = new CapturingSink();
        var logger = new Serilog.LoggerConfiguration().WriteTo.Sink(sink).CreateLogger();
        var steps = new FaultySteps(nameof(IFileSystemSteps.Rename));
        await using var store = await ConfigStore.OpenAsync(_folder, Plugins(), logger, steps, new CountingTimeProvider()).WaitAsync(Wait);
        var incomplete = await store.EditAsync([AddTurnout("t2", 2)], CancellationToken.None).WaitAsync(Wait);
        steps.Armed = false;

        var next = await store.EditAsync([AddLoco("L9", 9)], CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(incomplete.Warnings, Is.Not.Empty, "left incomplete");
            Assert.That(next.Applied, Is.True, string.Join("; ", next.Errors));
            Assert.That(sink.Warnings, Has.None.Contains("changed by hand"));
        });
    }

    private sealed class CapturingSink : Serilog.Core.ILogEventSink {
        private readonly List<Serilog.Events.LogEvent> _events = [];
        public void Emit(Serilog.Events.LogEvent e) { lock (_events) _events.Add(e); }
        public string[] Warnings { get { lock (_events) return _events.Where(e => e.Level == Serilog.Events.LogEventLevel.Warning).Select(e => e.RenderMessage()).ToArray(); } }
    }

    /// <summary>
    /// A save left incomplete, then a hand edit to one of its files: finishing the save replaces the hand edit (the save
    /// was committed), and says so in the log.
    /// </summary>
    [Test]
    public async Task Edit_AfterCommitIncomplete_HandEditReplacedByRecovery_Warns() {
        var sink = new CapturingSink();
        var logger = new Serilog.LoggerConfiguration().WriteTo.Sink(sink).CreateLogger();
        var steps = new FaultySteps(nameof(IFileSystemSteps.Rename));
        await using var store = await ConfigStore.OpenAsync(_folder, Plugins(), logger, steps, new CountingTimeProvider()).WaitAsync(Wait);
        var before = store.Config;
        var incomplete = await store.EditAsync([AddTurnout("t2", 2)], CancellationToken.None).WaitAsync(Wait);
        HandEditTurnouts(before);
        steps.Armed = false;

        var next = await store.EditAsync([AddLoco("L9", 9)], CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(incomplete.Warnings, Is.Not.Empty);
            Assert.That(next.Applied, Is.True, string.Join("; ", next.Errors));
            Assert.That(sink.Warnings, Has.Some.Matches<string>(w => w.Contains("turnouts.json") && w.Contains("changed by hand")));
            Assert.That(ConfigFolder.Load(_folder).Turnouts.Select(t => t.Id), Is.EqualTo(new[] { "t1", "t2" }));
        });
    }

    /// <summary>The same through a restart, which finishes the save as it loads.</summary>
    [Test]
    public async Task Restart_AfterCommitIncomplete_HandEditReplacedByRecovery_Warns() {
        var sink = new CapturingSink();
        var logger = new Serilog.LoggerConfiguration().WriteTo.Sink(sink).CreateLogger();
        var steps = new FaultySteps(nameof(IFileSystemSteps.Rename));
        await using var store = await ConfigStore.OpenAsync(_folder, Plugins(), logger, steps, new CountingTimeProvider()).WaitAsync(Wait);
        var before = store.Config;
        await store.EditAsync([AddTurnout("t2", 2)], CancellationToken.None).WaitAsync(Wait);
        HandEditTurnouts(before);

        var restart = await store.RestartAsync(CancellationToken.None).WaitAsync(Wait);

        Assert.That(restart.Applied, Is.True, string.Join("; ", restart.Errors));
        Assert.That(sink.Warnings, Has.Some.Matches<string>(w => w.Contains("turnouts.json") && w.Contains("changed by hand")));
    }

    private static async Task WaitUntil(Func<bool> condition, string because) {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!condition()) {
            if (sw.Elapsed > Wait) Assert.Fail($"Timed out waiting: {because}");
            await Task.Delay(5);
        }
    }
}
