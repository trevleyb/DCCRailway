using Bunit;
using Bunit.TestDoubles;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.Pages;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Radzen;
using static DCCRailway.Web.Test.Decoders.DecoderEditTests;

namespace DCCRailway.Web.Test.Decoders;

/// <summary>The fixture the Decoder settings tests share: a loco, a fake server with decoders, and the page rendered.</summary>
public abstract class DecoderPageFixture {
    protected static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    protected static readonly DecoderInfo Sounder = new("Test_Works_Sounder:S1", "Test Works", 77, "Sounder", "S1", 10, 12);
    protected static readonly DecoderInfo Lights = new("Test_Works_Lights:L1", "Test Works", 77, "Lights", "L1", null, null);
    protected static readonly DecoderInfo Other = new("Other:X", "Other Co", 13, "Plain", "X", 1, 1);

    protected static readonly DecoderSetting Short = Number("Short Address", 1, 127);
    protected static readonly DecoderSetting Decel = Number("Decel", 4);
    protected static readonly DecoderSetting Effect = new("Headlight effect", "Headlight effect", DecoderSetting.Choice, [49], "VVVVVVVV", 0, 3, null,
        [new DecoderChoice(0, "Steady"), new DecoderChoice(1, "Flicker")], "how the headlight lights");
    protected static readonly DecoderSetting Maker = new("Manufacturer", "Manufacturer", DecoderSetting.Number, [8], "VVVVVVVV", 0, 255, null, [], null, null, true);

    protected BunitContext Ctx = null!;
    protected FakeControl Control = null!;
    private RailwaySession? _session;

    [SetUp]
    public void SetUpPage() {
        Ctx = new BunitContext();
        Ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        Ctx.Services.AddRadzenComponents();
        Ctx.Services.AddSingleton<TimeProvider>(new Microsoft.Extensions.Time.Testing.FakeTimeProvider());
        Ctx.Services.AddSingleton<Microsoft.Extensions.Logging.ILogger<ThrottleDriver>>(Microsoft.Extensions.Logging.Abstractions.NullLogger<ThrottleDriver>.Instance);
        Control = new FakeControl(FakeControl.SnapshotOf(
            connections: [new ConnectionConfig { Id = "sim", Plugin = "Simulator" }],
            locos: [new LocoConfig("gp9", 3204, "sim", true) { Name = "GP9" }], defaultThrottleConnection: "sim"));
        Control.DecodersReply = new DecodersReply("/decoders", null, [Sounder, Lights, Other]);
        Control.Definitions[Sounder.Id] = new DecoderDefinition(Sounder, [Short, Accel, Decel, Format, Direction, Effect, Maker], 2);
        Control.Definitions[Lights.Id] = new DecoderDefinition(Lights, [Effect], 0);
        Control.Definitions[Other.Id] = new DecoderDefinition(Other, [Short], 0);
        Control.ProgrammingDecoder = new Dictionary<int, byte> { [1] = 3, [3] = 0, [4] = 0, [7] = 1, [8] = 13, [29] = 6, [49] = 1 };
    }

    [TearDown]
    public async Task TearDownPage() {
        if (_session is not null) await _session.DisposeAsync();
        _session = null;
        await Ctx.DisposeAsync();
        await Control.DisposeAsync();
    }

    protected BunitNavigationManager Nav => (BunitNavigationManager)Ctx.Services.GetRequiredService<NavigationManager>();

    protected RailwaySession? Session => _session;

    protected async Task<RailwaySession> SessionAsync() => _session ??= await Sessions.ReadyAsync(Ctx, Control);

    protected async Task<IRenderedComponent<DecoderPage>> RenderAsync() {
        var session = await SessionAsync();
        Nav.NavigateTo("roster/gp9/decoder");
        var cut = Ctx.Render<DecoderPage>(p => {
            p.Add(c => c.Id, "gp9");
            p.AddCascadingValue(session.State!);
        });
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("select#dcc-decoder-choice, .dcc-decoder-nofiles"), Is.Not.Empty), Wait);
        return cut;
    }

    /// <summary>The page with the Sounder chosen and read.</summary>
    protected async Task<IRenderedComponent<DecoderPage>> ReadSounderAsync() {
        var cut = await RenderAsync();
        Choose(cut, Sounder);
        ReadAll(cut);
        cut.WaitForAssertion(() => Assert.That(ValueOf(cut, "Accel"), Is.EqualTo("0")), Wait);
        return cut;
    }

    protected void Choose(IRenderedComponent<DecoderPage> cut, DecoderInfo decoder) {
        cut.Find("select#dcc-decoder-choice").Change(decoder.Id);
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("table.dcc-decoder-settings"), Is.Not.Empty), Wait);
    }

    protected static void ReadAll(IRenderedComponent<DecoderPage> cut) => Button(cut, "Read all").Click();

    protected static AngleSharp.Dom.IElement Button(IRenderedComponent<DecoderPage> cut, string text) =>
        cut.FindAll("button").Single(b => b.TextContent.Trim() == text);

    protected static AngleSharp.Dom.IElement Row(IRenderedComponent<DecoderPage> cut, string label) =>
        cut.FindAll("table.dcc-decoder-settings tr[data-item]").Single(r => r.GetAttribute("data-item") == label);

    protected static string ValueOf(IRenderedComponent<DecoderPage> cut, string label) =>
        Row(cut, label).QuerySelector(".dcc-decoder-value-text")!.TextContent.Trim();
}

