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

    /// <summary>Does the real work, but throws just before the <paramref name="nth"/> call of <paramref name="step"/>.</summary>
    private sealed class FaultySteps(string step, int nth) : IFileSystemSteps {
        private readonly IFileSystemSteps _real = new DiskSteps();
        private readonly Dictionary<string, int> _calls = [];

        private void Gate(string name) {
            _calls[name] = _calls.GetValueOrDefault(name) + 1;
            if (name == step && _calls[name] == nth) throw new IOException($"injected crash before {name} #{nth}");
        }

        public void WriteTemp(string path, string content) { Gate(nameof(WriteTemp)); _real.WriteTemp(path, content); }
        public void WriteManifest(string path, string content) { Gate(nameof(WriteManifest)); _real.WriteManifest(path, content); }
        public void Rename(string from, string to) { Gate(nameof(Rename)); _real.Rename(from, to); }
        public void DeleteManifest(string path) { Gate(nameof(DeleteManifest)); _real.DeleteManifest(path); }
    }

    private void CommitWithCrash(string step, int nth) =>
        Assert.Throws<IOException>(() => new FolderWriter(_folder, new FaultySteps(step, nth)).Commit(NewFiles));

    [Test]
    public void Crash_BeforeManifest_LoadsOld() {
        CommitWithCrash(nameof(IFileSystemSteps.WriteManifest), 1);
        Assert.That(Files(), Has.Some.Contain(".tmp-"), "the crash left temp files");

        FolderWriter.Recover(_folder);

        Assert.Multiple(() => {
            Assert.That(Read("locos.json"), Does.Contain("old"));
            Assert.That(Read("rules/a.rules"), Is.EqualTo("old rules"));
            Assert.That(Files(), Is.EqualTo(new[] { "locos.json", "rules/a.rules" }));
        });
    }

    [Test]
    public void Crash_AfterManifest_LoadsNew() {
        CommitWithCrash(nameof(IFileSystemSteps.Rename), 1);
        Assert.That(File.Exists(Path.Combine(_folder, ".commit")), Is.True);

        FolderWriter.Recover(_folder);

        Assert.Multiple(() => {
            Assert.That(Read("locos.json"), Does.Contain("new"));
            Assert.That(Read("rules/a.rules"), Is.EqualTo("new rules"));
            Assert.That(File.Exists(Path.Combine(_folder, ".commit")), Is.False);
            Assert.That(Files(), Is.EqualTo(new[] { "locos.json", "rules/a.rules" }));
        });
    }

    [Test]
    public void Crash_AfterFirstRename_LoadsNew() {
        CommitWithCrash(nameof(IFileSystemSteps.Rename), 2);

        FolderWriter.Recover(_folder);

        Assert.Multiple(() => {
            Assert.That(Read("locos.json"), Does.Contain("new"));
            Assert.That(Read("rules/a.rules"), Is.EqualTo("new rules"));
            Assert.That(Files(), Is.EqualTo(new[] { "locos.json", "rules/a.rules" }));
        });
    }

    [Test]
    public void Crash_BeforeManifestDelete_LoadsNew() {
        CommitWithCrash(nameof(IFileSystemSteps.DeleteManifest), 1);

        FolderWriter.Recover(_folder);

        Assert.Multiple(() => {
            Assert.That(Read("locos.json"), Does.Contain("new"));
            Assert.That(Files(), Is.EqualTo(new[] { "locos.json", "rules/a.rules" }));
        });
    }

    [Test]
    public void Recover_TornManifest_TreatedAsNotCommitted() {
        CommitWithCrash(nameof(IFileSystemSteps.Rename), 1);
        File.WriteAllText(Path.Combine(_folder, ".commit"), """{ "renames": [ { "from": "locos.js""");

        FolderWriter.Recover(_folder);

        Assert.Multiple(() => {
            Assert.That(Read("locos.json"), Does.Contain("old"));
            Assert.That(Files(), Is.EqualTo(new[] { "locos.json", "rules/a.rules" }));
        });
    }

    [Test]
    public void Commit_NoFault_LeavesOnlyTargets() {
        new FolderWriter(_folder).Commit(NewFiles);

        Assert.Multiple(() => {
            Assert.That(Read("locos.json"), Does.Contain("new"));
            Assert.That(Read("rules/a.rules"), Is.EqualTo("new rules"));
            Assert.That(Files(), Is.EqualTo(new[] { "locos.json", "rules/a.rules" }));
        });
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

        Assert.That(Files(), Is.EqualTo(new[] { "locos.json", "rules/a.rules" }));
    }

    [Test]
    public void Load_RunsRecoveryFirst() {
        CommitWithCrash(nameof(IFileSystemSteps.Rename), 1);

        var loaded = ConfigFolder.Load(_folder);

        Assert.Multiple(() => {
            Assert.That(loaded.Locos.Select(l => l.Id), Is.EqualTo(new[] { "new" }));
            Assert.That(loaded.RuleBooks, Is.EqualTo(new[] { "rules/a.rules" }));
            Assert.That(Files(), Is.EqualTo(new[] { "locos.json", "rules/a.rules" }));
        });
    }
}
