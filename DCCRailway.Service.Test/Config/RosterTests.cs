using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Config;
using Serilog.Core;

namespace DCCRailway.Service.Test.Config;

/// <summary>The optional roster fields of a loco: name, road, number, functions and image.</summary>
[TestFixture]
public class RosterTests {
    private string _folder = "";

    [SetUp]
    public void SetUp() => _folder = Directory.CreateTempSubdirectory("dcc-roster-").FullName;

    [TearDown]
    public void TearDown() {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    private static ConnectionPluginRegistry Plugins() {
        var r = new ConnectionPluginRegistry(Logger.None);
        r.Register(typeof(SimulatorFactory));
        return r;
    }

    private static RailwayConfig With(params LocoConfig[] locos) => new() {
        Connections = [new ConnectionConfig { Id = "sim", Plugin = "Simulator" }],
        Locos = locos,
    };

    private void Write(RailwayConfig c) {
        foreach (var (name, content) in ConfigFolder.Serialise(c)) File.WriteAllText(Path.Combine(_folder, name), content);
    }

    private static LocoFunction[] F(params LocoFunction[] f) => f;

    [Test]
    public void Roster_OldLocoFile_LoadsUnchanged() {
        Write(With(new LocoConfig("a", 3, "sim"), new LocoConfig("b", 300, "sim", true) { Note = "old" }));
        var written = File.ReadAllText(Path.Combine(_folder, "locos.json"));
        Assert.That(written, Does.Not.Contain("name").And.Not.Contain("functions").And.Not.Contain("image"));

        var loaded = ConfigFolder.Load(_folder);
        Assert.That(loaded.Locos.Select(l => (l.Name, l.Road, l.RoadNumber, l.Functions, l.Image)),
            Has.All.EqualTo(((string?)null, (string?)null, (string?)null, (IReadOnlyList<LocoFunction>?)null, (string?)null)));
        Assert.That(ConfigFolder.Serialise(loaded)["locos.json"], Is.EqualTo(written));
    }

    [Test]
    public void Roster_FullLoco_RoundTrips() {
        var full = new LocoConfig("a", 3, "sim") {
            Name = "Big Boy", Road = "UP", RoadNumber = "4014", Image = "img/a.png", Note = "n",
            Functions = F(new LocoFunction(0, "Light"), new LocoFunction(2, "Bell", true)),
        };
        Write(With(full));
        Assert.That(File.ReadAllText(Path.Combine(_folder, "locos.json")), Does.Contain("\"number\": \"4014\""));

        var loaded = ConfigFolder.Load(_folder).Locos.Single();
        Assert.That(loaded, Is.EqualTo(full with { Functions = null }).Using<LocoConfig>((x, y) =>
            x.Id == y.Id && x.Address == y.Address && x.Connection == y.Connection && x.Name == y.Name && x.Road == y.Road
            && x.RoadNumber == y.RoadNumber && x.Image == y.Image && x.Note == y.Note));
        Assert.That(loaded.Functions, Is.EqualTo(full.Functions));
        Assert.That(ConfigFolder.Serialise(ConfigFolder.Load(_folder))["locos.json"], Is.EqualTo(File.ReadAllText(Path.Combine(_folder, "locos.json"))));
    }

    private static IEnumerable<TestCaseData> CheckCases() {
        yield return new TestCaseData(F(new LocoFunction(29, "Far")), "loco 'x': function number must be 0-28, got 29").SetName("Roster_Checks_Number29");
        yield return new TestCaseData(F(new LocoFunction(2, "A"), new LocoFunction(2, "B")), "loco 'x': function 2 listed twice").SetName("Roster_Checks_DuplicateNumber");
        yield return new TestCaseData(F(new LocoFunction(1, "Bell"), new LocoFunction(2, "bell")), "loco 'x': function label 'bell' used twice").SetName("Roster_Checks_DuplicateLabel");
        yield return new TestCaseData(F(new LocoFunction(3, "")), "loco 'x': function 3 has no label").SetName("Roster_Checks_EmptyLabel");
        yield return new TestCaseData(F(new LocoFunction(1, "2")), "loco 'x': function label '2' must not be a number").SetName("Roster_Checks_NumericLabel");
    }

    [TestCaseSource(nameof(CheckCases))]
    public void Roster_Checks(LocoFunction[] functions, string expected) {
        var result = ConfigValidator.Check(With(new LocoConfig("x", 3, "sim") { Functions = functions }), Plugins());
        Assert.That(result.Errors, Is.EqualTo(new[] { expected }));
    }

    [Test]
    public void Roster_ValidFunctions_NoErrors() {
        var result = ConfigValidator.Check(With(new LocoConfig("x", 3, "sim") { Functions = F(new LocoFunction(0, "Light"), new LocoFunction(28, "Last")) }), Plugins());
        Assert.That(result.Errors, Is.Empty);
    }

    [Test]
    public void Roster_MissingImage_IsWarning() {
        var c = With(new LocoConfig("x", 3, "sim") { Image = "img/none.png" }) with { BaseDirectory = _folder };
        var result = ConfigValidator.Check(c, Plugins());
        Assert.That(result.Errors, Is.Empty);
        Assert.That(result.Warnings, Does.Contain("loco 'x': image 'img/none.png' not found"));

        Directory.CreateDirectory(Path.Combine(_folder, "img"));
        File.WriteAllText(Path.Combine(_folder, "img", "none.png"), "x");
        Assert.That(ConfigValidator.Check(c, Plugins()).Warnings, Is.Empty);
    }

    [Test]
    public void Roster_Image_NoBaseDirectory_NotChecked() {
        var result = ConfigValidator.Check(With(new LocoConfig("x", 3, "sim") { Image = "img/none.png" }), Plugins());
        Assert.That(result.Warnings, Is.Empty);
    }

    [Test]
    public void FunctionNumber_ByNumberOrLabel() {
        var loco = new LocoConfig("x", 3, "sim") { Functions = F(new LocoFunction(0, "Light"), new LocoFunction(2, "Bell")) };
        Assert.Multiple(() => {
            Assert.That(loco.FunctionNumber("2"), Is.EqualTo(2));
            Assert.That(loco.FunctionNumber("bell"), Is.EqualTo(2));
            Assert.That(loco.FunctionNumber(" bell "), Is.EqualTo(2));
            Assert.That(loco.FunctionNumber("nope"), Is.Null);
            Assert.That(new LocoConfig("y", 4, null).FunctionNumber("bell"), Is.Null);
        });
    }
}
