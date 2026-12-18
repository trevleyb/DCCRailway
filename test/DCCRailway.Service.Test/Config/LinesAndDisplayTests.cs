using System.Text.Json;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using Serilog.Core;

namespace DCCRailway.Service.Test.Config;

/// <summary>Lines (<c>lines.json</c>), the display settings in <c>railway.json</c>, <c>showLabel</c> and a block's length.</summary>
[TestFixture]
public class LinesAndDisplayTests {
    private string _folder = "";

    [SetUp]
    public void SetUp() => _folder = Directory.CreateTempSubdirectory("dcc-lines-display-").FullName;

    [TearDown]
    public void TearDown() {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    private static ConnectionPluginRegistry Plugins() {
        var r = new ConnectionPluginRegistry(Logger.None);
        r.Register(typeof(SimulatorFactory));
        return r;
    }

    private static RailwayConfig Layout() => new() {
        Connections = [new ConnectionConfig { Id = "sim", Plugin = "Simulator" }],
        Turnouts = [new TurnoutConfig("t1", "sim", 1)],
        Blocks = [new BlockConfig("b1", [])],
    };

    private void Write(RailwayConfig c) {
        foreach (var (name, content) in ConfigFolder.Serialise(c)) {
            var path = Path.Combine(_folder, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }
    }

    private static IEnumerable<(string Text, string? Kind, string? Id)> Errors(RailwayConfig c) =>
        ConfigValidator.Check(c, Plugins()).ErrorItems.Select(e => (e.Text, e.Kind, e.Id));

    [Test]
    public void A_layout_without_lines_uses_the_three_defaults_and_writes_none_of_them() {
        Write(Layout());

        var loaded = ConfigFolder.Load(_folder);

        Assert.That(loaded.Lines, Is.Empty);
        Assert.That(loaded.EffectiveLines.Select(l => (l.Id, l.Name, l.Color, l.Width)), Is.EqualTo(new[] {
            ("main-1", (string?)"Main line 1", "#2E7D32", 6), ("main-2", "Main line 2", "#1565C0", 6), ("yard", "Yard", "#6D4C41", 4)
        }));
        Assert.That(File.ReadAllText(Path.Combine(_folder, "lines.json")), Does.Not.Contain("main-1"));
    }

    [Test]
    public void Lines_round_trip_through_the_folder() {
        Write(Layout() with { Lines = [new LineConfig("main", "#4F8F00", 6) { Name = "Main line" }] });

        var loaded = ConfigFolder.Load(_folder);

        Assert.That(loaded.Lines.Single(), Is.EqualTo(new LineConfig("main", "#4F8F00", 6) { Name = "Main line" }));
        Assert.That(loaded.EffectiveLines, Is.EqualTo(loaded.Lines));
        Assert.That(Errors(loaded), Is.Empty);
    }

    [TestCase(0)]
    [TestCase(21)]
    public void A_line_width_outside_1_to_20_is_refused(int width) =>
        Assert.That(Errors(Layout() with { Lines = [new LineConfig("main", "#4F8F00", width)] }),
            Does.Contain(($"line 'main': width must be 1 to 20, got {width}", (string?)"lines", (string?)"main")));

    [TestCase("green")]
    [TestCase("#4F8F0")]
    [TestCase("#4F8F00G0")]
    public void A_line_colour_that_is_not_hex_is_refused(string colour) =>
        Assert.That(Errors(Layout() with { Lines = [new LineConfig("main", colour, 6)] }),
            Does.Contain(($"line 'main': colour '{colour}' is not #RRGGBB or #RRGGBBAA", (string?)"lines", (string?)"main")));

    [Test]
    public void A_colour_with_alpha_in_either_case_is_accepted() =>
        Assert.That(Errors(Layout() with { Lines = [new LineConfig("main", "#4f8f00ff", 6)] }), Is.Empty);

    [Test]
    public void Display_round_trips_in_railway_json_and_is_left_out_when_unset() {
        Write(Layout());
        Assert.That(File.ReadAllText(Path.Combine(_folder, "railway.json")), Does.Not.Contain("display"));
        Assert.That(ConfigFolder.Load(_folder).Display, Is.Null);

        var display = new DisplayConfig { OccupiedColor = "#FF2600", RouteStyle = "fill", ShowLabels = false };
        Write(Layout() with { Display = display });

        Assert.That(File.ReadAllText(Path.Combine(_folder, "railway.json")), Does.Contain("\"display\""));
        Assert.That(ConfigFolder.Load(_folder).Display, Is.EqualTo(display));
    }

    [Test]
    public void A_display_with_nothing_set_is_left_out_of_the_file() {
        Write(Layout() with { Display = new DisplayConfig() });

        Assert.That(File.ReadAllText(Path.Combine(_folder, "railway.json")), Does.Not.Contain("display"));
    }

    [Test]
    public void Display_resolves_nulls_to_the_defaults() {
        Assert.That(DisplayConfig.Defaults, Is.EqualTo(new DisplayConfig {
            OccupiedColor = "#D32F2F", OccupiedStyle = "fill", RouteColor = "#FFFFFF", RouteStyle = "centre-line", UnsetLeg = "dim", ShowLabels = true
        }));
        Assert.That(new DisplayConfig { RouteColor = "#FF9300" }.Resolved(), Is.EqualTo(DisplayConfig.Defaults with { RouteColor = "#FF9300" }));
    }

    [TestCase("occupiedStyle", "outline-ish", "fill, outline")]
    [TestCase("routeStyle", "dots", "centre-line, fill")]
    [TestCase("unsetLeg", "flash", "dim, hide, show")]
    public void A_display_value_outside_its_choices_is_refused(string field, string value, string values) {
        var display = field switch {
            "occupiedStyle" => new DisplayConfig { OccupiedStyle = value },
            "routeStyle"    => new DisplayConfig { RouteStyle = value },
            _               => new DisplayConfig { UnsetLeg = value }
        };
        Assert.That(Errors(Layout() with { Display = display }),
            Does.Contain(($"display: {field} must be one of {values}, got '{value}'", (string?)"railway", (string?)null)));
    }

    [Test]
    public void A_display_colour_that_is_not_hex_is_refused() =>
        Assert.That(Errors(Layout() with { Display = new DisplayConfig { RouteColor = "orange" } }),
            Does.Contain(("display: routeColor colour 'orange' is not #RRGGBB or #RRGGBBAA", (string?)"railway", (string?)null)));

    [Test]
    public async Task Set_display_is_an_edit_that_writes_railway_json() {
        Write(Layout());
        await using var store = await ConfigStore.OpenAsync(_folder, Plugins(), Logger.None);

        var set = await store.EditAsync([new ConfigEdit.SetDisplay(JsonSerializer.SerializeToElement(new { occupiedColor = "#FF2600", unsetLeg = "hide" }))],
            CancellationToken.None);

        Assert.That(set.Applied, Is.True, string.Join("; ", set.Errors));
        Assert.That(ConfigFolder.Load(_folder).Display, Is.EqualTo(new DisplayConfig { OccupiedColor = "#FF2600", UnsetLeg = "hide" }));

        var refused = await store.EditAsync([new ConfigEdit.SetDisplay(JsonSerializer.SerializeToElement(new { unsetLeg = "flash" }))], CancellationToken.None);
        Assert.That(refused.Applied, Is.False);
        Assert.That(store.Config.Display!.UnsetLeg, Is.EqualTo("hide"));
    }

    [Test]
    public void Set_display_is_an_api_op() {
        var request = new EditRequest("setDisplay", null, null, JsonSerializer.SerializeToElement(new { showLabels = false }), null);

        Assert.That(request.ToEdit(), Is.TypeOf<ConfigEdit.SetDisplay>());
    }

    [Test]
    public async Task Setting_the_settings_keeps_the_display() {
        Write(Layout() with { Display = new DisplayConfig { OccupiedColor = "#FF2600" } });
        await using var store = await ConfigStore.OpenAsync(_folder, Plugins(), Logger.None);

        var set = await store.EditAsync([new ConfigEdit.SetSettings(JsonSerializer.SerializeToElement(new { name = "Chelsea" }))], CancellationToken.None);

        Assert.That(set.Applied, Is.True, string.Join("; ", set.Errors));
        Assert.That(ConfigFolder.Load(_folder).Display, Is.EqualTo(new DisplayConfig { OccupiedColor = "#FF2600" }));
    }

    [Test]
    public void Show_label_and_length_round_trip() {
        Write(Layout() with {
            Turnouts = [new TurnoutConfig("t1", "sim", 1) { ShowLabel = false }],
            Blocks = [new BlockConfig("b1", []) { ShowLabel = true, Length = 1250.5 }],
        });

        var loaded = ConfigFolder.Load(_folder);

        Assert.That((loaded.Turnouts.Single().ShowLabel, loaded.Blocks.Single().ShowLabel, loaded.Blocks.Single().Length),
            Is.EqualTo(((bool?)false, (bool?)true, (double?)1250.5)));
        Assert.That(File.ReadAllText(Path.Combine(_folder, "turnouts.json")), Does.Contain("\"showLabel\": false"));
        Assert.That(MastShowLabel(), Is.True);
    }

    private static bool MastShowLabel() =>
        typeof(MastConfig).GetProperty(nameof(MastConfig.ShowLabel))?.PropertyType == typeof(bool?);

    [TestCase(0)]
    [TestCase(-3)]
    public void A_block_length_of_0_or_less_is_refused(double length) =>
        Assert.That(Errors(Layout() with { Blocks = [new BlockConfig("b1", []) { Length = length }] }),
            Does.Contain(($"block 'b1': length must be more than 0, got {length}", (string?)"blocks", (string?)"b1")));

    [Test]
    public void Line_is_a_kind_with_the_path_lines() {
        Assert.That(ApiJson.KindPath(ConfigKind.Lines), Is.EqualTo("lines"));
        Assert.That(ConfigKinds.FileName(ConfigKind.Lines), Is.EqualTo("lines.json"));
    }

    [Test]
    public async Task The_snapshot_carries_the_effective_lines_and_the_resolved_display() {
        Write(Layout() with { Display = new DisplayConfig { UnsetLeg = "show" } });
        await using var store = await ConfigStore.OpenAsync(_folder, Plugins(), Logger.None);

        var config = RailwaySnapshots.Of(store).Config;

        Assert.That(config.Lines, Is.EqualTo(LineConfig.Defaults));
        Assert.That(config.Display, Is.EqualTo(DisplayConfig.Defaults with { UnsetLeg = "show" }));
    }
}
