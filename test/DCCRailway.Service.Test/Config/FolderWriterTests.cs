using DCCRailway.Service.Config;

namespace DCCRailway.Service.Test.Config;

[TestFixture]
public class FolderWriterTests {
    private string _folder = "";

    private static readonly IReadOnlyDictionary<string, string> NewFiles = new Dictionary<string, string> {
        ["locos.json"] = """{ "version": 1, "items": [ { "id": "new" } ] }""",
        ["rules/a.rules"] = "new rules",
    };

    [SetUp]
    public void SetUp() {
        _folder = Directory.CreateTempSubdirectory("dcc-folder-writer-").FullName;
        Directory.CreateDirectory(Path.Combine(_folder, "rules"));
        File.WriteAllText(Path.Combine(_folder, "locos.json"), """{ "version": 1, "items": [ { "id": "old" } ] }""");
        File.WriteAllText(Path.Combine(_folder, "rules", "a.rules"), "old rules");
    }

    [TearDown]
    public void TearDown() {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    private string Read(string name) => File.ReadAllText(Path.Combine(_folder, name));

    private string[] Files() => Directory.GetFiles(_folder, "*", SearchOption.AllDirectories)
        .Select(f => Path.GetRelativePath(_folder, f).Replace('\\', '/')).Order(StringComparer.Ordinal).ToArray();

    /// <summary>Does the real work, but throws before call <paramref name="nth"/> of <paramref name="step"/> (and every later call if <paramref name="always"/>).</summary>
    private sealed class FaultySteps(string step, int nth, bool always = false) : IFileSystemSteps {
        private readonly IFileSystemSteps _real = new DiskSteps();
        private readonly Dictionary<string, int> _calls = [];

        private void Gate(string name) {
            var n = _calls[name] = _calls.GetValueOrDefault(name) + 1;
            if (name == step && (n == nth || (always && n >= nth))) throw new IOException($"injected crash before {name} #{n}");
        }

        public void WriteTemp(string path, string content) { Gate(nameof(WriteTemp)); _real.WriteTemp(path, content); }
        public void WriteManifest(string path, string content) { Gate(nameof(WriteManifest)); _real.WriteManifest(path, content); }
        public void Rename(string from, string to) { Gate(nameof(Rename)); _real.Rename(from, to); }
        public void DeleteFile(string path) { Gate(nameof(DeleteFile)); _real.DeleteFile(path); }
        public void DeleteManifest(string path) { Gate(nameof(DeleteManifest)); _real.DeleteManifest(path); }
    }

    private FolderWriter Faulty(string step, int nth, bool always = false) => new(_folder, new FaultySteps(step, nth, always));

    private static readonly string[] OldLayout = ["locos.json", "rules/a.rules"];

    private void AssertAllNew() => Assert.Multiple(() => {
        Assert.That(Read("locos.json"), Does.Contain("new"));
        Assert.That(Read("rules/a.rules"), Is.EqualTo("new rules"));
        Assert.That(Files(), Is.EqualTo(OldLayout));
    });

    private void AssertAllOld() => Assert.Multiple(() => {
        Assert.That(Read("locos.json"), Does.Contain("old"));
        Assert.That(Read("rules/a.rules"), Is.EqualTo("old rules"));
        Assert.That(Files(), Is.EqualTo(OldLayout));
    });

    [Test]
    public void Crash_BeforeManifest_LoadsOld() {
        Assert.Throws<IOException>(() => Faulty(nameof(IFileSystemSteps.WriteManifest), 1).Commit(NewFiles));
        FolderWriter.Recover(_folder);

        var loaded = ConfigFolder.Load(_folder);

        Assert.Multiple(() => {
            Assert.That(loaded.Locos.Select(l => l.Id), Is.EqualTo(new[] { "old" }));
            AssertAllOld();
        });
    }

    [Test]
    public void Crash_AfterManifest_LoadsNew() {
        Assert.Throws<CommitIncompleteException>(() => Faulty(nameof(IFileSystemSteps.Rename), 1, always: true).Commit(NewFiles));
        Assert.That(File.Exists(Path.Combine(_folder, ".commit")), Is.True);

        var loaded = ConfigFolder.Load(_folder);

        Assert.Multiple(() => {
            Assert.That(loaded.Locos.Select(l => l.Id), Is.EqualTo(new[] { "new" }));
            Assert.That(File.Exists(Path.Combine(_folder, ".commit")), Is.False);
            AssertAllNew();
        });
    }

    [Test]
    public void Crash_AfterFirstRename_LoadsNew() {
        Assert.Throws<CommitIncompleteException>(() => Faulty(nameof(IFileSystemSteps.Rename), 2, always: true).Commit(NewFiles));

        var loaded = ConfigFolder.Load(_folder);

        Assert.Multiple(() => {
            Assert.That(loaded.Locos.Select(l => l.Id), Is.EqualTo(new[] { "new" }));
            AssertAllNew();
        });
    }

    [Test]
    public void Crash_BeforeManifestDelete_LoadsNew() {
        Assert.Throws<CommitIncompleteException>(() => Faulty(nameof(IFileSystemSteps.DeleteManifest), 1, always: true).Commit(NewFiles));

        var loaded = ConfigFolder.Load(_folder);

        Assert.Multiple(() => {
            Assert.That(loaded.Locos.Select(l => l.Id), Is.EqualTo(new[] { "new" }));
            AssertAllNew();
        });
    }

    [Test]
    public void Commit_FaultAtFirstRename_FinishesItself() {
        Assert.DoesNotThrow(() => Faulty(nameof(IFileSystemSteps.Rename), 1).Commit(NewFiles));

        AssertAllNew();
    }

    [Test]
    public void Commit_FaultAtManifestDelete_FinishesItself() {
        Assert.DoesNotThrow(() => Faulty(nameof(IFileSystemSteps.DeleteManifest), 1).Commit(NewFiles));

        AssertAllNew();
    }

    [Test]
    public void Commit_FaultAtRenameEveryAttempt_ThrowsCommitIncomplete_AndLoadGivesNew() {
        var ex = Assert.Throws<CommitIncompleteException>(() => Faulty(nameof(IFileSystemSteps.Rename), 1, always: true).Commit(NewFiles));

        Assert.That(ex.Message, Does.Contain("committed").And.Contain("next load"));
        Assert.That(ConfigFolder.Load(_folder).Locos.Select(l => l.Id), Is.EqualTo(new[] { "new" }));
        AssertAllNew();
    }

    [Test]
    public void Commit_FaultAtWriteTemp_ThrowsOrdinary_LeavesExactlyOld() {
        var ex = Assert.Throws<IOException>(() => Faulty(nameof(IFileSystemSteps.WriteTemp), 2).Commit(NewFiles));

        Assert.That(ex, Is.Not.InstanceOf<CommitIncompleteException>());
        AssertAllOld();
    }

    [Test]
    public void Commit_RunsRecoveryFirst_StaleCommitCompletesThenNewApplies() {
        Assert.Throws<CommitIncompleteException>(() => Faulty(nameof(IFileSystemSteps.Rename), 1, always: true).Commit(NewFiles));
        File.WriteAllText(Path.Combine(_folder, $"lights.json.tmp-{Guid.NewGuid():N}"), "orphan");

        new FolderWriter(_folder).Commit(new Dictionary<string, string> { ["rules/a.rules"] = "newer rules" });

        Assert.Multiple(() => {
            Assert.That(Read("locos.json"), Does.Contain("new"), "the stale commit was completed");
            Assert.That(Read("rules/a.rules"), Is.EqualTo("newer rules"), "the new commit applied on top");
            Assert.That(Files(), Is.EqualTo(OldLayout));
        });
    }

    [Test]
    public void Recover_OrphanTemps_AreDeleted_AndLoadGivesOld() {
        File.WriteAllText(Path.Combine(_folder, $"locos.json.tmp-{Guid.NewGuid():N}"), "orphan");
        File.WriteAllText(Path.Combine(_folder, "rules", $"a.rules.tmp-{Guid.NewGuid():N}"), "orphan");

        var loaded = ConfigFolder.Load(_folder);

        Assert.Multiple(() => {
            Assert.That(loaded.Locos.Select(l => l.Id), Is.EqualTo(new[] { "old" }));
            AssertAllOld();
        });
    }

    [Test]
    public void Recover_OrphanTempInThePanelsFolder_IsDeleted_AndAPanelFileCanBeWritten() {
        Directory.CreateDirectory(Path.Combine(_folder, "panels"));
        var orphan = Path.Combine(_folder, "panels", $"yard.json.tmp-{Guid.NewGuid():N}");
        File.WriteAllText(orphan, "orphan");

        ConfigFolder.Load(_folder);
        Assert.That(File.Exists(orphan), Is.False);

        new FolderWriter(_folder).Commit(new Dictionary<string, string> { ["panels/yard.json"] = "{}" });
        Assert.That(File.ReadAllText(Path.Combine(_folder, "panels", "yard.json")), Is.EqualTo("{}"));
        Assert.That(() => new FolderWriter(_folder).Commit(new Dictionary<string, string> { ["other/yard.json"] = "{}" }), Throws.ArgumentException);
    }

    [Test]
    public void Recover_TornManifest_TreatedAsNotCommitted() {
        Assert.Throws<CommitIncompleteException>(() => Faulty(nameof(IFileSystemSteps.Rename), 1, always: true).Commit(NewFiles));
        File.WriteAllText(Path.Combine(_folder, ".commit"), """{ "renames": [ { "from": "locos.js""");

        var loaded = ConfigFolder.Load(_folder);

        Assert.Multiple(() => {
            Assert.That(loaded.Locos.Select(l => l.Id), Is.EqualTo(new[] { "old" }));
            AssertAllOld();
        });
    }

    [Test]
    public void Commit_NoFault_LeavesOnlyTargets() {
        new FolderWriter(_folder).Commit(NewFiles);

        AssertAllNew();
    }

    [Test]
    public void Commit_CreatesRulesFolder_AndNewFiles() {
        var bare = Directory.CreateTempSubdirectory("dcc-folder-writer-bare-").FullName;
        try {
            new FolderWriter(bare).Commit(NewFiles);

            Assert.Multiple(() => {
                Assert.That(File.ReadAllText(Path.Combine(bare, "rules", "a.rules")), Is.EqualTo("new rules"));
                Assert.That(File.Exists(Path.Combine(bare, "locos.json")), Is.True);
            });
        } finally {
            Directory.Delete(bare, true);
        }
    }

    [Test]
    public void Recover_CleanFolder_ChangesNothing() {
        FolderWriter.Recover(_folder);

        AssertAllOld();
    }

    [TestCase("../evil.json")]
    [TestCase("rules/sub/x.rules")]
    [TestCase("sub/x.json")]
    [TestCase(".commit")]
    public void Commit_PathOutsideRootOrRules_IsRefused(string name) {
        Assert.Throws<ArgumentException>(() => new FolderWriter(_folder).Commit(new Dictionary<string, string> { [name] = "x" }));
        AssertAllOld();
    }

    // --- deletes ---

    private string[] WithB() {
        File.WriteAllText(Path.Combine(_folder, "rules", "b.rules"), "b rules");
        return ["locos.json", "rules/a.rules", "rules/b.rules"];
    }

    [Test]
    public void Commit_Delete_RemovesFile_AndItDoesNotComeBack() {
        WithB();

        new FolderWriter(_folder).Commit(NewFiles, ["rules/b.rules"]);

        Assert.Multiple(() => {
            Assert.That(ConfigFolder.Load(_folder).RuleBooks, Is.EqualTo(new[] { "rules/a.rules" }));
            AssertAllNew();
        });
    }

    [Test]
    public void Commit_DeleteOfMissingFile_IsNoOp() {
        Assert.DoesNotThrow(() => new FolderWriter(_folder).Commit(NewFiles, ["rules/none.rules"]));

        AssertAllNew();
    }

    [Test]
    public void Crash_AfterManifest_FinishesDeleteOnRecover() {
        WithB();
        Assert.Throws<CommitIncompleteException>(() => Faulty(nameof(IFileSystemSteps.DeleteFile), 1, always: true).Commit(NewFiles, ["rules/b.rules"]));
        Assert.That(File.Exists(Path.Combine(_folder, "rules", "b.rules")), Is.True);

        var loaded = ConfigFolder.Load(_folder);

        Assert.Multiple(() => {
            Assert.That(loaded.RuleBooks, Is.EqualTo(new[] { "rules/a.rules" }));
            AssertAllNew();
        });
    }

    [Test]
    public void Crash_BeforeManifest_LeavesDeleteTarget() {
        var all = WithB();
        Assert.Throws<IOException>(() => Faulty(nameof(IFileSystemSteps.WriteManifest), 1).Commit(NewFiles, ["rules/b.rules"]));

        var loaded = ConfigFolder.Load(_folder);

        Assert.Multiple(() => {
            Assert.That(loaded.RuleBooks, Is.EqualTo(new[] { "rules/a.rules", "rules/b.rules" }));
            Assert.That(Files(), Is.EqualTo(all));
            Assert.That(Read("locos.json"), Does.Contain("old"));
        });
    }
}
