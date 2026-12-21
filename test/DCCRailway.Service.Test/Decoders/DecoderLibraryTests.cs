using System.Diagnostics;
using DCCRailway.Service.Api;
using DCCRailway.Service.Decoders;

namespace DCCRailway.Service.Test.Decoders;

/// <summary>The user's JMRI decoder folder read into plain-language settings (fixtures written in JMRI's format for these tests).</summary>
[TestFixture]
public class DecoderLibraryTests {
    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "fixtures", "jmri", "xml", "decoders");

    private static DecoderLibrary Library() => new(Folder);

    private static DecoderDefinition S1() => Library().Definition("Test_Works_Sounder:S1");

    [Test]
    public void The_folder_lists_every_model() {
        var reply = Library().List();

        Assert.That(reply.Problem, Is.Null);
        Assert.That(reply.Decoders.Select(d => d.Id), Is.EqualTo(new[] { "Test_Works_Lights:L1", "Test_Works_Sounder:S1", "Test_Works_Sounder:S2" }));
        Assert.That(reply.Decoders.Select(d => (d.Manufacturer, d.ManufacturerId)), Has.All.EqualTo(("Test Works", (int?)77)));
        var s1 = reply.Decoders.Single(d => d.Model == "S1");
        Assert.That((s1.Family, s1.LowVersion, s1.HighVersion), Is.EqualTo(("Sounder", (int?)10, (int?)12)));
    }

    [Test]
    public void Includes_are_read_from_the_folder_in_place() {
        var settings = S1().Settings;

        Assert.That(settings.Take(3).Select(s => (s.Label, s.Kind, string.Join(",", s.Cvs))), Is.EqualTo(new[] {
            ("Short address", DecoderSetting.ShortAddress, "1"),
            ("Long address", DecoderSetting.LongAddress, "17,18"),
            ("Which address", DecoderSetting.Choice, "29")
        }));
        Assert.That(settings.Select(s => s.Cvs[0]), Is.EqualTo(new[] { 1, 17, 29, 2, 3, 4, 9, 49, 61, 51 }));
        var accel = settings.Single(s => s.Item == "Accel");
        Assert.That((accel.Max, accel.Default, accel.Comment), Is.EqualTo((254, (int?)0, "0 is none; higher is slower")));
        Assert.That(settings.Single(s => s.Item == "Decel").Comment, Is.EqualTo("0 is none"), "the comment attribute when there is no element");
    }

    [Test]
    public void Each_kind_has_its_range() {
        var settings = S1().Settings.ToDictionary(s => s.Item);

        Assert.Multiple(() => {
            Assert.That((settings["Short Address"].Min, settings["Short Address"].Max), Is.EqualTo((1, 127)));
            Assert.That((settings["Long Address"].Min, settings["Long Address"].Max), Is.EqualTo((1, 10239)));
            Assert.That((settings["Vstart"].Min, settings["Vstart"].Max), Is.EqualTo((0, 255)));
            Assert.That(settings["Motor frequency"].Kind, Is.EqualTo(DecoderSetting.Hex));
            Assert.That((settings["Address Format"].Mask, settings["Address Format"].Max), Is.EqualTo(("XXVXXXXX", 1)));
            var split = settings["Sound base"];
            Assert.That((split.Kind, split.Cvs, split.HighMask, split.Max), Is.EqualTo((DecoderSetting.Split, (IReadOnlyList<int>)[61, 62], "XXXXXVVV", 2047)));
        });
    }

    [Test]
    public void A_variable_for_one_model_is_not_offered_for_another() {
        var s1 = S1().Settings.Select(s => s.Cvs[0]).ToList();
        var s2 = Library().Definition("Test_Works_Sounder:S2").Settings.Select(s => s.Cvs[0]).ToList();

        Assert.That((s1.Contains(50), s1.Contains(51)), Is.EqualTo((false, true)));
        Assert.That((s2.Contains(50), s2.Contains(51)), Is.EqualTo((true, false)));
    }

    [Test]
    public void What_cannot_be_shown_is_counted_not_failed() => Assert.That(S1().LeftOut, Is.EqualTo(3));

    [Test]
    public void Choices_take_their_value_or_their_place() {
        var settings = S1().Settings.ToDictionary(s => s.Item);

        Assert.That(settings["Headlight effect"].Choices, Is.EqualTo(new[] { new DecoderChoice(0, "Steady"), new DecoderChoice(4, "Flashing"), new DecoderChoice(8, "Mars light") }));
        Assert.That(settings["Address Format"].Choices, Is.EqualTo(new[] { new DecoderChoice(0, "Use the short address"), new DecoderChoice(1, "Use the long address") }));
    }

    [Test]
    public void An_include_outside_the_folder_is_not_read() =>
        Assert.That(S1().Settings.SelectMany(s => s.Cvs), Has.None.EqualTo(99));

    [Test]
    public void Identify_finds_by_manufacturer_and_version() {
        var library = Library();

        Assert.That(library.Identify(77, 11).Select(d => d.Model), Is.EquivalentTo(new[] { "S1", "S2", "L1" }));
        Assert.That(library.Identify(77, 13).Select(d => d.Model), Is.EqualTo(new[] { "L1" }));
        Assert.That(library.Identify(5, null), Is.Empty);
    }

    [Test]
    public void An_unknown_id_is_said() {
        Assert.Throws<UnknownEntityException>(() => Library().Definition("Nope:X"));
        Assert.Throws<UnknownEntityException>(() => Library().Definition("Test_Works_Sounder:S9"));
        Assert.Throws<UnknownEntityException>(() => Library().Definition("../outside:X"));
    }

    [Test]
    public void No_folder_says_how_to_give_one() {
        Assert.That(DecoderLibrary.Find(Path.Combine(Folder, "not-there")), Is.Null);

        var reply = new DecoderLibrary(null).List();

        Assert.That(reply.Problem, Does.StartWith("no decoder folder"));
        Assert.That(reply.Decoders, Is.Empty);
    }

    [Test]
    public void An_empty_folder_says_so() {
        var empty = Directory.CreateTempSubdirectory("dcc-decoders-").FullName;
        try {
            Assert.That(new DecoderLibrary(empty).List().Problem, Is.EqualTo($"no decoder files in {empty}"));
        } finally {
            Directory.Delete(empty, true);
        }
    }

    [Test]
    public void Every_decoder_in_a_real_jmri_install_reads() {
        var found = DecoderLibrary.Find(null);
        Assume.That(found, Is.Not.Null, "no JMRI install in the usual places");
        var sw = Stopwatch.StartNew();
        var library = new DecoderLibrary(found);

        var decoders = library.List().Decoders;
        var settings = 0;
        foreach (var d in decoders) settings += library.Definition(d.Id).Settings.Count;

        TestContext.Out.WriteLine($"{decoders.Count} decoders, {settings} settings, {sw.Elapsed.TotalSeconds:0.0} s");
        Assert.That(decoders, Has.Count.GreaterThan(500));
        Assert.That(settings, Is.GreaterThan(decoders.Count * 5));
        Assert.That(sw.Elapsed, Is.LessThan(TimeSpan.FromSeconds(60)));
    }
}
