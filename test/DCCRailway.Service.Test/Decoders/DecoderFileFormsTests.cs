using DCCRailway.Service.Api;
using DCCRailway.Service.Decoders;

namespace DCCRailway.Service.Test.Decoders;

/// <summary>
/// The forms of JMRI decoder variables left out or misread before (the 8B review's deferred minors), each in a small file of its
/// own written in JMRI's format for these tests.
/// </summary>
[TestFixture]
public class DecoderFileFormsTests {
    private readonly List<string> _folders = [];

    [TearDown]
    public void TearDown() {
        foreach (var f in _folders) Directory.Delete(f, true);
        _folders.Clear();
    }

    /// <summary>A decoder file of models M1 and M2 (product id p2) with these variables, read for <paramref name="model"/>.</summary>
    private DecoderDefinition Read(string variables, string model = "M1") {
        var folder = Directory.CreateTempSubdirectory("dcc-forms-").FullName;
        _folders.Add(folder);
        File.WriteAllText(Path.Combine(folder, "Forms.xml"), $"""
            <?xml version="1.0" encoding="utf-8"?>
            <decoder-config xmlns:xi="http://www.w3.org/2001/XInclude">
              <decoder>
                <family name="Forms" mfg="Test Works"><model model="M1"/><model model="M2" productID="p2"/></family>
                <variables>{variables}</variables>
              </decoder>
            </decoder-config>
            """);
        return new DecoderLibrary(folder).Definition($"Forms:{model}");
    }

    [Test]
    public void A_choice_kept_to_some_models_is_offered_to_those_only() {
        const string variable = """
            <variable CV="49" mask="XXXXVVVV" item="Effect">
              <enumVal>
                <enumChoice choice="Steady" value="0"/>
                <enumChoice choice="Flashing" value="1" include="M2"/>
                <enumChoice choice="Mars light" value="2" exclude="p2"/>
              </enumVal>
            </variable>
            """;

        Assert.That(Read(variable, "M1").Settings.Single().Choices.Select(c => c.Label), Is.EqualTo(new[] { "Steady", "Mars light" }));
        Assert.That(Read(variable, "M2").Settings.Single().Choices.Select(c => c.Label), Is.EqualTo(new[] { "Steady", "Flashing" }));
    }

    [Test]
    public void A_choice_wider_than_its_mask_is_left_out_not_cut_off() {
        var definition = Read("""
            <variable CV="49" mask="XXXXXXVV" item="Effect">
              <enumVal><enumChoice choice="Off" value="0"/><enumChoice choice="On" value="3"/><enumChoice choice="Odd" value="5"/></enumVal>
            </variable>
            <variable CV="50" mask="XXXXXXXV" item="All too wide">
              <enumVal><enumChoice choice="Four" value="4"/></enumVal>
            </variable>
            """);

        var effect = definition.Settings.Single();
        Assert.That(effect.Choices.Select(c => c.Value), Is.EqualTo(new[] { 0, 3 }));
        Assert.That(effect.Max, Is.EqualTo(3));
        Assert.That(definition.LeftOut, Is.EqualTo(1), "a setting with no choice that fits is left out and counted");
    }

    [Test]
    public void A_split_values_own_range_is_used_and_the_variables_default() {
        var settings = Read("""
            <variable CV="61" item="Base" default="7"><splitVal highCV="62" upperMask="XXXXXVVV" min="1" max="2000" default="0"/></variable>
            <variable CV="63" item="Wide" default="7"><splitVal highCV="64" upperMask="XXXXXVVV" max="5000"/></variable>
            """).Settings;

        Assert.That((settings[0].Min, settings[0].Max, settings[0].Default), Is.EqualTo((1, 2000, (int?)7)), "the variable's default: JMRI reads none from splitVal");
        Assert.That((settings[1].Min, settings[1].Max, settings[1].Default), Is.EqualTo((0, 2047, (int?)7)), "no wider than its bits");
    }

