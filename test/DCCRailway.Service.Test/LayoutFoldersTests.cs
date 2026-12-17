using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Config;
using Serilog.Core;

namespace DCCRailway.Service.Test;

/// <summary><see cref="LayoutFolders"/>: which sub-folders of the root are layouts, their names, copies and the last loaded.</summary>
[TestFixture]
public class LayoutFoldersTests {
    private LayoutTestFolders _f = null!;
    private LayoutFolders _layouts = null!;

    [SetUp]
    public void SetUp() {
        _f = LayoutTestFolders.WithAandB();
        _layouts = new LayoutFolders(_f.Root);
    }

    [TearDown]
    public void TearDown() => _f.Dispose();

    private static ConnectionPluginRegistry Plugins() {
        var r = new ConnectionPluginRegistry(Logger.None);
        r.Register(typeof(SimulatorFactory));
        return r;
    }

    [Test]
    public void A_folder_with_only_a_rule_book_and_a_signal_system_is_a_layout_and_logs_is_not() {
        _f.Write("rules-only", "rules/demo.rules", "book \"x\"\n");
        _f.Write("systems-only", "signal-systems.json", LayoutTestFolders.Items());
        _f.Write("logs", "dcc-server.log", "a line");
        Directory.CreateDirectory(_f.PathOf("empty"));

        Assert.That(_layouts.Names(), Is.EqualTo(new[] { "A", "B", "rules-only", "systems-only" }));
    }

    [Test]
    public void Names_are_sorted_ignoring_case_and_skip_dot_folders() {
        _f.Write("c", "railway.json", """{ "version": 1 }""");
        _f.Write(".hidden", "railway.json", """{ "version": 1 }""");

        Assert.That(_layouts.Names(), Is.EqualTo(new[] { "A", "B", "c" }));
    }

    [TestCase("", "Give the layout a folder name")]
    [TestCase("  ", "Give the layout a folder name")]
    [TestCase("a/b", "A folder name cannot contain / or \\ or start with a dot")]
    [TestCase("a\\b", "A folder name cannot contain / or \\ or start with a dot")]
    [TestCase(".hidden", "A folder name cannot contain / or \\ or start with a dot")]
    [TestCase("..", "A folder name cannot contain / or \\ or start with a dot")]
    public void Name_problems(string name, string problem) => Assert.That(LayoutFolders.NameProblem(name), Is.EqualTo(problem));

    [Test]
    public void A_long_name_is_a_problem_and_a_fine_one_is_not() {
        Assert.That(LayoutFolders.NameProblem(new string('x', 65)), Is.EqualTo("A folder name is at most 64 characters"));
        Assert.That(LayoutFolders.NameProblem(new string('x', 64)), Is.Null);
        Assert.That(LayoutFolders.NameProblem("Club layout 2"), Is.Null);
    }

    [Test]
    public void A_new_layout_has_only_its_settings_and_a_name_when_given() {
        _layouts.Create("C", "Layout C", null);
        _layouts.Create("D", null, null);

        Assert.That(File.ReadAllText(_f.PathOf("C/railway.json")), Does.Contain("\"name\": \"Layout C\""));
        Assert.That(File.ReadAllText(_f.PathOf("D/railway.json")), Does.Not.Contain("name"));
        Assert.That(Directory.GetFiles(_f.PathOf("C")).Select(Path.GetFileName), Is.EqualTo(new[] { "railway.json" }));
        Assert.That(ConfigStore.CheckFolder(_f.PathOf("C"), Plugins()), Is.Empty);
    }

    [Test]
    public void A_copy_takes_every_file_and_the_new_name_keeps_the_header() {
        _f.Write("A", "railway.json", "// my club layout\n{ \"version\": 1, \"name\": \"Layout A\", \"routeStepMs\": 300 }");
        _f.Write("A", "rules/demo.rules", "book \"x\"\n");

        _layouts.Create("A2", "Second A", "A");

        var copied = Directory.GetFiles(_f.PathOf("A2"), "*", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(_f.PathOf("A2"), p).Replace('\\', '/')).Order(StringComparer.Ordinal);
        var source = Directory.GetFiles(_f.PathOf("A"), "*", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(_f.PathOf("A"), p).Replace('\\', '/')).Order(StringComparer.Ordinal);
        Assert.That(copied, Is.EqualTo(source));
        var settings = File.ReadAllText(_f.PathOf("A2/railway.json"));
        Assert.That(settings, Does.StartWith("// my club layout\n"));
        Assert.That(settings, Does.Contain("\"name\": \"Second A\"").And.Contain("\"routeStepMs\": 300"));
        Assert.That(File.ReadAllText(_f.PathOf("A2/turnouts.json")), Is.EqualTo(File.ReadAllText(_f.PathOf("A/turnouts.json"))));
    }

    [Test]
    public void A_copy_without_a_name_keeps_the_source_settings_as_they_are() {
        _layouts.Create("A2", null, "A");

        Assert.That(File.ReadAllText(_f.PathOf("A2/railway.json")), Is.EqualTo(File.ReadAllText(_f.PathOf("A/railway.json"))));
    }

    [Test]
    public void Creating_over_an_existing_layout_or_from_a_missing_one_says_so() {
        Assert.That(() => _layouts.Create("B", null, null), Throws.InvalidOperationException.With.Message.EqualTo("A layout called 'B' already exists"));
        Assert.That(() => _layouts.Create("b", null, null), Throws.InvalidOperationException.With.Message.EqualTo("A layout called 'b' already exists"));
        Assert.That(() => _layouts.Create("C", null, "Nope"), Throws.InvalidOperationException.With.Message.EqualTo("There is no layout 'Nope'"));
        Assert.That(Directory.Exists(_f.PathOf("C")), Is.False);
    }

    [Test]
    public void The_last_loaded_is_remembered_and_a_missing_one_is_forgotten() {
        Assert.That(_layouts.LastLoaded(), Is.Null);

        _layouts.RememberLoaded("B");
        Assert.That(new LayoutFolders(_f.Root).LastLoaded(), Is.EqualTo("B"));
        Assert.That(File.ReadAllText(Path.Combine(_f.Root, ".last-layout")).Trim(), Is.EqualTo("B"));

        Directory.Delete(_f.PathOf("B"), true);
        Assert.That(_layouts.LastLoaded(), Is.Null);
    }

    [Test]
    public void Describe_says_the_name_when_saved_whether_it_passes_and_its_first_problem() {
        _f.Write("bad", "turnouts.json", LayoutTestFolders.Items("""{ "id": "t9", "connection": "nowhere", "address": 9 }"""));
        var plugins = Plugins();

        var a = _layouts.Describe("A", plugins, _f.PathOf("A"));
        var bad = _layouts.Describe("bad", plugins, _f.PathOf("A"));

        Assert.That((a.Folder, a.Name, a.Passes, a.Problem, a.Current), Is.EqualTo(("A", "Layout A", true, (string?)null, true)));
        Assert.That(a.Saved, Is.EqualTo(new DateTimeOffset(Directory.GetFiles(_f.PathOf("A"), "*.json").Max(File.GetLastWriteTimeUtc))));
        Assert.That((bad.Passes, bad.Current, bad.Name), Is.EqualTo((false, false, (string?)null)));
        Assert.That(bad.Problem, Does.Contain("nowhere"));
    }
}
