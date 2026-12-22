using DCCRailway.Controller.Connections.Programming;
using DCCRailway.Service.Api;
using DCCRailway.Service.Decoders;

namespace DCCRailway.Api.Test;

/// <summary>A decoder setting's value read from CVs, and the CV values that write one.</summary>
[TestFixture]
public class DecoderValuesTests {
    private static DecoderSetting Setting(string kind, int[] cvs, string mask = "VVVVVVVV", int min = 0, int max = 255,
                                          DecoderChoice[]? choices = null, string? highMask = null) =>
        new("item", "Label", kind, cvs, mask, min, max, null, choices ?? [], null, highMask);

    private static readonly DecoderSetting Format = Setting(DecoderSetting.Choice, [29], "XXVXXXXX", 0, 1,
        [new DecoderChoice(0, "Short"), new DecoderChoice(1, "Long")]);

    private static Dictionary<int, byte> Cvs(params (int Cv, int Value)[] values) => values.ToDictionary(v => v.Cv, v => (byte)v.Value);

    [Test]
    public void A_whole_cv_number_reads_and_writes() {
        var accel = Setting(DecoderSetting.Number, [3], max: 254);

        Assert.That(DecoderValues.Read(accel, Cvs((3, 25))), Is.EqualTo(25));
        Assert.That(DecoderValues.Write(accel, 40, Cvs()), Is.EqualTo(new[] { new CvValue(3, 40) }));
    }

    [Test]
    public void Writing_a_masked_setting_keeps_the_other_bits() {
        Assert.That(DecoderValues.Read(Format, Cvs((29, 0b0010_0110))), Is.EqualTo(1));
        Assert.That(DecoderValues.Write(Format, 0, Cvs((29, 0b0010_0110))), Is.EqualTo(new[] { new CvValue(29, 0b0000_0110) }));
        Assert.That(DecoderValues.Write(Format, 1, Cvs((29, 6))), Is.EqualTo(new[] { new CvValue(29, 38) }));
    }

    [Test]
    public void A_masked_write_without_the_cv_says_read_it_first() {
        var ex = Assert.Throws<InvalidOperationException>(() => DecoderValues.Write(Format, 1, Cvs()));

        Assert.That(ex!.Message, Is.EqualTo("read CV 29 first"));
    }

    [Test]
    public void A_read_only_setting_is_not_written() {
        var version = new DecoderSetting("Decoder Version", "Version", DecoderSetting.Number, [7], "VVVVVVVV", 0, 255, null, [], null, null, ReadOnly: true);

        var ex = Assert.Throws<InvalidOperationException>(() => DecoderValues.Write(version, 8, Cvs()));

        Assert.That(ex!.Message, Is.EqualTo("Version is read-only"));
        Assert.That(DecoderValues.Read(version, Cvs((7, 41))), Is.EqualTo(41));
    }

    [Test]
    public void A_value_out_of_range_is_refused() {
        Assert.Throws<ArgumentOutOfRangeException>(() => DecoderValues.Write(Setting(DecoderSetting.Number, [3], max: 254), 255, Cvs()));
        Assert.Throws<ArgumentOutOfRangeException>(() => DecoderValues.Write(Format, 5, Cvs((29, 0))));
    }

    [Test]
    public void A_choice_must_be_one_of_its_values() {
        var lights = Setting(DecoderSetting.Choice, [49], choices: [new DecoderChoice(0, "Off"), new DecoderChoice(4, "Flash")]);

        Assert.Throws<ArgumentOutOfRangeException>(() => DecoderValues.Write(lights, 2, Cvs()));
        Assert.That(DecoderValues.Write(lights, 4, Cvs()), Is.EqualTo(new[] { new CvValue(49, 4) }));
    }

