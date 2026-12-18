using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Config;
using Serilog.Core;

namespace DCCRailway.Service.Test.Config;

/// <summary>What the checker says about a panel: its grid, its pieces' types, places and fields, and what they name.</summary>
[TestFixture]
public class PanelCheckTests {
    private static string Sample(string name) => Path.Combine(AppContext.BaseDirectory, "Samples", name);

    private static ConnectionPluginRegistry Plugins() {
        var r = new ConnectionPluginRegistry(Logger.None);
        r.Register(typeof(SimulatorFactory));
        return r;
    }

    /// <summary>The demo layout (turnouts t1 and t2, blocks A to E, signals such as A-end, routes A-to-B and A-to-C) with these panels.</summary>
    private static RailwayConfig Demo(params PanelConfig[] panels) => ConfigLoader.Load(Sample("layout-demo")) with { Panels = panels };

    private static PanelConfig Panel(params PieceConfig[] pieces) => new("Yard", 10, 8, pieces);

    private static IEnumerable<(string Text, string? Kind, string? Id)> Errors(RailwayConfig c) =>
        ConfigValidator.Check(c, Plugins()).ErrorItems.Select(e => (e.Text, e.Kind, e.Id));

    private static void Refused(PanelConfig panel, string text) =>
        Assert.That(Errors(Demo(panel)), Does.Contain((text, (string?)"panels", (string?)panel.Id)));

    [Test]
    public void The_demo_passes_the_check() => Assert.That(Errors(Demo()), Is.Empty);

    [Test]
    public void A_panel_with_every_piece_type_is_accepted() {
        var panel = Panel(
            new PieceConfig("straight", 0, 0) { Line = "main-1", Style = "arrow", Block = "A", Color = "#941100", BorderColor = "#000000", EndColor = "#C0C0C0", Hidden = true },
            new PieceConfig("corner", 1, 0) { Rotation = 90, Line = "yard" },
            new PieceConfig("turnout-left", 2, 0) { Rotation = 45, Turnout = "t1", Line = "main-1" },
            new PieceConfig("turnout-right", 3, 0) { Rotation = 315 },
            new PieceConfig("turnout-button", 4, 0) { Turnout = "t2", LitWhen = "thrown", SinglePress = true },
            new PieceConfig("button", 5, 0) { Name = "go", Turnouts = [new PieceTurnoutAction("t1") { WhenOn = "thrown", WhenOff = "closed" }],
                Buttons = [new PieceButtonAction("stop") { WhenOn = "off" }] },
            new PieceConfig("button", 6, 0) { Name = "stop" },
            new PieceConfig("label", 7, 0) { Text = "110", Color = "#FFFFFF", Fill = "#000000", BorderColor = "#000000", Size = 15 },
            new PieceConfig("text", 0, 1) { Width = 6, Text = "Yard", Size = 10, Bold = true, Align = "centre", Wrap = false, Fill = "#00000000" },
            new PieceConfig("rectangle", 0, 2) { Width = 4, Height = 2, Fill = "#C0C0C0", BorderColor = "#000000", BorderWidth = 1, Radius = 2, Layer = 1, Opacity = 0.5 },
            new PieceConfig("circle", 5, 2) { Width = 3, Height = 3, Fill = "#C0C0C0" },
            new PieceConfig("line", 0, 5) { Width = 3, Height = 3, Rotation = 315, Color = "#000000", BorderWidth = 8 },
            new PieceConfig("signal", 8, 0) { Signal = "A-end" },
            new PieceConfig("route", 9, 0) { Route = "A-to-B" },
            new PieceConfig("link", 9, 7) { Panel = "Main" });

        Assert.That(Errors(Demo(panel, new PanelConfig("Main", 4, 4, [new PieceConfig("link", 0, 0) { Panel = "Yard" }]))), Is.Empty);
    }

    [TestCase(0, 8)]
    [TestCase(10, 201)]
    public void Cols_and_rows_outside_1_to_200_are_refused(int cols, int rows) =>
        Refused(new PanelConfig("Yard", cols, rows, []), "panel 'Yard': cols and rows must be 1 to 200");

    [Test]
    public void A_turnout_or_turnout_button_that_names_no_turnout_yet_is_accepted() =>
        Assert.That(Errors(Demo(Panel(new PieceConfig("turnout-left", 0, 0), new PieceConfig("turnout-button", 1, 0) { LitWhen = "normal" }))), Is.Empty);

    [Test]
    public void An_unknown_type_is_refused() =>
        Refused(Panel(new PieceConfig("straight", 0, 0), new PieceConfig("bridge", 1, 1)), "panel 'Yard': piece 2 has an unknown type 'bridge'");

    [TestCase(10, 0, 1, 1)]
    [TestCase(-1, 0, 1, 1)]
    [TestCase(0, 8, 1, 1)]
    [TestCase(8, 0, 3, 1)]
    [TestCase(0, 7, 1, 2)]
    [TestCase(0, 0, 0, 1)]
    public void A_piece_outside_the_grid_is_refused(int col, int row, int width, int height) =>
        Refused(Panel(new PieceConfig("rectangle", col, row) { Width = width, Height = height }), "panel 'Yard': piece 1 (rectangle) is outside the 10 by 8 grid");

    [TestCase(30)]
    [TestCase(360)]
    [TestCase(-45)]
    public void A_rotation_off_the_45_degree_steps_is_refused(int rotation) =>
        Refused(Panel(new PieceConfig("straight", 0, 0) { Rotation = rotation }),
            $"panel 'Yard': piece 1 (straight) rotation must be 0 to 315 in steps of 45, got {rotation}");

