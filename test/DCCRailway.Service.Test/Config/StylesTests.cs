using System.Text.Json;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using Serilog.Core;

namespace DCCRailway.Service.Test.Config;

/// <summary>Styles (<c>styles.json</c>): the four built in, the layout's own loaded, saved, edited and checked.</summary>
[TestFixture]
public class StylesTests {
    private string _folder = "";

    [SetUp]
    public void SetUp() => _folder = Directory.CreateTempSubdirectory("dcc-styles-").FullName;

    [TearDown]
    public void TearDown() {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    private static ConnectionPluginRegistry Plugins() {
        var r = new ConnectionPluginRegistry(Logger.None);
        r.Register(typeof(SimulatorFactory));
        return r;
    }

    private static readonly StyleConfig Mine = new("mine", "Mine", "#7A3EC8", "#F4F1FA") { Map = Styles.Metro, Radius = 4 };

    private static RailwayConfig Layout(params StyleConfig[] styles) => new() {
        Connections = [new ConnectionConfig { Id = "sim", Plugin = "Simulator" }],
        Styles = styles.Length > 0 ? styles : [Mine],
    };

    private void Write(RailwayConfig c) {
        foreach (var (name, content) in ConfigFolder.Serialise(c)) {
            var path = Path.Combine(_folder, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }
    }

    private static string Json(object o) => JsonSerializer.Serialize(o, ApiJson.Options);

    [Test]
    public void A_folder_with_styles_loads_them() {
        Write(Layout());

        var loaded = ConfigFolder.Load(_folder);

        Assert.That(loaded.Styles.Select(Json), Is.EqualTo(new[] { Json(Mine) }));
    }

    [Test]
    public void Saving_writes_them_back() {
        var files = ConfigFolder.Serialise(Layout()).ToDictionary(f => f.Key, f => f.Value);

        Assert.Multiple(() => {
            Assert.That(files, Does.ContainKey("styles.json"));
            Assert.That(files["styles.json"], Does.Contain("\"accent\": \"#7A3EC8\""));
            Assert.That(files["styles.json"], Does.Contain("\"map\": \"metro\""));
        });
    }

    [Test]
    public void A_layout_without_a_styles_file_loads_with_none() {
        Write(Layout() with { Styles = [] });
        File.Delete(Path.Combine(_folder, "styles.json"));

        var loaded = ConfigFolder.Load(_folder);

        Assert.That(loaded.Styles, Is.Empty);
    }

    [Test]
    public void An_add_edit_adds_a_style() {
        var outcome = ConfigEdits.Apply(Layout(), [
            new ConfigEdit.Add(ConfigKind.Styles, JsonSerializer.SerializeToElement(new StyleConfig("club", "Club", "#1E6B4A", "#FFFFFF"), ApiJson.Options))
        ]);

        Assert.Multiple(() => {
            Assert.That(outcome.Next.Styles.Select(s => s.Id), Is.EqualTo(new[] { "mine", "club" }));
            Assert.That(outcome.ChangedKinds, Is.EquivalentTo(new[] { ConfigKind.Styles }));
        });
    }

    [Test]
    public void Styles_kind_names() {
        Assert.Multiple(() => {
            Assert.That(ApiJson.KindPath(ConfigKind.Styles), Is.EqualTo("styles"));
            Assert.That(ConfigKinds.FileName(ConfigKind.Styles), Is.EqualTo("styles.json"));
        });
    }

    [Test]
    public void Find_returns_built_in_own_or_cobalt() {
        Assert.Multiple(() => {
            Assert.That(Styles.Find(null, "heritage").Name, Is.EqualTo("Heritage"));
            Assert.That(Styles.Find([Mine], "mine"), Is.EqualTo(Mine));
            Assert.That(Styles.Find([Mine], "gone").Id, Is.EqualTo("cobalt"));
            Assert.That(Styles.Find(null, null).Id, Is.EqualTo("cobalt"));
        });
    }

    [Test]
    public void Built_in_styles_are_the_four() =>
        Assert.That(Styles.BuiltIn.Select(s => s.Id), Is.EqualTo(new[] { "orange", "cobalt", "heritage", "transit" }));
}