    [Test]
    public void A_long_address_spans_two_cvs() {
        var address = Setting(DecoderSetting.LongAddress, [17, 18], min: 1, max: 10239);

        Assert.That(DecoderValues.Read(address, Cvs((17, 196), (18, 210))), Is.EqualTo(1234));
        Assert.That(DecoderValues.Write(address, 1234, Cvs()), Is.EqualTo(new[] { new CvValue(17, 196), new CvValue(18, 210) }));
        Assert.Throws<ArgumentOutOfRangeException>(() => DecoderValues.Write(address, 10240, Cvs()));
    }

    [Test]
    public void A_short_address_is_one_cv() {
        var address = Setting(DecoderSetting.ShortAddress, [1], min: 1, max: 127);

        Assert.That(DecoderValues.Read(address, Cvs((1, 3))), Is.EqualTo(3));
        Assert.Throws<ArgumentOutOfRangeException>(() => DecoderValues.Write(address, 128, Cvs()));
    }

    [Test]
    public void A_split_value_puts_the_high_bits_above_the_low() {
        var split = Setting(DecoderSetting.Split, [61, 62], max: 2047, highMask: "XXXXXVVV");

        Assert.That(DecoderValues.Read(split, Cvs((61, 0x34), (62, 0xFA))), Is.EqualTo(0x234));
        Assert.That(DecoderValues.Write(split, 0x523, Cvs((62, 0xF8))), Is.EqualTo(new[] { new CvValue(61, 0x23), new CvValue(62, 0xFD) }));
    }

    [Test]
    public void A_setting_missing_a_cv_reads_null() =>
        Assert.That(DecoderValues.Read(Setting(DecoderSetting.Number, [3]), Cvs()), Is.Null);

    [Test]
    public void A_masked_number_is_shifted_down() {
        var steps = Setting(DecoderSetting.Number, [29], "XXXXVVXX", max: 3);

        Assert.That(DecoderValues.Read(steps, Cvs((29, 0b0000_1010))), Is.EqualTo(2));
        Assert.That(DecoderValues.Write(steps, 3, Cvs((29, 0b1000_0001))), Is.EqualTo(new[] { new CvValue(29, 0b1000_1101) }));
    }
    // ---- deferred minors of the 8B review

    [Test]
    public void An_offset_is_added_on_reading_and_taken_off_on_writing() {
        var start = new DecoderSetting("item", "Turnout start", DecoderSetting.Split, [2, 3], "VVVVVVVV", 1, 2048, null, [], null, "XXXXXVVV", Offset: 1);

        Assert.That(DecoderValues.Read(start, Cvs((2, 99), (3, 0))), Is.EqualTo(100));
        Assert.That(DecoderValues.Write(start, 300, Cvs((3, 0))), Is.EqualTo(new[] { new CvValue(2, 43), new CvValue(3, 1) }));
    }

    [Test]
    public void A_factor_multiplies_and_a_value_between_its_steps_is_refused() {
        var speed = new DecoderSetting("item", "Top speed", DecoderSetting.Split, [5, 6], "VVVVVVVV", -2, 4090, null, [], null, "XXXXXXVV", Factor: 4, Offset: -2);

        Assert.That(DecoderValues.Read(speed, Cvs((5, 5), (6, 0))), Is.EqualTo(18));
        Assert.That(DecoderValues.Write(speed, 18, Cvs((6, 0))), Is.EqualTo(new[] { new CvValue(5, 5), new CvValue(6, 0) }));
        var ex = Assert.Throws<ArgumentOutOfRangeException>(() => DecoderValues.Write(speed, 19, Cvs((6, 0))));
        Assert.That(ex!.Message, Does.StartWith("Top speed goes in steps of 4 from -2, got 19"));
    }

    [Test]
    public void A_value_wider_than_its_mask_is_refused_not_cut_off() {
        var narrow = Setting(DecoderSetting.Number, [49], "XXXXXXVV", 0, 255);

        var ex = Assert.Throws<ArgumentOutOfRangeException>(() => DecoderValues.Write(narrow, 5, Cvs((49, 0))));

        Assert.That(ex!.Message, Does.StartWith("Label is 0 to 3, got 5"));
    }
}