    [TestCase("button", "name")]
    [TestCase("label", "text")]
    [TestCase("text", "text")]
    [TestCase("signal", "signal")]
    [TestCase("route", "route")]
    [TestCase("link", "panel")]
    public void A_piece_without_what_it_needs_is_refused(string type, string field) =>
        Refused(Panel(new PieceConfig(type, 0, 0)), $"panel 'Yard': piece 1 ({type}) needs a {field}");

    private static IEnumerable<TestCaseData> Unknowns() {
        yield return new TestCaseData(new PieceConfig("turnout-left", 0, 0) { Turnout = "t9" }, "turnout", "t9").SetName("a turnout");
        yield return new TestCaseData(new PieceConfig("straight", 0, 0) { Block = "Z" }, "block", "Z").SetName("a block");
        yield return new TestCaseData(new PieceConfig("signal", 0, 0) { Signal = "nope" }, "signal", "nope").SetName("a signal");
        yield return new TestCaseData(new PieceConfig("route", 0, 0) { Route = "nope" }, "route", "nope").SetName("a route");
        yield return new TestCaseData(new PieceConfig("link", 0, 0) { Panel = "Elsewhere" }, "panel", "Elsewhere").SetName("a panel");
        yield return new TestCaseData(new PieceConfig("corner", 0, 0) { Line = "branch" }, "line", "branch").SetName("a line");
        yield return new TestCaseData(new PieceConfig("button", 0, 0) { Name = "go", Turnouts = [new PieceTurnoutAction("t9")] }, "turnout", "t9").SetName("a button's turnout");
        yield return new TestCaseData(new PieceConfig("button", 0, 0) { Name = "go", Buttons = [new PieceButtonAction("other")] }, "button", "other").SetName("a button's button");
    }

    [TestCaseSource(nameof(Unknowns))]
    public void A_piece_that_names_what_is_not_there_is_refused(PieceConfig piece, string noun, string id) =>
        Refused(Panel(piece), $"panel 'Yard': piece 1 ({piece.Type}) names unknown {noun} '{id}'");

    private static IEnumerable<TestCaseData> BadChoices() {
        yield return new TestCaseData(new PieceConfig("straight", 0, 0) { Style = "viaduct" }, "style", "arrow, terminator, platform, bridge, tunnel", "viaduct").SetName("a track style");
        yield return new TestCaseData(new PieceConfig("turnout-button", 0, 0) { Turnout = "t1", LitWhen = "closed" }, "litWhen", "normal, thrown", "closed").SetName("litWhen");
        yield return new TestCaseData(new PieceConfig("text", 0, 0) { Text = "x", Align = "center" }, "align", "left, centre, right", "center").SetName("align");
        yield return new TestCaseData(new PieceConfig("button", 0, 0) { Name = "go", Turnouts = [new PieceTurnoutAction("t1") { WhenOn = "normal" }] },
            "whenOn", "closed, thrown", "normal").SetName("a turnout action");
        yield return new TestCaseData(new PieceConfig("button", 0, 0) { Name = "go", Buttons = [new PieceButtonAction("go") { WhenOff = "dim" }] },
            "whenOff", "on, off", "dim").SetName("a button action");
    }

    [TestCaseSource(nameof(BadChoices))]
    public void A_value_outside_its_choices_is_refused(PieceConfig piece, string field, string values, string value) =>
        Refused(Panel(piece), $"panel 'Yard': piece 1 ({piece.Type}) {field} must be one of {values}, got '{value}'");

    [Test]
    public void A_colour_that_is_not_hex_is_refused() =>
        Refused(Panel(new PieceConfig("label", 0, 0) { Text = "1", Fill = "black" }), "panel 'Yard': piece 1 (label) colour 'black' is not #RRGGBB or #RRGGBBAA");

    [Test]
    public void An_opacity_outside_0_to_1_is_refused() =>
        Refused(Panel(new PieceConfig("circle", 0, 0) { Opacity = 1.5 }), "panel 'Yard': piece 1 (circle) opacity must be 0 to 1, got 1.5");

    [Test]
    public void Two_buttons_with_one_name_are_refused() =>
        Refused(Panel(new PieceConfig("button", 0, 0) { Name = "go" }, new PieceConfig("button", 1, 0) { Name = "go" }), "panel 'Yard': two buttons are named 'go'");

    [Test]
    public void Two_panels_whose_ids_give_one_file_are_refused() =>
        Assert.That(Errors(Demo(new PanelConfig("Chelsea Yard", 4, 4, []), new PanelConfig("chelsea-yard", 4, 4, []))),
            Does.Contain(("panels 'Chelsea Yard' and 'chelsea-yard' would share the file panels/chelsea-yard.json", (string?)"panels", (string?)"chelsea-yard")));

    [Test]
    public void An_id_that_gives_no_file_name_is_refused() =>
        Refused(new PanelConfig("!!!", 4, 4, []), "panel '!!!': its id gives no file name; use letters or digits");

    [Test]
    public void Two_panels_with_one_id_are_refused() =>
        Assert.That(Errors(Demo(new PanelConfig("Yard", 4, 4, []), new PanelConfig("Yard", 4, 4, []))),
            Does.Contain(("duplicate panel 'Yard'", (string?)"panels", (string?)"Yard")));
}