[TestFixture]
public class DecoderPageTests : DecoderPageFixture {
    [Test]
    public async Task The_loco_page_links_to_its_decoder_settings() {
        var session = await SessionAsync();
        Nav.NavigateTo("roster/gp9");
        var saved = Ctx.Render<LocoItem>(p => { p.Add(c => c.Id, "gp9"); p.AddCascadingValue(session.State!); });
        saved.WaitForAssertion(() => Assert.That(saved.Find("a[href='/roster/gp9/decoder']").TextContent.Trim(), Is.EqualTo("Decoder settings")), Wait);

        Nav.NavigateTo("add/locos");
        var adding = Ctx.Render<LocoItem>(p => p.AddCascadingValue(session.State!));
        adding.WaitForAssertion(() => Assert.That(adding.FindAll("h1"), Is.Not.Empty), Wait);
        Assert.That(adding.FindAll("a[href$='/decoder']"), Is.Empty);
    }

    [Test]
    public async Task The_newest_saved_copy_chooses_the_decoder() {
        var now = DateTimeOffset.UtcNow;
        Control.Snapshots.Add(new CvSnapshot("old", "gp9", 3204, now.AddDays(-2), Lights.Id, null, []));
        Control.Snapshots.Add(new CvSnapshot("new", "gp9", 3204, now.AddDays(-1), Sounder.Id, null, []));

        var cut = await RenderAsync();

        cut.WaitForAssertion(() => Assert.That(cut.Find("select#dcc-decoder-choice").GetAttribute("value"), Is.EqualTo(Sounder.Id)), Wait);
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("table.dcc-decoder-settings"), Is.Not.Empty), Wait);
    }

    [Test]
    public async Task No_choice_says_how_to_choose() {
        var cut = await RenderAsync();

        Assert.That(cut.Find(".dcc-decoder-choose").TextContent.Trim(), Is.EqualTo("Choose the decoder, or Identify it on the programming track"));
    }

    [Test]
    public async Task No_decoder_files_is_said() {
        Control.DecodersReply = new DecodersReply(null, "start the server with --decoders <folder>", []);

        var cut = await RenderAsync();

        Assert.That(cut.Find(".dcc-decoder-nofiles").TextContent.Trim(), Is.EqualTo("No decoder files: start the server with --decoders <folder>"));
        Assert.That(cut.FindAll("select#dcc-decoder-choice"), Is.Empty);
    }

    [Test]
    public async Task Identify_chooses_the_one_match() {
        Control.ProgrammingDecoder![8] = 13;
        var cut = await RenderAsync();

        Button(cut, "Identify").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("select#dcc-decoder-choice").GetAttribute("value"), Is.EqualTo(Other.Id)), Wait);
        Assert.That(Control.Calls.First(c => c.Method == "ReadCvsAsync").Args[0], Is.EqualTo(new[] { 8, 7 }));
    }

    [Test]
    public async Task Identify_narrows_to_several() {
        Control.ProgrammingDecoder![8] = 77;
        Control.ProgrammingDecoder[7] = 11;
        var cut = await RenderAsync();

        Button(cut, "Identify").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-decoder-identify").TextContent.Trim(), Is.EqualTo("2 decoders match: choose one")), Wait);
        var options = cut.FindAll("select#dcc-decoder-choice option").Select(o => o.GetAttribute("value")).Where(v => v != "").ToList();
        Assert.That(options, Is.EqualTo(new[] { Sounder.Id, Lights.Id }));

        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Show every decoder").Click();
        Assert.That(cut.FindAll("select#dcc-decoder-choice option").Count(o => o.GetAttribute("value") != ""), Is.EqualTo(3));
    }

    [Test]
    public async Task Identify_says_when_nothing_matches() {
        Control.ProgrammingDecoder![8] = 99;
        var cut = await RenderAsync();

        Button(cut, "Identify").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-decoder-identify").TextContent.Trim(),
            Is.EqualTo("No decoder file in your folder matches manufacturer 99, version 1")), Wait);
    }

    [Test]
    public async Task Read_all_reads_in_batches_and_shows_the_values() {
        var ten = Enumerable.Range(1, 10).Select(n => Number($"S{n}", n)).ToArray();
        Control.Definitions[Sounder.Id] = new DecoderDefinition(Sounder, [..ten, Accel], 0);
        Control.ProgrammingDecoder![3] = 12;
        var cut = await RenderAsync();
        Choose(cut, Sounder);

        ReadAll(cut);

        cut.WaitForAssertion(() => Assert.That(ValueOf(cut, "Accel"), Is.EqualTo("12")), Wait);
        var reads = Control.Calls.Where(c => c.Method == "ReadCvsAsync").Select(c => (List<int>)c.Args[0]!).ToList();
        Assert.That(reads, Is.EqualTo(new[] { new List<int> { 1, 2, 3, 4, 5, 6, 7, 8 }, new List<int> { 9, 10 } }));
        Assert.That(Row(cut, "Accel").QuerySelector(".dcc-decoder-where")!.TextContent.Trim(), Is.EqualTo("CV 3"));
    }

    [Test]
    public async Task Read_all_says_progress_and_stops_after_the_batch() {
        var ten = Enumerable.Range(1, 10).Select(n => Number($"S{n}", n)).ToArray();
        Control.Definitions[Sounder.Id] = new DecoderDefinition(Sounder, ten, 0);
        var cut = await RenderAsync();
        Choose(cut, Sounder);
        Control.HoldReads = new TaskCompletionSource();

        ReadAll(cut);
        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-decoder-progress").TextContent.Trim(), Is.EqualTo("Reading CVs: 0 of 10")), Wait);
        Button(cut, "Stop").Click();
        Control.HoldReads.SetResult();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".dcc-decoder-progress"), Is.Empty), Wait);
        Assert.That(Control.Calls.Count(c => c.Method == "ReadCvsAsync"), Is.EqualTo(1));
        Assert.That(ValueOf(cut, "S1"), Is.EqualTo("3"), "the batch in flight is kept");
        Assert.That(ValueOf(cut, "S9"), Is.EqualTo("not read"));
    }

    [Test]
    public async Task A_cv_that_fails_is_said_and_stays_not_read() {
        Control.CvFails = cv => cv == 3 ? "the decoder did not answer" : null;
        var cut = await RenderAsync();
        Choose(cut, Sounder);

        ReadAll(cut);

        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-decoder-failures").TextContent, Does.Contain("CV 3 not read: the decoder did not answer")), Wait);
        Assert.That((ValueOf(cut, "Accel"), ValueOf(cut, "Short Address")), Is.EqualTo(("not read", "3")));
    }

    [Test]
    public async Task A_value_that_is_no_choice_is_said() {
        Control.ProgrammingDecoder![49] = 7;
        var cut = await RenderAsync();
        Choose(cut, Sounder);

        ReadAll(cut);

        cut.WaitForAssertion(() => Assert.That(ValueOf(cut, "Headlight effect"), Is.EqualTo("7 (not one of this file's choices)")), Wait);
    }

    [Test] // final review: in a browser the drop-down shows the option whose value is the select's; that one must say the number
    public async Task A_value_that_is_no_choice_is_what_the_drop_down_shows() {
        Control.ProgrammingDecoder![49] = 7;
        var cut = await RenderAsync();
        Choose(cut, Sounder);

        ReadAll(cut);

        cut.WaitForAssertion(() => {
            var select = cut.Find("tr[data-item='Headlight effect'] select.dcc-decoder-edit, tr select.dcc-decoder-edit[aria-label='Headlight effect']");
            var value = select.GetAttribute("value");
            var shown = select.QuerySelectorAll("option").FirstOrDefault(o => o.GetAttribute("value") == value);
            Assert.That(shown?.TextContent.Trim(), Is.EqualTo("7 (not one of this file's choices)"), $"the select's value is '{value}'");
        }, Wait);
    }

    [Test] // R5 (§9): the title with the loco link; the groups down the side pick what is shown
    public async Task The_groups_down_the_side_pick_the_settings_shown() {
        var cut = await RenderAsync();
        Assert.That(cut.Find(".dcc-ptitle h1").TextContent, Is.EqualTo("Decoder settings · GP9"));
        Assert.That(cut.Find(".dcc-ptitle a[href='/roster/gp9']").TextContent.Trim(), Is.EqualTo("← GP9"));
        Choose(cut, Sounder);

        var groups = cut.FindAll(".dcc-decoder-groups button").Select(b => b.TextContent.Trim()).ToList();
        Assert.That(groups[0], Is.EqualTo("All settings 7"));
        Assert.That(groups, Does.Contain("Speed and motion 2").And.Contain("Lights 1"));
        cut.FindAll(".dcc-decoder-groups button").Single(b => b.TextContent.Trim() == "Speed and motion 2").Click();

        Assert.That(cut.FindAll("table.dcc-decoder-settings tr[data-item]").Select(r => r.GetAttribute("data-item")), Is.EqualTo(new[] { "Accel", "Decel" }));
        Assert.That(cut.Find(".dcc-decoder-groups button[aria-pressed=true]").TextContent.Trim(), Is.EqualTo("Speed and motion 2"));
    }

    [Test] // final review I3: a group the new decoder has none of goes back to All settings
    public async Task A_new_decoder_without_the_picked_group_shows_every_setting() {
        var cut = await RenderAsync();
        Choose(cut, Sounder);
        cut.FindAll(".dcc-decoder-groups button").Single(b => b.TextContent.Trim() == "Lights 1").Click();

        Control.Definitions[Other.Id] = new DecoderDefinition(Other, [Short, Accel], 0);
        Choose(cut, Other);

        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-decoder-groups button[aria-pressed=true]").TextContent.Trim(), Is.EqualTo("All settings 2")), Wait);
        Assert.That(cut.FindAll("table.dcc-decoder-settings tr[data-item]"), Has.Count.EqualTo(2));
    }

    [Test] // final review I2: the leaving question is above the columns, not below a long list on a phone
    public async Task The_leaving_question_comes_before_the_columns() {
        var cut = await ReadSounderAsync();
        Row(cut, "Accel").QuerySelector("input.dcc-decoder-edit")!.Change("9");
        Nav.NavigateTo("/roster");

        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".dcc-decoder-layout ~ * .dcc-confirm, .dcc-decoder-layout .dcc-confirm"), Is.Empty), Wait);
        Assert.That(cut.Markup.IndexOf("Leave without writing", StringComparison.Ordinal), Is.GreaterThan(0).And.LessThan(cut.Markup.IndexOf("dcc-decoder-layout", StringComparison.Ordinal)));
    }

    [Test]
    public async Task Find_looks_in_every_group() {
        var cut = await RenderAsync();
        Choose(cut, Sounder);
        cut.FindAll(".dcc-decoder-groups button").Single(b => b.TextContent.Trim() == "Lights 1").Click();

        cut.Find("input.dcc-decoder-find").Input("cel");

        Assert.That(cut.FindAll("table.dcc-decoder-settings tr[data-item]").Select(r => r.GetAttribute("data-item")), Is.EqualTo(new[] { "Accel", "Decel" }));
    }

    [Test]
    public async Task Settings_left_out_and_the_filter() {
        var cut = await RenderAsync();
        Choose(cut, Sounder);

        Assert.That(cut.Find(".dcc-decoder-leftout").TextContent.Trim(), Is.EqualTo("2 settings in this file can't be shown yet"));
        cut.Find("input.dcc-decoder-find").Input("cel");
        Assert.That(cut.FindAll("table.dcc-decoder-settings tr[data-item]").Select(r => r.GetAttribute("data-item")), Is.EqualTo(new[] { "Accel", "Decel" }));
    }

    [Test]
    public async Task Reading_uses_the_locos_connection() {
        var cut = await RenderAsync();
        Choose(cut, Sounder);

        ReadAll(cut);

        cut.WaitForAssertion(() => Assert.That(ValueOf(cut, "Accel"), Is.EqualTo("0")), Wait);
        Assert.That(Control.Calls.Where(c => c.Method == "ReadCvsAsync").Select(c => c.Args[1]).Distinct(), Is.EqualTo(new[] { "sim" }));
    }

    [Test]
    public async Task One_row_can_be_read() {
        var cut = await RenderAsync();
        Choose(cut, Sounder);

        Row(cut, "Accel").QuerySelector("button")!.Click();

        cut.WaitForAssertion(() => Assert.That(ValueOf(cut, "Accel"), Is.EqualTo("0")), Wait);
        Assert.That(Control.Calls.Single(c => c.Method == "ReadCvsAsync").Args[0], Is.EqualTo(new[] { 3 }));
    }

    [Test]
    public async Task Reading_is_off_on_the_layout() {
        var cut = await RenderAsync();
        Choose(cut, Sounder);

        cut.Find("input[value='layout']").Change("layout");

        Assert.That(Button(cut, "Read all").HasAttribute("disabled"), Is.True);
        Assert.That(Button(cut, "Identify").HasAttribute("disabled"), Is.True);
        Assert.That(cut.Find(".dcc-decoder-noread").TextContent.Trim(), Is.EqualTo("On the layout nothing can be read back: use the programming track to read"));
        Assert.That(cut.Find("label:has(input[value='layout'])").TextContent.Trim(), Is.EqualTo("On the layout (address 3204)"));
    }
}
