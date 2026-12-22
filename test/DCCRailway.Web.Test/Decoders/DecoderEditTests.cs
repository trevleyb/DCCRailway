using DCCRailway.Controller.Connections.Programming;
using DCCRailway.Service.Api;
using DCCRailway.Web.Decoders;

namespace DCCRailway.Web.Test.Decoders;

/// <summary>What is on the decoder and what the user changed: the diff, and the CVs to write.</summary>
[TestFixture]
public class DecoderEditTests {
    private const string Whole = "VVVVVVVV";

    internal static DecoderSetting Number(string label, int cv, int max = 255, string mask = Whole) =>
        new(label, label, DecoderSetting.Number, [cv], mask, 0, max, null, [], null);

    internal static readonly DecoderSetting Accel = Number("Accel", 3);
    internal static readonly DecoderSetting Format = new("Address Format", "Address Format", DecoderSetting.Choice, [29], "XXVXXXXX", 0, 1, null,
        [new DecoderChoice(0, "Short address"), new DecoderChoice(1, "Long address")], null);
    internal static readonly DecoderSetting Direction = Number("Direction", 29, 1, "XXXXXXXV");
    internal static readonly DecoderSetting Long = new("Long Address", "Long Address", DecoderSetting.LongAddress, [17, 18], Whole, 1, 10239, null, [], null);
    internal static readonly DecoderSetting Split = new("Sound base", "Sound base", DecoderSetting.Split, [61, 62], Whole, 0, 2047, null, [], null, "XXXXXVVV");

    internal static DecoderDefinition Definition(params DecoderSetting[] settings) =>
        new(new DecoderInfo("Test:S1", "Test Works", 77, "Sounder", "S1", 10, 12), settings, 0);

    private static DecoderEdit Edit(params DecoderSetting[] settings) => new(Definition(settings.Length > 0 ? settings : [Accel, Format, Direction]));

    [Test]
    public void Where_says_the_cvs_in_words() {
        Assert.That(DecoderEdit.Where(Accel), Is.EqualTo("CV 3"));
        Assert.That(DecoderEdit.Where(Format), Is.EqualTo("CV 29 bit 5"));
        Assert.That(DecoderEdit.Where(Number("Steps", 29, 3, "XXXXXXVV")), Is.EqualTo("CV 29 bits 0–1"));
        Assert.That(DecoderEdit.Where(Long), Is.EqualTo("CV 17 and 18"));
        Assert.That(DecoderEdit.Where(Split), Is.EqualTo("CV 61 and 62"));
    }

    [Test] // final review: a restored copy holds CV 7 and 8 (read by Identify); writing CV 8 resets many decoders
    public void Restoring_never_writes_the_identity_cvs_or_a_read_only_setting() {
        var version = new DecoderSetting("Version", "Version", DecoderSetting.Number, [7], Whole, 0, 255, null, [], null, ReadOnly: true);
        var info = new DecoderSetting("Info", "Info", DecoderSetting.Number, [105], Whole, 0, 255, null, [], null, ReadOnly: true);
        var edit = Edit(Accel, version, info);

        edit.Take([new CvValue(3, 12), new CvValue(7, 44), new CvValue(8, 151), new CvValue(105, 9)]);

        Assert.That(edit.Writes, Is.EqualTo(new[] { new CvValue(3, 12) }));
        Assert.That(edit.Changes.Select(c => c.Label), Is.EqualTo(new[] { "Accel" }));
    }

    [Test]
    public void A_setting_not_read_says_so() {
        var edit = Edit();

        Assert.That((edit.Text(Accel), edit.Value(Accel)), Is.EqualTo(("not read", (int?)null)));
    }

    [Test]
    public void Setting_a_value_makes_one_change_and_one_write() {
        var edit = Edit();
        edit.Learn([new CvValue(3, 0)]);

        Assert.That(edit.Set(Accel, 12), Is.Null);

        Assert.That(edit.Changes, Is.EqualTo(new[] { new DecoderChange(Accel, "Accel", "0", "12") }));
        Assert.That(edit.Writes, Is.EqualTo(new[] { new CvValue(3, 12) }));
        Assert.That((edit.IsChanged(Accel), edit.Value(Accel), edit.Text(Accel)), Is.EqualTo((true, (int?)12, "12")));
    }

    [Test]
    public void Two_settings_in_one_cv_are_one_write() {
        var edit = Edit();
        edit.Learn([new CvValue(29, 6)]);

        Assert.That(edit.Set(Format, 1), Is.Null);
        Assert.That(edit.Set(Direction, 1), Is.Null);

        Assert.That(edit.Writes, Is.EqualTo(new[] { new CvValue(29, 39) }));
        Assert.That(edit.Changes, Is.EqualTo(new[] {
            new DecoderChange(Format, "Address Format", "Short address", "Long address"),
            new DecoderChange(Direction, "Direction", "0", "1")
        }));
    }

    [Test]
    public void Setting_back_the_known_value_is_no_change() {
        var edit = Edit();
        edit.Learn([new CvValue(3, 0)]);

        edit.Set(Accel, 12);
        edit.Set(Accel, 0);

        Assert.That((edit.Changes, edit.Writes), Is.EqualTo(((IReadOnlyList<DecoderChange>)[], (IReadOnlyList<CvValue>)[])));
    }

    [Test]
    public void A_refused_value_is_said_and_changes_nothing() {
        var edit = Edit();
        edit.Learn([new CvValue(3, 0)]);

        Assert.That(edit.Set(Accel, 300), Does.StartWith("Accel is 0 to 255, got 300"));
        Assert.That(edit.Writes, Is.Empty);
        Assert.That(edit.Set(Format, 1), Is.EqualTo("read CV 29 first"));
        Assert.That(edit.Writes, Is.Empty);
    }

    [Test]
    public void Learning_what_was_written_ends_the_change() {
        var edit = Edit();
        edit.Learn([new CvValue(3, 0), new CvValue(29, 6)]);
        edit.Set(Accel, 12);
        edit.Set(Format, 1);

        edit.Learn(edit.Writes);

        Assert.That((edit.Changes.Count, edit.Writes.Count, edit.Known[3], edit.Known[29]), Is.EqualTo((0, 0, (byte)12, (byte)38)));
    }

    [Test]
    public void A_restore_shows_cvs_no_setting_covers() {
        var edit = Edit();
        edit.Learn([new CvValue(3, 0)]);

        edit.Take([new CvValue(3, 12), new CvValue(105, 4)]);

        Assert.That(edit.Changes, Is.EqualTo(new[] {
            new DecoderChange(Accel, "Accel", "0", "12"),
            new DecoderChange(null, "CV 105", "not read", "4")
        }));
        Assert.That(edit.Writes, Is.EqualTo(new[] { new CvValue(3, 12), new CvValue(105, 4) }));
    }

    [Test]
    public void A_new_decoder_keeps_what_is_known_and_pending() {
        var edit = Edit();
        edit.Learn([new CvValue(3, 0), new CvValue(1, 3)]);
        edit.Set(Accel, 12);

        var other = new DecoderEdit(Definition(Accel, Number("Short Address", 1, 127)), keep: edit);

        Assert.That(other.Known, Is.EquivalentTo(edit.Known));
        Assert.That(other.Writes, Is.EqualTo(edit.Writes));
        Assert.That(other.Cvs, Is.EqualTo(new[] { 1, 3 }));
    }
}
