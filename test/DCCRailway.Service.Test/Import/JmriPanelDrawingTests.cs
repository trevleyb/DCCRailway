using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Import;
using Serilog.Core;

namespace DCCRailway.Service.Test.Import;

/// <summary><see cref="JmriPanelImporter"/> over Trevor's JMRI 5.11 <c>panel.xml</c>: its Layout Editor drawing as a panel.</summary>
[TestFixture]
public class JmriPanelDrawingTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private static string Sample(string name) => Path.Combine(AppContext.BaseDirectory, "Samples", name);

    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "fixtures", name);

    private static RailwayConfig Demo() => ConfigLoader.Load(Sample("layout-demo"));

    private static ImportProposal Propose(RailwayConfig? config = null) {
        using var file = File.OpenRead(Fixture("jmri-panel.xml"));
        return new JmriPanelImporter().Propose(file, config ?? Demo(), "sim");
    }

    private static ImportProposal Propose(string text) =>
        new JmriPanelImporter().Propose(new MemoryStream(Encoding.UTF8.GetBytes(text)), Demo(), "sim");

    private static T Item<T>(ImportProposal proposal, string id) =>
        proposal.Items.Single(i => i.Id == id).Item.Deserialize<T>(ApiJson.Options)!;

    private static XElement FixtureXml() => XDocument.Load(Fixture("jmri-panel.xml")).Root!;

    private string _folder = "";

    [SetUp]
    public void CopyDemo() {
        _folder = Path.Combine(Path.GetTempPath(), $"dcc-jmri-drawing-{Guid.NewGuid():N}");
        CopyFolder(Sample("layout-demo"), _folder);
    }

    [TearDown]
    public void RemoveDemo() {
        try { Directory.Delete(_folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static void CopyFolder(string from, string to) {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        foreach (var dir in Directory.GetDirectories(from)) CopyFolder(dir, Path.Combine(to, Path.GetFileName(dir)));
    }

    private async Task<ConfigStore> OpenDemoAsync() {
        var registry = new ConnectionPluginRegistry(Logger.None);
        registry.Register(typeof(SimulatorFactory));
        return await ConfigStore.OpenAsync(_folder, registry, Logger.None).WaitAsync(Wait);
    }

    private static Task<EditResult> ApplyAsync(ConfigStore store, IEnumerable<ImportItem> items) =>
        store.EditAsync([.. items.Select(i => i.Edit().ToEdit())], CancellationToken.None).WaitAsync(Wait);

    private const string Drawing = "Chelsea and Balmain Railroad";

    private static PanelConfig Panel(ImportProposal p) => Item<PanelConfig>(p, Drawing);

    private static IEnumerable<PieceConfig> TurnoutPieces(PanelConfig panel) =>
        panel.Pieces.Where(x => x.Type is PieceTypes.TurnoutLeft or PieceTypes.TurnoutRight);

    [Test]
    public void The_drawing_becomes_one_panel() {
        var le = FixtureXml().Element("LayoutEditor")!;
        double Max(string axis) {
            var values = new List<double>();
            foreach (var p in le.Elements("positionablepoint")) values.Add((double)p.Attribute(axis)!);
            foreach (var l in le.Elements("positionablelabel")) values.Add((double)l.Attribute(axis)!);
            foreach (var t in le.Elements("layoutturnout")) {
                foreach (var k in new[] { "cen", "a", "b", "c", "d" }) if (t.Attribute(axis + k) is { } v) values.Add((double)v);
            }
            return values.Max();
        }
        var p = Propose();
        Assert.That(p.Items.Where(i => i.Kind == ConfigKind.Panels).Select(i => i.Id), Is.EqualTo(new[] { Drawing }));
        var panel = Panel(p);
        double Min(string axis) {
            var values = new List<double>();
            foreach (var p in le.Elements("positionablepoint")) values.Add((double)p.Attribute(axis)!);
            foreach (var l in le.Elements("positionablelabel")) values.Add((double)l.Attribute(axis)!);
            foreach (var t in le.Elements("layoutturnout")) {
                foreach (var k in new[] { "cen", "a", "b", "c", "d" }) if (t.Attribute(axis + k) is { } v) values.Add((double)v);
            }
            return values.Min();
        }
        int Span(string axis) => (int)Math.Round(Max(axis) / 10) - (int)Math.Floor(Min(axis) / 10) + 2;
        Assert.That((panel.Cols, panel.Rows), Is.EqualTo((Span("x"), Span("y"))));
        Assert.That(panel.Cols, Is.LessThanOrEqualTo(PanelConfig.MaxSize));
        Assert.That(panel.Rows, Is.LessThanOrEqualTo(PanelConfig.MaxSize));
    }

    [Test]
    public void Every_imported_turnout_the_drawing_shows_is_on_a_turnout_piece() {
        var root = FixtureXml();
        var byUser = root.Element("turnouts")!.Elements("turnout")
            .ToDictionary(t => t.Element("userName")!.Value.Trim(), t => t.Element("systemName")!.Value);
        var shown = root.Element("LayoutEditor")!.Elements("layoutturnout")
            .Select(t => (string?)t.Attribute("turnoutname")).OfType<string>().Select(n => byUser[n.Trim()]).ToHashSet();
        Assert.That(shown, Has.Count.EqualTo(54));
        Assert.That(TurnoutPieces(Panel(Propose())).Select(x => x.Turnout).OfType<string>().ToHashSet(), Is.EquivalentTo(shown));
    }

    [Test]
    public void Mainline_track_names_the_main_line_and_it_is_offered() {
        var p = Propose();
        Assert.That(Panel(p).Pieces.Any(x => x.Line == "main"), Is.True);
        Assert.That(p.Items.Single(i => i.Kind == ConfigKind.Lines && i.Id == "main").Change, Is.EqualTo(ImportChange.New));
    }

    [Test]
    public void Track_paints_its_block() => Assert.That(Panel(Propose()).Pieces.Any(x => x.Block == "IBB01"), Is.True);

    [Test]
    public void Labels_become_text() =>
        Assert.That(Panel(Propose()).Pieces.Any(x => x.Type == PieceTypes.Text && x.Text == "Chelsea Yard"), Is.True);

    [TestCase("55 sensoricon items")]
    [TestCase("91 signalmasticon items")]
    [TestCase("4 layoutShape items")]
    [TestCase("1 layoutturntable items")]
    public void What_is_not_drawn_is_said(string start) =>
        Assert.That(Propose().Notices.Count(n => n.Text.StartsWith(start, StringComparison.Ordinal)), Is.EqualTo(1));

    [Test]
    public void The_whole_layout_is_proposed() =>
        Assert.That(Propose().Notices.Single(n => n.Text.EndsWith(JmriPanelImporter.WholeLayoutNotice, StringComparison.Ordinal)).Ids,
            Is.EqualTo(new[] { Drawing }));

    [Test]
    public async Task The_whole_proposal_passes_the_checker() {
        await using var store = await OpenDemoAsync();
        var result = await ApplyAsync(store, Propose(store.Config).Items);
        Assert.That(result.Applied, Is.True, string.Join("; ", result.Errors));
    }

    [Test]
    public void A_file_without_a_drawing_proposes_no_panel() {
        var p = Propose("<layout-config><turnouts><turnout><systemName>NT1</systemName></turnout></turnouts></layout-config>");
        Assert.That(p.Items.Any(i => i.Kind is ConfigKind.Panels or ConfigKind.Lines), Is.False);
        Assert.That(p.Items.Single().Id, Is.EqualTo("NT1"));
    }

    [Test]
    public void A_large_drawing_uses_bigger_squares_to_fit() {
        var p = Propose("<layout-config><LayoutEditor name=\"Big\" gridSize=\"10\">" +
                        "<positionablepoint ident=\"A1\" type=\"END_BUMPER\" x=\"0\" y=\"10\" connect1name=\"T1\"/>" +
                        "<positionablepoint ident=\"A2\" type=\"END_BUMPER\" x=\"3000\" y=\"10\" connect1name=\"T1\"/>" +
                        "<tracksegment ident=\"T1\" connect1name=\"A1\" type1=\"POS_POINT\" connect2name=\"A2\" type2=\"POS_POINT\" mainline=\"no\"/>" +
                        "</LayoutEditor></layout-config>");
        var panel = Item<PanelConfig>(p, "Big");
        Assert.That(panel.Cols, Is.LessThanOrEqualTo(PanelConfig.MaxSize));
        Assert.That(panel.Pieces, Is.Not.Empty);
        Assert.That(panel.Pieces.All(x => x.Col < panel.Cols && x.Row < panel.Rows), Is.True);
    }

    [Test]
    public async Task A_re_import_proposes_no_panel_change() {
        await using var store = await OpenDemoAsync();
        var applied = await ApplyAsync(store, Propose(store.Config).Items);
        Assert.That(applied.Applied, Is.True, string.Join("; ", applied.Errors));
        Assert.That(Propose(store.Config).Items.Where(i => i.Kind is ConfigKind.Panels or ConfigKind.Lines), Is.Empty);
    }

    private static string Line(double x1, double x2, string gridSize = "10") =>
        $"<layout-config><LayoutEditor name=\"Odd\" gridSize=\"{gridSize}\">" +
        $"<positionablepoint ident=\"A1\" type=\"END_BUMPER\" x=\"{x1.ToString(System.Globalization.CultureInfo.InvariantCulture)}\" y=\"10\" connect1name=\"T1\"/>" +
        $"<positionablepoint ident=\"A2\" type=\"END_BUMPER\" x=\"{x2.ToString(System.Globalization.CultureInfo.InvariantCulture)}\" y=\"10\" connect1name=\"T1\"/>" +
        "<tracksegment ident=\"T1\" connect1name=\"A1\" type1=\"POS_POINT\" connect2name=\"A2\" type2=\"POS_POINT\" mainline=\"no\"/>" +
        "</LayoutEditor></layout-config>";

    [Test]
    public void A_drawing_at_negative_coordinates_is_drawn_from_its_own_corner() {
        var panel = Item<PanelConfig>(Propose(Line(-300, -100)), "Odd");
        Assert.That(panel.Cols, Is.InRange(21, 24));
        Assert.That(panel.Pieces.Select(x => x.Col).Distinct().Count(), Is.EqualTo(21));
    }

    [Test]
    public void A_drawing_far_from_the_corner_does_not_waste_squares() =>
        Assert.That(Item<PanelConfig>(Propose(Line(1500, 1600)), "Odd").Cols, Is.LessThanOrEqualTo(14));

    [TestCase(0, 1e15, "10")]
    [TestCase(0, 100, "1e-9")]
    public void A_drawing_with_absurd_numbers_is_left_out_with_a_notice_not_an_error(double x1, double x2, string grid) {
        ImportProposal p = null!;
        Assert.That(() => p = Propose(Line(x1, x2, grid)), Throws.Nothing);
        var kept = p.Items.Where(i => i.Kind == ConfigKind.Panels).Select(i => i.Item.Deserialize<PanelConfig>(ApiJson.Options)!).ToList();
        Assert.That(kept.All(x => x.Cols <= PanelConfig.MaxSize && x.Rows <= PanelConfig.MaxSize), Is.True);
        if (kept.Count == 0) Assert.That(p.Notices.Any(n => n.Text.StartsWith("panel 'Odd' left out", StringComparison.Ordinal)), Is.True);
    }

    [Test]
    public void Curves_are_drawn_curved_and_not_said() =>
        Assert.That(Propose().Notices.Where(n => n.Text.Contains("curves", StringComparison.Ordinal)), Is.Empty);

    private const string Turnouts = "<turnouts><turnout><systemName>NT1</systemName></turnout><turnout><systemName>NT2</systemName></turnout></turnouts>";

    private static PieceConfig PieceAt(ImportProposal p, string panel, string type) =>
        Item<PanelConfig>(p, panel).Pieces.Single(x => x.Type == type);

    [Test]
    public void A_wye_is_a_wye() {
        var p = Propose("<layout-config>" + Turnouts + "<LayoutEditor name=\"Wye\" gridSize=\"10\">" +
                        "<layoutturnout ident=\"TO1\" type=\"WYE_TURNOUT\" turnoutname=\"NT1\" xcen=\"50\" ycen=\"40\" xa=\"30\" ya=\"40\" xb=\"70\" yb=\"30\" xc=\"70\" yc=\"50\"/>" +
                        "</LayoutEditor></layout-config>");
        var wye = PieceAt(p, "Wye", PieceTypes.Wye);
        Assert.That((wye.Turnout, wye.Rotation), Is.EqualTo(("NT1", (int?)null)));
    }

    [Test]
    public void A_double_slip_is_one_slip_with_two_turnouts() {
        // A west, B south-west; C and D are their opposites through the centre (east, north-east).
        var p = Propose("<layout-config>" + Turnouts + "<LayoutEditor name=\"Slip\" gridSize=\"10\">" +
                        "<layoutSlip ident=\"SL1\" class=\"x\" slipType=\"DOUBLE_SLIP\" xcen=\"50\" ycen=\"40\" xa=\"30\" ya=\"40\" xb=\"30\" yb=\"60\">" +
                        "<turnout>NT1</turnout><turnoutB>NT2</turnoutB></layoutSlip>" +
                        "</LayoutEditor></layout-config>");
        var slip = PieceAt(p, "Slip", PieceTypes.Slip);
        Assert.Multiple(() => {
            Assert.That((slip.Turnout, slip.Turnout2, slip.Double), Is.EqualTo(("NT1", "NT2", (bool?)true)));
            Assert.That(p.Notices.Where(n => n.Text.Contains("layoutSlip", StringComparison.Ordinal)), Is.Empty);
        });
    }

    [Test]
    public void Two_turnouts_on_one_square_are_said() {
        var p = Propose("<layout-config><turnouts><turnout><systemName>NT1</systemName></turnout><turnout><systemName>NT2</systemName></turnout></turnouts>" +
                        "<LayoutEditor name=\"Crowd\" gridSize=\"10\">" +
                        "<layoutturnout ident=\"TO1\" type=\"RH_TURNOUT\" turnoutname=\"NT1\" xcen=\"50\" ycen=\"40\" xa=\"30\" ya=\"40\" xb=\"70\" yb=\"40\" xc=\"70\" yc=\"50\"/>" +
                        "<layoutturnout ident=\"TO2\" type=\"RH_TURNOUT\" turnoutname=\"NT2\" xcen=\"54\" ycen=\"40\" xa=\"34\" ya=\"40\" xb=\"74\" yb=\"40\" xc=\"74\" yc=\"50\"/>" +
                        "</LayoutEditor></layout-config>");
        Assert.That(p.Notices.Count(n => n.Text.StartsWith("1 turnouts on panel 'Crowd' share a square with another", StringComparison.Ordinal)), Is.EqualTo(1));
    }

    // ---- deferred minors of the 7C review

    [Test]
    public void Two_drawings_with_one_panel_file_propose_the_first_and_skip_the_second() {
        var p = Propose(Line(0, 100).Replace("</layout-config>", "") + Line(0, 100).Replace("<layout-config>", "").Replace("name=\"Odd\"", "name=\"odd!\""));

        Assert.That(p.Items.Count(i => i.Kind == ConfigKind.Panels), Is.EqualTo(1));
        Assert.That(p.Skipped.Single(s => s.Kind == ConfigKind.Panels).Id, Is.EqualTo("odd!"));
    }

    [Test]
    public void A_drawing_whose_name_makes_no_file_is_skipped() {
        var p = Propose(Line(0, 100).Replace("name=\"Odd\"", "name=\"!!\""));

        Assert.That(p.Items.Any(i => i.Kind == ConfigKind.Panels), Is.False);
        Assert.That(p.Skipped.Single(s => s.Kind == ConfigKind.Panels).Reason, Is.EqualTo(JmriPanelImporter.NoFileNameReason));
    }

    [Test]
    public void A_label_size_of_zero_or_less_is_not_kept() {
        var p = Propose(Line(0, 100).Replace("</LayoutEditor>", "<positionablelabel text=\"Yard\" x=\"20\" y=\"30\" size=\"0\"/></LayoutEditor>"));

        var label = Item<PanelConfig>(p, "Odd").Pieces.Single(x => x.Text == "Yard");
        Assert.That(label.Size, Is.Null);
    }

    [Test]
    public void Dropped_references_count_each_missing_item_once() {
        var p = Propose("<layout-config><LayoutEditor name=\"Odd\" gridSize=\"10\">" +
                        "<positionablepoint ident=\"A1\" type=\"END_BUMPER\" x=\"0\" y=\"10\" connect1name=\"T1\"/>" +
                        "<positionablepoint ident=\"A2\" type=\"ANCHOR\" x=\"50\" y=\"10\" connect1name=\"T1\" connect2name=\"T2\"/>" +
                        "<positionablepoint ident=\"A3\" type=\"END_BUMPER\" x=\"100\" y=\"10\" connect1name=\"T2\"/>" +
                        "<tracksegment ident=\"T1\" blockname=\"Gone\" connect1name=\"A1\" type1=\"POS_POINT\" connect2name=\"A2\" type2=\"POS_POINT\" mainline=\"no\"/>" +
                        "<tracksegment ident=\"T2\" blockname=\"Gone\" connect1name=\"A2\" type1=\"POS_POINT\" connect2name=\"A3\" type2=\"POS_POINT\" mainline=\"no\"/>" +
                        "</LayoutEditor></layout-config>");

        Assert.That(p.Notices.Select(n => n.Text), Does.Contain("1 turnouts, blocks or buttons on panel 'Odd' are not imported: the references to them were dropped"));
    }
}
