using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Config;
using Serilog.Core;

namespace DCCRailway.Service.Test.Config;

/// <summary>The roster's filtering fields on a loco: tags, owner, era and status.</summary>
[TestFixture]
public class LocoRosterFieldTests {
    private string _folder = "";

    [SetUp]
    public void SetUp() => _folder = Directory.CreateTempSubdirectory("dcc-roster-fields-").FullName;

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

    private static LocoConfig Loco(string id) => new(id, 3, "sim");

    private void Write(RailwayConfig c) {
        foreach (var (name, content) in ConfigFolder.Serialise(c)) File.WriteAllText(Path.Combine(_folder, name), content);
    }

    private static IEnumerable<(string Text, string? Kind, string? Id)> Errors(RailwayConfig c) =>
        ConfigValidator.Check(c, Plugins()).ErrorItems.Select(e => (e.Text, e.Kind, e.Id));

    [Test]
    public void Roster_fields_round_trip_through_a_folder_and_are_left_out_when_absent() {
        Write(With(Loco("gp9") with { Tags = ["diesel", "CN"], Owner = "Trevor", Era = "1960s", Status = "In service" }, Loco("plain")));

        var written = File.ReadAllText(Path.Combine(_folder, "locos.json"));
        var plainPart = written[written.IndexOf("\"plain\"", StringComparison.Ordinal)..];
        Assert.That(plainPart, Does.Not.Contain("tags").And.Not.Contain("owner").And.Not.Contain("era").And.Not.Contain("status"));

        var loaded = ConfigFolder.Load(_folder).Locos;
        var gp9 = loaded.Single(l => l.Id == "gp9");
        Assert.That(gp9.Tags, Is.EqualTo(new[] { "diesel", "CN" }));
        Assert.That((gp9.Owner, gp9.Era, gp9.Status), Is.EqualTo(("Trevor", "1960s", "In service")));
        var plain = loaded.Single(l => l.Id == "plain");
        Assert.That((plain.Tags, plain.Owner, plain.Era, plain.Status), Is.EqualTo(((IReadOnlyList<string>?)null, (string?)null, (string?)null, (string?)null)));
        Assert.That(ConfigFolder.Serialise(ConfigFolder.Load(_folder))["locos.json"], Is.EqualTo(written));
    }

    [Test]
    public void Good_tags_pass_the_check() =>
        Assert.That(Errors(With(Loco("gp9") with { Tags = ["diesel", "CN"] })), Is.Empty);

    [Test]
    public void A_blank_tag_is_refused() =>
        Assert.That(Errors(With(Loco("gp9") with { Tags = ["diesel", " "] })),
            Does.Contain(("loco 'gp9': a tag is blank", (string?)"locos", (string?)"gp9")));

    [Test]
    public void A_tag_twice_ignoring_case_is_refused() =>
        Assert.That(Errors(With(Loco("gp9") with { Tags = ["Diesel", "diesel "] })),
            Does.Contain(("loco 'gp9': tag 'diesel' listed twice", (string?)"locos", (string?)"gp9")));
}
