using Bunit;
using DCCRailway.Controller.Connections.Programming;
using DCCRailway.Service.Api;
using DCCRailway.Web.Pages;
using static DCCRailway.Web.Test.Decoders.DecoderEditTests;

namespace DCCRailway.Web.Test.Decoders;

/// <summary>Editing settings: the changes as a diff, written (only what changed) on the programming track or the layout.</summary>
[TestFixture]
public class DecoderWriteTests : DecoderPageFixture {
    private static void Set(IRenderedComponent<DecoderPage> cut, string label, string value) {
        var row = Row(cut, label);
        if (row.QuerySelector("select.dcc-decoder-edit") is { } select) select.Change(value);
        else row.QuerySelector("input.dcc-decoder-edit")!.Change(value);
    }

    private static IReadOnlyList<string> Lines(IRenderedComponent<DecoderPage> cut) =>
        cut.FindAll(".dcc-decoder-changes li .dcc-decoder-change").Select(l => l.TextContent.Trim()).ToList();

    private static void OnTheLayout(IRenderedComponent<DecoderPage> cut) => cut.Find("input[value='layout']").Change("layout");

    private IReadOnlyList<IReadOnlyList<CvValue>> ProgrammingWrites() =>
        Control.Calls.Where(c => c.Method == "WriteCvsAsync").Select(c => (IReadOnlyList<CvValue>)c.Args[0]!).ToList();

    [Test]
    public async Task Editing_shows_the_change_and_writes_nothing() {
        var cut = await ReadSounderAsync();

        Set(cut, "Accel", "12");

        Assert.That(Lines(cut), Is.EqualTo(new[] { "Accel: 0 → 12" }));
        Assert.That(Row(cut, "Accel").ClassList, Does.Contain("dcc-decoder-changed"));
        Assert.That(Button(cut, "Write 1 change"), Is.Not.Null);
        Assert.That(Control.Calls.Any(c => c.Method.StartsWith("WriteCvs", StringComparison.Ordinal)), Is.False);
    }

    [Test] // the 8B review: a split value's factor and offset are used now; the field steps by the factor
    public async Task A_value_with_a_factor_steps_by_it() {
        var speed = new DecoderSetting("Top speed", "Top speed", DecoderSetting.Split, [5, 6], "VVVVVVVV", -2, 4090, null, [], null, "XXXXXXVV",
            Factor: 4, Offset: -2);
        Control.Definitions[Sounder.Id] = Control.Definitions[Sounder.Id] with { Settings = [.. Control.Definitions[Sounder.Id].Settings, speed] };
        var cut = await ReadSounderAsync();

        var input = Row(cut, "Top speed").QuerySelector("input.dcc-decoder-edit")!;

        Assert.That((input.GetAttribute("step"), input.GetAttribute("min"), input.GetAttribute("max")), Is.EqualTo(("4", "-2", "4090")));
    }

    [Test]
    public async Task Write_on_the_programming_track_writes_only_what_changed() {
        var cut = await ReadSounderAsync();
        Set(cut, "Short Address", "5");
        Set(cut, "Accel", "12");

        Button(cut, "Write 2 changes").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-decoder-written").TextContent.Trim(), Is.EqualTo("Written: CV 1, CV 3")), Wait);
        Assert.That(ProgrammingWrites(), Is.EqualTo(new[] { new[] { new CvValue(1, 5), new CvValue(3, 12) } }));
        Assert.That(Control.Calls.Single(c => c.Method == "WriteCvsAsync").Args[1], Is.EqualTo("sim"), "the loco's own connection programs it");
        Assert.That(cut.FindAll(".dcc-decoder-changes"), Is.Empty);
        Assert.That((Control.ProgrammingDecoder![1], Control.ProgrammingDecoder[3]), Is.EqualTo(((byte)5, (byte)12)));
    }

