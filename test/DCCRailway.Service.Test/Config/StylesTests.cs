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

    [Test]
    public void The_built_in_styles_follow_the_device() =>
        Assert.That(Styles.BuiltIn.Select(s => s.Mode), Is.All.EqualTo(Styles.Device));

    [Test] // RF3: a style saved before dark mode existed
    public void A_style_with_no_mode_is_light_and_saves_without_one() {
        var style = JsonSerializer.Deserialize<StyleConfig>("""{"id":"club","name":"Club","accent":"#7A3EC8","background":"#EDF1F7"}""", ApiJson.Options)!;
        Assert.That(Styles.ModeOf(style), Is.EqualTo(Styles.Light));
        Assert.That(Json(style), Does.Not.Contain("mode"));
    }

    // ---- checks

    private static IEnumerable<string> Errors(params StyleConfig[] styles) =>
        ConfigValidator.Check(Layout(styles), Plugins()).ErrorItems.Where(e => e.Kind == "styles").Select(e => e.Text);

    private static IReadOnlyList<string> Warnings(params StyleConfig[] styles) => ConfigValidator.Check(Layout(styles), Plugins()).Warnings;

    private static readonly StyleConfig Ok = new("mine", "Mine", "#2952E3", "#EDF1F7");

    [Test]
    public void A_style_mode_must_be_light_dark_or_device() {
        Assert.That(Errors(Ok with { Mode = "dusk" }), Does.Contain("style 'mine': mode must be light, dark or device, got 'dusk'"));
        foreach (var mode in new[] { Styles.Light, Styles.Dark, Styles.Device })
            Assert.That(Errors(Ok with { Mode = mode }), Is.Empty, mode);
    }

    [Test]
    public void A_style_word_choice_not_in_the_list_is_refused() =>
        Assert.That(Errors(Ok with { Words = new StyleWords { Turnout = "x" } }),
            Does.Contain("style 'mine': words turnout must be one of closed-thrown, normal-reverse, straight-diverging, main-turnout, got 'x'"));

    [Test]
    public void A_shade_that_is_not_a_colour_is_refused() =>
        Assert.That(Errors(Ok with { Shades = Styles.Default.Shades! with { Topbar = "dark" } }),
            Does.Contain("style 'mine': shades topbar must be a colour like #2952E3, got 'dark'"));

    [Test]
    public void A_route_look_not_in_the_list_is_refused() =>
        Assert.That(Errors(Ok with { RouteLook = "glow" }), Does.Contain("style 'mine': routeLook must be band, line or none, got 'glow'"));

    [Test]
    public void Words_shades_and_route_look_are_accepted() =>
        Assert.That(Errors(Ok with { Words = new StyleWords { Turnout = "main-turnout", NotKnown = "question" }, Shades = Styles.Default.Shades, RouteLook = Styles.Line }), Is.Empty);

    [Test]
    public void A_sensors_words_must_be_a_sensor_choice() {
        var c = Layout() with { Sensors = [new SensorConfig("s1", "sim", 1, null) { Words = "lit-dark" }] };
        Assert.That(ConfigValidator.Check(c, Plugins()).ErrorItems.Select(e => e.Text),
            Does.Contain("sensor 's1': words must be one of on-off, occupied-free, active-inactive, high-low, got 'lit-dark'"));
    }

    [Test]
    public void A_duplicate_style_is_refused() =>
        Assert.That(Errors(Ok, Ok), Does.Contain("duplicate style 'mine'"));

    [Test]
    public void A_built_in_id_is_refused() =>
        Assert.That(Errors(Ok with { Id = "cobalt" }), Does.Contain("style 'cobalt': 'cobalt' is a built-in style"));

    [Test]
    public void A_blank_name_is_refused() =>
        Assert.That(Errors(Ok with { Name = " " }), Does.Contain("style 'mine': a style needs a name"));

    [Test]
    public void Colours_must_be_hex() {
        var bad = Ok with { Accent = "blue", Background = "#FFF", Map = Styles.Metro, TrackWest = "red", TrackEast = "#12345G" };
        Assert.That(Errors(bad), Is.SupersetOf(new[] {
            "style 'mine': accent must be a colour like #2952E3, got 'blue'",
            "style 'mine': background must be a colour like #2952E3, got '#FFF'",
            "style 'mine': trackWest must be a colour like #2952E3, got 'red'",
            "style 'mine': trackEast must be a colour like #2952E3, got '#12345G'",
        }));
    }

    [Test]
    public void An_unknown_map_is_refused() =>
        Assert.That(Errors(Ok with { Map = "grid" }), Does.Contain("style 'mine': unknown map 'grid'; use lines or metro"));

    [Test]
    public void Track_colours_on_lines_are_refused() =>
        Assert.That(Errors(Ok with { TrackWest = "#C2255C" }), Does.Contain("style 'mine': trackWest and trackEast are only for a metro map"));

    [Test]
    public void A_radius_out_of_range_is_refused() {
        Assert.Multiple(() => {
            Assert.That(Errors(Ok with { Radius = 30 }), Does.Contain("style 'mine': radius must be 0 to 20, got 30"));
            Assert.That(Errors(Ok with { Radius = -1 }), Does.Contain("style 'mine': radius must be 0 to 20, got -1"));
        });
    }

    [Test]
    public void A_hard_to_read_accent_is_a_warning() {
        var grey = Ok with { Accent = "#808080" };
        Assert.Multiple(() => {
            Assert.That(Errors(grey), Is.Empty);
            Assert.That(Warnings(grey), Does.Contain("style 'mine': text on the accent is hard to read (4.1 to 1; 4.5 is needed)"));
        });
    }

    [Test]
    public void Built_in_styles_pass_the_checks() {
        var copies = Styles.BuiltIn.Select(s => s with { Id = s.Id + "-copy" }).ToArray();
        Assert.Multiple(() => {
            Assert.That(Errors(copies), Is.Empty);
            Assert.That(Warnings(copies).Where(w => w.StartsWith("style ", StringComparison.Ordinal)), Is.Empty);
        });
    }

    [Test]
    public void A_style_with_no_id_is_refused() {
        Assert.Multiple(() => {
            Assert.That(Errors(Ok with { Id = "" }), Does.Contain("a style needs an id"));
            Assert.That(Errors(Ok with { Id = null! }), Does.Contain("a style needs an id"));
        });
    }

    [Test]
    public void A_hard_to_read_background_is_a_warning() {
        var dark = Ok with { Background = "#333333" };
        Assert.Multiple(() => {
            Assert.That(Errors(dark), Is.Empty);
            Assert.That(Warnings(dark), Does.Contain("style 'mine': text on the background is hard to read (1.3 to 1; 4.5 is needed)"));
        });
    }
}
