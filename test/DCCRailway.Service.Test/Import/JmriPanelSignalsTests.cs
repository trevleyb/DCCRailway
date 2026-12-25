using System.IO.Compression;
using System.Text;
using System.Text.Json;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Import;

namespace DCCRailway.Service.Test.Import;

/// <summary>
/// <see cref="JmriPanelImporter"/>'s signal masts over Trevor's panel file: each mast a signal with its heads, each mast type of
/// its signal system a signal system, from the system's appearance files when they come with it (a zip), else a basic Stop,
/// Approach and Clear. The appearance files here are made up for the tests, in JMRI's format.
/// </summary>
[TestFixture]
public class JmriPanelSignalsTests {
    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "fixtures", name);

    private static RailwayConfig Demo() => ConfigLoader.Load(Path.Combine(AppContext.BaseDirectory, "Samples", "layout-demo"));

    private static ImportProposal Propose(byte[] file) => new JmriPanelImporter().Propose(new MemoryStream(file), Demo(), "sim");

    private static ImportProposal Panel() => Propose(File.ReadAllBytes(Fixture("jmri-panel.xml")));

    private static T Item<T>(ImportProposal proposal, string id) =>
        proposal.Items.Single(i => i.Id == id).Item.Deserialize<T>(ApiJson.Options)!;

    private const string Double = """
        <appearancetable><name>Made-up double</name><appearances>
          <appearance><aspectname>Stop</aspectname><show>red</show><show>red</show></appearance>
          <appearance><aspectname>Clear</aspectname><show>green</show><show>red</show></appearance>
          <appearance><aspectname>Diverging Clear</aspectname><show>red</show><show>green</show></appearance>
          <appearance><aspectname>Medium Clear</aspectname><show>flashgreen</show><show>red</show></appearance>
          <appearance><aspectname>Unlit</aspectname><show>dark</show><show>dark</show></appearance>
        </appearances></appearancetable>
        """;

    private const string Dwarf = """
        <appearancetable><name>Made-up dwarf</name><appearances>
          <appearance><aspectname>Stop</aspectname><show>red</show></appearance>
          <appearance><aspectname>Approach</aspectname><show>yellow</show></appearance>
          <appearance><aspectname>Restricting</aspectname><show>flashred</show></appearance>
        </appearances></appearancetable>
        """;

    /// <summary>A zip of the panel file and <paramref name="files"/> (path → text), as the Import page sends them.</summary>
    private static byte[] Zip(params (string Path, string Text)[] files) {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, true)) {
            var panel = zip.CreateEntry("Chelsea_and_Balmain.jmri/panel.xml");
            using (var s = panel.Open()) s.Write(File.ReadAllBytes(Fixture("jmri-panel.xml")));
            foreach (var (path, text) in files) {
                using var w = new StreamWriter(zip.CreateEntry(path).Open(), Encoding.UTF8);
                w.Write(text);
            }
        }
        return buffer.ToArray();
    }

    [Test]
    public void Every_mast_becomes_a_signal_and_none_is_skipped() {
        var p = Panel();
        Assert.Multiple(() => {
            Assert.That(p.Items.Count(i => i.Kind == ConfigKind.Signals), Is.EqualTo(93));
            Assert.That(p.Skipped.Where(s => s.Kind == ConfigKind.Signals), Is.Empty);
            Assert.That(p.Items.Where(i => i.Kind == ConfigKind.SignalSystems).Select(i => i.Id),
                Is.EquivalentTo(new[] { "chelsea-and-balmain-single", "chelsea-and-balmain-double", "chelsea-and-balmain-dwarf", "chelsea-and-balmain-virtual" }));
        });
    }

    [Test]
    public void A_mast_of_dcc_heads_sends_each_heads_own_number_for_its_colour() {
        var m = Item<MastConfig>(Panel(), "SM101");
        Assert.Multiple(() => {
            Assert.That((m.System, m.Name, m.Note), Is.EqualTo(("chelsea-and-balmain-double", "SM101", "Chelsea Yard - West - Mainline West - Eastbound")));
            Assert.That(m.Heads.Select(h => (h.Name, h.Driver, h.Connection, h.Address)),
                Is.EqualTo(new[] { ("upper", "aspect-decoder", "sim", (int?)301), ("lower", "aspect-decoder", "sim", (int?)302) }));
            // Basic aspects: Clear is green over red; the file's heads send 2 for green and 0 for red.
            Assert.That(m.Heads[0].Aspects!["Clear"], Is.EqualTo(2));
            Assert.That(m.Heads[1].Aspects!["Clear"], Is.EqualTo(0));
            Assert.That(m.Heads[0].Aspects!["Approach"], Is.EqualTo(1));
        });
    }

    [Test]
    public void Without_the_signal_systems_files_it_says_how_to_add_them() =>
        Assert.That(Panel().Notices.Select(n => n.Text),
            Has.Some.StartsWith("93 signals have a basic Stop, Approach and Clear").And.Some.Contains("resources/signals/ChelseaAndBalmain"));

    [Test]
    public void With_the_appearance_files_each_mast_type_has_the_systems_own_aspects() {
        var p = Propose(Zip(("Chelsea_and_Balmain.jmri/resources/signals/ChelseaAndBalmain/appearance-double.xml", Double)));
        var m = Item<MastConfig>(p, "SM101");
        var system = Item<SignalSystemConfig>(p, "chelsea-and-balmain-double");
        Assert.Multiple(() => {
            Assert.That(system.Aspects.Keys, Is.EquivalentTo(new[] { "Stop", "Clear", "Diverging Clear", "Medium Clear", "Unlit" }));
            Assert.That(m.Heads[0].Aspects, Is.EquivalentTo(new Dictionary<string, int> { ["Stop"] = 0, ["Clear"] = 2, ["Diverging Clear"] = 0, ["Medium Clear"] = 5, ["Unlit"] = 31 }));
            Assert.That(m.Heads[1].Aspects!["Diverging Clear"], Is.EqualTo(2));
            Assert.That(p.Notices.Select(n => n.Text), Has.Some.StartsWith("61 signals have a basic Stop"), "the other types still have the basic aspects");
        });
    }

    [Test]
    public void Appearance_files_picked_on_their_own_count_for_the_files_system() {
        var p = Propose(Zip(("appearance-double.xml", Double)));
        Assert.That(Item<SignalSystemConfig>(p, "chelsea-and-balmain-double").Aspects.Keys, Does.Contain("Diverging Clear"));
    }

    [Test]
    public void A_double_turnout_head_lights_its_two_turnouts_as_lamps_which_are_no_longer_turnouts() {
        var p = Panel();
        var m = Item<MastConfig>(p, "SM401");
        Assert.Multiple(() => {
            Assert.That(m.System, Is.EqualTo("chelsea-and-balmain-dwarf"));
            Assert.That(m.Heads.Single().Driver, Is.EqualTo("lamp-outputs"));
            Assert.That(m.Heads.Single().Lamps, Is.EquivalentTo(new Dictionary<string, int> { ["green"] = 408, ["red"] = 407 }));
            Assert.That(p.Items.Where(i => i.Kind == ConfigKind.Turnouts).Select(i => i.Id), Does.Not.Contain("NT408").And.Not.Contain("NT407"));
            Assert.That(p.Skipped.Single(s => s.Id == "NT408").Reason, Is.EqualTo(JmriPanelImporter.LampTurnoutReason));
            Assert.That(p.Notices.Select(n => n.Text), Has.None.Contains("look like signal lamps"), "the lamps are signals already");
        });
    }

    [Test]
    public void A_lamp_head_shows_yellow_with_both_lamps_and_flashes_them_for_a_flashing_colour() {
        var p = Propose(Zip(("appearance-dwarf.xml", Dwarf)));
        var aspects = Item<SignalSystemConfig>(p, "chelsea-and-balmain-dwarf").Aspects;
        Assert.Multiple(() => {
            Assert.That(aspects["Approach"]["main"], Is.EquivalentTo(new Dictionary<string, string> { ["green"] = "on", ["red"] = "on" }));
            Assert.That(aspects["Stop"]["main"], Is.EquivalentTo(new Dictionary<string, string> { ["green"] = "off", ["red"] = "on" }));
            Assert.That(aspects["Restricting"]["main"], Is.EquivalentTo(new Dictionary<string, string> { ["green"] = "off", ["red"] = "flash" }));
        });
    }

    [Test]
    public void A_virtual_mast_has_no_heads() {
        var m = Item<MastConfig>(Panel(), "VM001");
        Assert.That((m.System, m.Heads.Count, m.Note), Is.EqualTo(("chelsea-and-balmain-virtual", 0, "Virtual : Engine House")));
    }

    [Test]
    public void Signal_mast_logic_is_not_imported_and_says_so() =>
        Assert.That(Panel().Notices.Select(n => n.Text), Does.Contain("80 signal mast logics are not imported: a signal's aspect is not set from the blocks ahead"));

    [Test]
    public void A_mast_whose_head_is_not_in_the_file_is_skipped_saying_why() {
        var text = File.ReadAllText(Fixture("jmri-panel.xml")).Replace("<systemName>IF$shsm:ChelseaAndBalmain:double(SM101A)(SM101B)</systemName>",
            "<systemName>IF$shsm:ChelseaAndBalmain:double(SM101A)(NOPE)</systemName>");
        var p = Propose(Encoding.UTF8.GetBytes(text));
        Assert.That(p.Skipped.Single(s => s.Kind == ConfigKind.Signals).Reason, Is.EqualTo("its head NOPE is not in the file"));
    }

    [Test]
    public void A_head_without_a_number_for_a_colour_it_must_show_skips_its_mast() {
        var text = File.ReadAllText(Fixture("jmri-panel.xml"));
        var at = text.IndexOf("<systemName>NH$301</systemName>", StringComparison.Ordinal);
        var green = text.IndexOf("<aspect defines=\"SignalHeadStateGreen\">", at, StringComparison.Ordinal);
        var end = text.IndexOf("</aspect>", green, StringComparison.Ordinal) + "</aspect>".Length;
        var p = Propose(Encoding.UTF8.GetBytes(text.Remove(green, end - green)));
        Assert.That(p.Skipped.Single(s => s.Kind == ConfigKind.Signals).Reason, Is.EqualTo("its head SM101A has no aspect number for green"));
    }

    [Test]
    public void A_zip_without_a_panel_file_is_refused() {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, true)) {
            using var w = new StreamWriter(zip.CreateEntry("appearance-double.xml").Open());
            w.Write(Double);
        }
        Assert.That(() => Propose(buffer.ToArray()), Throws.TypeOf<ImportFormatException>().With.Message.Contains("no panel file"));
    }

    [Test]
    public void Importing_the_same_file_again_changes_no_signal() {
        var first = Panel();
        var c = Demo();
        c = c with {
            SignalSystems = [.. c.SignalSystems, .. first.Items.Where(i => i.Kind == ConfigKind.SignalSystems).Select(i => i.Item.Deserialize<SignalSystemConfig>(ApiJson.Options)!)],
            Signals = [.. c.Signals, .. first.Items.Where(i => i.Kind == ConfigKind.Signals).Select(i => i.Item.Deserialize<MastConfig>(ApiJson.Options)!)]
        };
        var again = new JmriPanelImporter().Propose(File.OpenRead(Fixture("jmri-panel.xml")), c, "sim");
        Assert.That(again.Items.Where(i => i.Kind is ConfigKind.Signals or ConfigKind.SignalSystems), Is.Empty);
    }
}
