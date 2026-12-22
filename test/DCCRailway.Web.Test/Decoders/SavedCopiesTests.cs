using Bunit;
using DCCRailway.Controller.Connections.Programming;
using DCCRailway.Service.Api;
using DCCRailway.Web.Pages;

namespace DCCRailway.Web.Test.Decoders;

/// <summary>A loco's saved copies of its decoder values: saved from what was read, restored into the changes, removed.</summary>
[TestFixture]
public class SavedCopiesTests : DecoderPageFixture {
    private static readonly DateTimeOffset Then = new(2026, 12, 20, 9, 30, 0, TimeSpan.Zero);

    private static IReadOnlyList<AngleSharp.Dom.IElement> Copies(IRenderedComponent<DecoderPage> cut) => cut.FindAll(".dcc-decoder-copies li");

    private static AngleSharp.Dom.IElement CopyButton(AngleSharp.Dom.IElement copy, string text) =>
        copy.QuerySelectorAll("button").Single(b => b.TextContent.Trim() == text);

    private void Saved(string name, DateTimeOffset when, string? decoder, string? note, params CvValue[] cvs) =>
        Control.Snapshots.Add(new CvSnapshot(name, "gp9", 3204, when, decoder, note, cvs));

    [Test]
    public async Task Copies_are_listed_newest_first() {
        Saved("a", Then, Sounder.Id, "as bought", new CvValue(1, 3));
        Saved("b", Then.AddDays(1), null, null, new CvValue(1, 3), new CvValue(3, 12));
        var cut = await RenderAsync();

        cut.WaitForAssertion(() => Assert.That(Copies(cut), Has.Count.EqualTo(2)), Wait);
        var local = Then.ToLocalTime();
        Assert.That(Copies(cut)[0].QuerySelector(".dcc-decoder-copy")!.TextContent.Trim(),
            Is.EqualTo($"{local.AddDays(1):yyyy-MM-dd HH:mm} · no decoder · 2 CVs"));
        Assert.That(Copies(cut)[1].QuerySelector(".dcc-decoder-copy")!.TextContent.Trim(),
            Is.EqualTo($"{local:yyyy-MM-dd HH:mm} · S1 · as bought · 1 CVs"));
    }

    [Test]
    public async Task Save_a_copy_saves_what_is_known_not_what_is_pending() {
        var cut = await ReadSounderAsync();
        Row(cut, "Accel").QuerySelector("input.dcc-decoder-edit")!.Change("12");
        cut.Find("input.dcc-decoder-note").Change("before the tune");

        Button(cut, "Save a copy").Click();

        cut.WaitForAssertion(() => Assert.That(Copies(cut), Has.Count.EqualTo(1)), Wait);
        var request = (CvSnapshotRequest)Control.Calls.Single(c => c.Method == "SaveCvSnapshotAsync").Args[1]!;
        Assert.That(request.Cvs, Does.Contain(new CvValue(3, 0)));
        Assert.That(request.Cvs, Does.Not.Contain(new CvValue(3, 12)));
        Assert.That((request.Decoder, request.Note), Is.EqualTo((Sounder.Id, "before the tune")));
    }

    [Test]
    public async Task Save_is_off_until_something_is_read() {
        var cut = await RenderAsync();
        Choose(cut, Sounder);

        Assert.That(Button(cut, "Save a copy").HasAttribute("disabled"), Is.True);
        Assert.That(cut.Find(".dcc-decoder-copies .dcc-form-reason").TextContent.Trim(), Is.EqualTo("Read the decoder first"));
    }

    [Test]
    public async Task Restore_puts_the_copy_into_the_changes_and_writes_nothing() {
        Saved("a", Then, Sounder.Id, "as bought", new CvValue(1, 3), new CvValue(3, 0));
        Control.ProgrammingDecoder![1] = 5;
        var cut = await ReadSounderAsync();

        CopyButton(Copies(cut)[0], "Restore").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".dcc-decoder-changes li .dcc-decoder-change").Select(l => l.TextContent.Trim()),
            Is.EqualTo(new[] { "Short Address: 5 → 3" })), Wait);
        Assert.That(cut.Find(".dcc-decoder-restored").TextContent.Trim(), Is.EqualTo("Restored into the changes: press Write to put them on the decoder"));
        Assert.That(Control.Calls.Any(c => c.Method.StartsWith("WriteCvs", StringComparison.Ordinal)), Is.False);
    }

    [Test]
    public async Task Restore_chooses_the_copys_decoder() {
        Saved("a", Then, Lights.Id, null, new CvValue(49, 0));
        Saved("b", Then.AddDays(1), Sounder.Id, null, new CvValue(1, 3));
        var cut = await RenderAsync();
        cut.WaitForAssertion(() => Assert.That(cut.Find("select#dcc-decoder-choice").GetAttribute("value"), Is.EqualTo(Sounder.Id)), Wait);

        CopyButton(Copies(cut)[1], "Restore").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("select#dcc-decoder-choice").GetAttribute("value"), Is.EqualTo(Lights.Id)), Wait);
        Assert.That(cut.FindAll(".dcc-decoder-changes li .dcc-decoder-change").Select(l => l.TextContent.Trim()),
            Is.EqualTo(new[] { "Headlight effect: not read → Steady" }));
    }

    [Test]
    public async Task Restore_needs_a_decoder() {
        Saved("a", Then, null, null, new CvValue(1, 3));
        var cut = await RenderAsync();
        cut.WaitForAssertion(() => Assert.That(Copies(cut), Has.Count.EqualTo(1)), Wait);

        Assert.That(CopyButton(Copies(cut)[0], "Restore").HasAttribute("disabled"), Is.True);
        Assert.That(cut.Find(".dcc-decoder-copies .dcc-decoder-restore-reason").TextContent.Trim(), Is.EqualTo("Choose the decoder first"));
    }

    [Test]
    public async Task Remove_asks_then_removes() {
        Saved("a", Then, Sounder.Id, null, new CvValue(1, 3));
        var cut = await RenderAsync();
        cut.WaitForAssertion(() => Assert.That(Copies(cut), Has.Count.EqualTo(1)), Wait);

        CopyButton(Copies(cut)[0], "Remove").Click();
        Assert.That(cut.Find(".dcc-confirm-bar").TextContent, Does.Contain($"Remove the copy saved {Then.ToLocalTime():yyyy-MM-dd HH:mm}?"));
        Assert.That(Control.Calls.Any(c => c.Method == "DeleteCvSnapshotAsync"), Is.False);
        cut.FindAll(".dcc-confirm-bar button").Single(b => b.TextContent.Trim() == "Remove").Click();

        cut.WaitForAssertion(() => Assert.That(Copies(cut), Is.Empty), Wait);
        Assert.That(Control.Calls.Single(c => c.Method == "DeleteCvSnapshotAsync").Args, Is.EqualTo(new object?[] { "gp9", "a" }));
    }

    [Test]
    public async Task A_failed_save_says_why() {
        var cut = await ReadSounderAsync();
        Control.ServerError = new InvalidOperationException("the layout folder cannot be written");

        Button(cut, "Save a copy").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-decoder-copies .dcc-error").TextContent.Trim(), Is.EqualTo("the layout folder cannot be written")), Wait);
        Control.ServerError = null;
        Assert.That(Copies(cut), Is.Empty);
    }
}