    [Test]
    public void The_cv_list_form_is_read_low_cv_first() {
        var definition = Read("""
            <variable item="Lock start address" CV="13,14" mask="VVVVVVVV XXXXXVVV" default="100"><splitVal offset="1" min="1" max="2045"/></variable>
            <variable item="Whole bytes" CV="15,16"><splitVal/></variable>
            <variable item="Three" CV="17,18,19" mask="VVVVVVVV VVVVVVVV VVVVVVVV"><splitVal/></variable>
            <variable item="Masks short" CV="20,21" mask="VVVVVVVV"><splitVal/></variable>
            """);

        var start = definition.Settings[0];
        Assert.That((start.Kind, start.Cvs, start.Mask, start.HighMask), Is.EqualTo((DecoderSetting.Split, (IReadOnlyList<int>)[13, 14], "VVVVVVVV", "XXXXXVVV")));
        Assert.That((start.Min, start.Max, start.Default, start.Offset, start.Factor), Is.EqualTo((1, 2045, (int?)100, 1, 1)));
        var whole = definition.Settings[1];
        Assert.That((whole.Cvs, whole.Mask, whole.HighMask, whole.Max), Is.EqualTo(((IReadOnlyList<int>)[15, 16], "VVVVVVVV", "VVVVVVVV", 65535)));
        Assert.That(definition.Settings, Has.Count.EqualTo(2));
        Assert.That(definition.LeftOut, Is.EqualTo(2), "three CVs, and a mask list shorter than the CVs, are left out and counted");
    }

    [Test]
    public void Offset_and_factor_are_read_into_the_shown_range() {
        var settings = Read("""
            <variable CV="2" item="Turnout start" mask="VVVVVVVV"><splitVal highCV="3" upperMask="XXXXXVVV" offset="1"/></variable>
            <variable CV="5" item="Top speed" mask="VVVVVVVV"><splitVal highCV="6" upperMask="XXXXXXVV" factor="4" offset="-2"/></variable>
            """).Settings;

        Assert.That((settings[0].Min, settings[0].Max, settings[0].Offset, settings[0].Factor), Is.EqualTo((1, 2048, 1, 1)));
        Assert.That((settings[1].Min, settings[1].Max, settings[1].Offset, settings[1].Factor), Is.EqualTo((-2, 4090, -2, 4)));
    }

    [Test] // the 8B fixes' review: QSI CV 25 wrote "User Defined" for "Linear Curve"; TCS CV 117 wrote each step one too low
    public void A_choice_with_no_value_is_one_more_than_the_choice_before_it() {
        const string variable = """
            <variable CV="25" mask="VVVVVVVV" item="Speed table">
              <enumVal>
                <enumChoice choice="Off" value="0"/>
                <enumChoice choice="User defined" value="1"/>
                <enumChoice choice="Linear"/>
                <enumChoice choice="Only M2" value="9" include="M2"/>
                <enumChoice choice="Curved"/>
                <enumChoice/>
              </enumVal>
            </variable>
            """;

        Assert.That(Read(variable, "M1").Settings.Single().Choices.Select(c => (c.Value, c.Label)),
            Is.EqualTo(new[] { (0, "Off"), (1, "User defined"), (2, "Linear"), (3, "Curved"), (4, "4") }), "a choice not for this model is not counted");
        Assert.That(Read(variable, "M2").Settings.Single().Choices.Select(c => c.Value), Is.EqualTo(new[] { 0, 1, 2, 9, 10, 11 }));
    }

    [Test]
    public void A_choice_dropped_as_too_wide_still_counts_for_the_next() {
        var choices = Read("""
            <variable CV="49" mask="XXXXXVVV" item="Effect">
              <enumVal><enumChoice choice="Off" value="0"/><enumChoice choice="Odd" value="9"/><enumChoice choice="Next"/></enumVal>
            </variable>
            """).Settings.Single().Choices;

        Assert.That(choices.Select(c => (c.Value, c.Label)), Is.EqualTo(new[] { (0, "Off") }), "Next is 10, too wide as well");
    }

    [Test] // the 8B fixes' review: the field steps from Min, and only offset + k × factor can be written
    public void A_factors_range_is_kept_to_its_steps() {
        var setting = Read("""
            <variable CV="5" item="Top speed" mask="VVVVVVVV"><splitVal highCV="6" upperMask="XXXXXXVV" factor="4" offset="-2" min="0" max="100"/></variable>
            """).Settings.Single();

        Assert.That((setting.Min, setting.Max), Is.EqualTo((2, 98)));
    }

    [Test]
    public void A_huge_factor_does_not_overflow_the_range() {
        var setting = Read("""
            <variable item="Huge" CV="7,8"><splitVal factor="100000"/></variable>
            """).Settings.Single();

        Assert.That((setting.Min, setting.Max), Is.EqualTo((0, int.MaxValue / 100000 * 100000)));
    }
}