    [Test]
    public async Task Write_on_the_layout_writes_to_the_loco() {
        var cut = await ReadSounderAsync();
        OnTheLayout(cut);
        Set(cut, "Short Address", "5");
        Set(cut, "Accel", "12");

        Button(cut, "Write 2 changes").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-decoder-written").TextContent.Trim(),
            Is.EqualTo("Written on the layout (not read back): CV 1, CV 3")), Wait);
        Assert.That(Control.MainWrites.Single().Loco, Is.EqualTo("gp9"));
        Assert.That(Control.MainWrites.Single().Writes, Is.EqualTo(new[] { new CvValue(1, 5), new CvValue(3, 12) }));
        Assert.That(ProgrammingWrites(), Is.Empty);
    }

    [Test]
    public async Task A_partly_failed_write_keeps_what_failed() {
        var cut = await ReadSounderAsync();
        Set(cut, "Short Address", "5");
        Set(cut, "Accel", "12");
        Control.CvFails = cv => cv == 3 ? "the decoder did not answer" : null;

        Button(cut, "Write 2 changes").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-decoder-written").TextContent.Trim(), Is.EqualTo("Written: CV 1. Not written: CV 3")), Wait);
        Assert.That(cut.Find(".dcc-decoder-write-failures").TextContent, Does.Contain("CV 3 not written: the decoder did not answer"));
        Assert.That(Lines(cut), Is.EqualTo(new[] { "Accel: 0 → 12" }));
    }

    [Test]
    public async Task A_refused_write_changes_nothing() {
        var cut = await ReadSounderAsync();
        Set(cut, "Short Address", "5");
        Set(cut, "Accel", "12");
        Control.ProgrammingRefused = new InvalidOperationException("the programming track is in use");

        Button(cut, "Write 2 changes").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("p.dcc-error").TextContent.Trim(), Is.EqualTo("the programming track is in use")), Wait);
        Assert.That(Lines(cut), Is.EqualTo(new[] { "Short Address: 3 → 5", "Accel: 0 → 12" }));
        Assert.That(Button(cut, "Write 2 changes").HasAttribute("disabled"), Is.False);
        Assert.That(cut.FindAll(".dcc-decoder-written"), Is.Empty);
    }

    [Test]
    public async Task Forget_changes_ends_them() {
        var cut = await ReadSounderAsync();
        Set(cut, "Accel", "12");

        Button(cut, "Forget changes").Click();

        Assert.That(cut.FindAll(".dcc-decoder-changes"), Is.Empty);
        Assert.That(ValueOf(cut, "Accel"), Is.EqualTo("0"));
    }

    [Test]
    public async Task A_refused_value_is_said_under_the_row() {
        var cut = await ReadSounderAsync();

        Set(cut, "Accel", "300");

        Assert.That(Row(cut, "Accel").QuerySelector(".dcc-field-error")!.TextContent.Trim(), Does.StartWith("Accel is 0 to 255, got 300"));
        Assert.That(Row(cut, "Accel").QuerySelector("input.dcc-decoder-edit")!.GetAttribute("value"), Is.EqualTo("300"));
        Assert.That(cut.FindAll(".dcc-decoder-changes"), Is.Empty);
    }

    [Test]
    public async Task A_choice_is_edited_by_its_words() {
        var cut = await ReadSounderAsync();

        Set(cut, "Address Format", "1");

        Assert.That(Lines(cut), Is.EqualTo(new[] { "Address Format: Short address → Long address" }));
        Assert.That(Row(cut, "Address Format").QuerySelectorAll("option").Select(o => o.TextContent.Trim()), Is.EqualTo(new[] { "Short address", "Long address" }));
    }

    [Test]
    public async Task A_read_only_setting_has_no_editor() {
        var cut = await ReadSounderAsync();

        Assert.That(Row(cut, "Manufacturer").QuerySelectorAll(".dcc-decoder-edit"), Is.Empty);
        Assert.That(ValueOf(cut, "Manufacturer"), Is.EqualTo("13"));
    }

    [Test]
    public async Task The_layout_says_when_power_is_not_on() {
        var cut = await ReadSounderAsync();
        OnTheLayout(cut);

        Assert.That(cut.Find(".dcc-decoder-power").TextContent.Trim(),
            Is.EqualTo("Track power is off or not known: turn it on in the top bar to write on the layout"));
    }

    [Test]
    public async Task The_layout_says_nothing_of_power_when_it_is_on() {
        Control.State = Control.State with { Connections = Control.State.Connections.Select(c => c with { Power = true }).ToList() };
        var cut = await ReadSounderAsync();
        OnTheLayout(cut);

        Assert.That(cut.FindAll(".dcc-decoder-power"), Is.Empty);
    }

    [Test]
    public async Task Leaving_with_changes_asks_first() {
        var cut = await ReadSounderAsync();
        Set(cut, "Short Address", "5");
        Set(cut, "Accel", "12");
        var here = Nav.Uri;

        await cut.InvokeAsync(() => Nav.NavigateTo("/roster"));

        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-confirm-bar").TextContent, Does.Contain("Leave without writing 2 changes?")), Wait);
        Assert.That(Nav.Uri, Is.EqualTo(here));

        cut.FindAll(".dcc-confirm-bar button").Single(b => b.TextContent.Trim() == "Leave").Click();
        cut.WaitForAssertion(() => Assert.That(Nav.Uri, Does.EndWith("/roster")), Wait);
    }
}
