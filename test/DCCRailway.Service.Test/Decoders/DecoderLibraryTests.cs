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
        Assert.That(settings.Select(s => s.Cvs[0]), Is.EqualTo(new[] { 1, 17, 29, 2, 3, 4, 9, 49, 61, 51, 54, 56, 57 }));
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
    public void A_variable_kept_to_a_product_id_or_the_family_follows_it() {
        var s1 = S1().Settings.Select(s => s.Cvs[0]).ToList();
        var s2 = Library().Definition("Test_Works_Sounder:S2").Settings.Select(s => s.Cvs[0]).ToList();

        Assert.That((s1.Contains(52), s1.Contains(53), s1.Contains(54)), Is.EqualTo((false, false, true)));
        Assert.That((s2.Contains(52), s2.Contains(53), s2.Contains(54)), Is.EqualTo((true, true, true)));
    }

    [Test]
    public void Variables_in_a_nested_block_are_read_and_follow_its_models() {
        var s1 = S1().Settings.Select(s => s.Cvs[0]).ToList();
        var s2 = Library().Definition("Test_Works_Sounder:S2").Settings.Select(s => s.Cvs[0]).ToList();

        Assert.That((s1.Contains(55), s1.Contains(56)), Is.EqualTo((false, true)));
        Assert.That((s2.Contains(55), s2.Contains(56)), Is.EqualTo((true, true)));
    }

    [Test]
    public void A_label_attribute_is_the_label() =>
        Assert.That(S1().Settings.Single(s => s.Cvs[0] == 57).Label, Is.EqualTo("Chuffs per wheel turn"));

    [Test]
    public void A_models_own_version_range_overrides_its_familys() {
        var s2 = Library().List().Decoders.Single(d => d.Model == "S2");

        Assert.That((s2.LowVersion, s2.HighVersion), Is.EqualTo(((int?)11, (int?)12)));
        Assert.That(Library().Identify(77, 10).Select(d => d.Model), Is.EquivalentTo(new[] { "S1", "L1" }));
    }

    [Test]
    public void Listing_keeps_no_decoder_file_in_memory_and_reading_keeps_only_includes() {
        var library = Library();
        var sounder = Path.Combine(Folder, "Test_Works_Sounder.xml");
        var lights = Path.Combine(Folder, "Test_Works_Lights.xml");

        library.List();
        Assert.That((DecoderFileReader.IsCached(sounder), DecoderFileReader.IsCached(lights)), Is.EqualTo((false, false)));

        library.Definition("Test_Works_Sounder:S1");
        Assert.That(DecoderFileReader.IsCached(sounder), Is.False);
        Assert.That(DecoderFileReader.IsCached(Path.Combine(Folder, "nmra", "address.xml")), Is.True);
    }

    [Test]
    public void A_changed_include_is_read_again_in_place_of_the_old() {
        var copy = Directory.CreateTempSubdirectory("dcc-decoders-").FullName;
        try {
            CopyTree(Path.Combine(Folder, ".."), copy);
            var folder = Path.Combine(copy, "decoders");
            var momentum = Path.Combine(folder, "nmra", "momentum.xml");
            var library = new DecoderLibrary(folder);
            Assert.That(library.Definition("Test_Works_Sounder:S1").Settings.Single(s => s.Item == "Accel").Max, Is.EqualTo(254));

            File.WriteAllText(momentum, File.ReadAllText(momentum).Replace("max=\"254\"", "max=\"100\""));
            File.SetLastWriteTimeUtc(momentum, DateTime.UtcNow.AddMinutes(1));

            Assert.That(library.Definition("Test_Works_Sounder:S1").Settings.Single(s => s.Item == "Accel").Max, Is.EqualTo(100));
            Assert.That(DecoderFileReader.CachedCount(momentum), Is.EqualTo(1));
        } finally {
            Directory.Delete(copy, true);
        }
    }

    private static void CopyTree(string from, string to) {
        foreach (var dir in Directory.GetDirectories(from, "*", SearchOption.AllDirectories)) Directory.CreateDirectory(dir.Replace(from, to));
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories)) File.Copy(file, file.Replace(from, to));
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

    // ---- deferred minors of the 8B review

    /// <summary>A copy of the fixtures' folder, deleted after <paramref name="test"/>.</summary>
    private static void InACopy(Action<string> test) {
        var copy = Directory.CreateTempSubdirectory("dcc-decoders-").FullName;
        try {
            CopyTree(Path.Combine(Folder, ".."), copy);
            test(Path.Combine(copy, "decoders"));
        } finally {
            Directory.Delete(copy, true);
        }
    }

    [Test] // it was a 500
    public void A_decoder_file_broken_between_list_and_read_is_not_found_and_says_why() => InACopy(folder => {
        var library = new DecoderLibrary(folder);
        library.List();
        var file = Path.Combine(folder, "Test_Works_Lights.xml");
        var written = File.GetLastWriteTimeUtc(file);
        File.WriteAllText(file, "<decoder-config><decoder><family");
        File.SetLastWriteTimeUtc(file, written); // the list still holds it

        var ex = Assert.Throws<UnknownEntityException>(() => library.Definition("Test_Works_Lights:L1"));

        Assert.That(ex!.Message, Does.StartWith("the decoder file Test_Works_Lights.xml could not be read: "));
    });

    [Test]
    public void Lists_asked_for_together_build_it_once() {
        var library = Library();

        Parallel.For(0, 8, new ParallelOptions { MaxDegreeOfParallelism = 8 }, _ => library.List());

        Assert.That(library.Builds, Is.EqualTo(1));
    }

    [Test]
    public void An_include_through_a_link_to_outside_the_folder_is_not_read() => InACopy(folder => {
        var outside = Directory.CreateTempSubdirectory("dcc-outside-").FullName;
        try {
            File.WriteAllText(Path.Combine(outside, "momentum.xml"), """
                <variables xmlns:xi="http://www.w3.org/2001/XInclude"><variable CV="98" item="Outside"><decVal/></variable></variables>
                """);
            Directory.Delete(Path.Combine(folder, "nmra"), true);
            Directory.CreateSymbolicLink(Path.Combine(folder, "nmra"), outside); // nmra/momentum.xml now leads outside

            var cvs = new DecoderLibrary(folder).Definition("Test_Works_Sounder:S1").Settings.SelectMany(s => s.Cvs).ToList();

            Assert.That(cvs, Has.None.EqualTo(98));
        } finally {
            Directory.Delete(outside, true);
        }
    });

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
