using System.Text.Json;
using AngleSharp.Dom;
using Bunit;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.Editing;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Radzen;
using static DCCRailway.Web.Test.Fakes.EventuallyExtensions;

namespace DCCRailway.Web.Test;

/// <summary>How the plan shows the railway: the display settings, saved as one SetDisplay with only the fields set.</summary>
[TestFixture]
public class DisplayFormTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private static readonly DisplayConfig Opened = new() { OccupiedColor = "#FF9300", WholeLayout = "yard" };

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession? _session;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _control = new FakeControl(With(Opened));
        _session = null;
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    private static RailwaySnapshot With(DisplayConfig? display) {
        var s = FakeControl.SnapshotOf();
        return s with { Config = s.Config with {
            Display = display,
            Panels = [new PanelConfig("yard", 2, 2, []) { Name = "Yard" }, new PanelConfig("main", 2, 2, [])]
        } };
    }

    [Test]
    public async Task The_form_has_no_route_fields() {
        var cut = await RenderAsync();
        Assert.That(cut.FindAll("label").Select(l => l.TextContent), Has.None.Contains("route").IgnoreCase);
    }

    [Test]
    public async Task It_opens_with_the_display_as_it_is() {
        var cut = await RenderAsync();

        Assert.Multiple(() => {
            Assert.That(Chosen(cut, "Occupied block shown as"), Is.EqualTo(""));
            Assert.That(Colour(cut, "Occupied block colour"), Is.EqualTo("#FF9300"));
            Assert.That(cut.FindAll("label").Select(l => l.TextContent), Has.None.Contains("unset leg"), "a turnout breaks the way it is not set");
            Assert.That(Chosen(cut, "Show numbers on the plan"), Is.EqualTo(""));
            Assert.That(Chosen(cut, "Whole-layout drawing"), Is.EqualTo("yard"));
            Assert.That(Field(cut, "Occupied block shown as").QuerySelector("option[value='']")!.TextContent.Trim(), Is.EqualTo("default (fill)"));
        });
    }

    [Test]
    public async Task Saving_sends_one_set_display_with_only_the_fields_set() {
        var cut = await RenderAsync();

        Act(() => Field(cut, "Occupied block shown as").Change("outline"));
        Act(() => Field(cut, "Show numbers on the plan").Change("false"));
        await SaveAsync(cut);

        Assert.That(Sent(), Is.EqualTo(Opened with { OccupiedStyle = "outline", ShowLabels = false }));
        cut.Eventually(() => Assert.That(cut.Find(".dcc-form-saved").TextContent.Trim(), Is.EqualTo("Saved.")), Wait);
    }

    [Test]
    public async Task Default_clears_a_field() {
        var cut = await RenderAsync();

        PickColour(cut, "Occupied block colour", null);
        Act(() => Field(cut, "Whole-layout drawing").Change(""));
        await SaveAsync(cut);

        Assert.That(Sent(), Is.EqualTo(new DisplayConfig()));
        var raw = ((ConfigEdit.SetDisplay)SentEdits().Single()).Item.GetRawText();
        Assert.That(raw, Is.EqualTo("{}"), "fields left out take their default");
    }

    [Test]
    public async Task A_refused_save_shows_the_checker() {
        _control.EditReply = EditResult.Refused([new ConfigMessage("display: occupiedColor colour '#123456' is refused", "railway", null)]);
        var cut = await RenderAsync();

        PickColour(cut, "Occupied block colour", "#123456");
        await SaveAsync(cut);

        cut.Eventually(() => Assert.That(cut.Find(".dcc-checker").TextContent, Does.Contain("occupiedColor colour '#123456'")), Wait);
        Assert.That(Colour(cut, "Occupied block colour"), Is.EqualTo("#123456"), "the choice is kept");
    }

    [Test]
    public async Task A_display_change_elsewhere_is_noticed() {
        var cut = await RenderAsync();
        Act(() => Field(cut, "Occupied block shown as").Change("outline"));

        await ChangeElsewhereAsync(Opened with { OccupiedColor = "#000000" });

        cut.Eventually(() => Assert.That(cut.Markup, Does.Contain("The plan's display was changed elsewhere after you opened it.")), Wait);
        Act(() => cut.FindAll("button").First(b => b.TextContent.Trim() == "Keep mine").Click());
        Assert.That(cut.Markup, Does.Not.Contain("changed elsewhere"));
        Assert.That(Chosen(cut, "Occupied block shown as"), Is.EqualTo("outline"), "the typing is kept");

        await ChangeElsewhereAsync(Opened with { OccupiedColor = "#111111" });
        cut.Eventually(() => Assert.That(cut.Markup, Does.Contain("changed elsewhere")), Wait);
        Act(() => cut.FindAll("button").First(b => b.TextContent.Trim() == "Load the new version").Click());
        Assert.That((Colour(cut, "Occupied block colour"), Chosen(cut, "Occupied block shown as")), Is.EqualTo(("#111111", "")));
    }

    [Test]
    public async Task Our_own_save_is_not_a_change_elsewhere() {
        var cut = await RenderAsync();
        Act(() => Field(cut, "Occupied block shown as").Change("outline"));
        await SaveAsync(cut);

        await ChangeElsewhereAsync(Opened with { OccupiedStyle = "outline" });

        await Task.Delay(100);
        Assert.That(cut.Markup, Does.Not.Contain("changed elsewhere"));
    }

    [Test]
    public async Task No_notice_while_our_own_save_is_on_its_way_back() {
        var cut = await RenderAsync();
        Act(() => Field(cut, "Occupied block shown as").Change("outline"));

        await SaveAsync(cut); // applied, but the server's push has not arrived: the snapshot still holds the old display

        Assert.That(cut.Markup, Does.Not.Contain("changed elsewhere"), "before the push");
        await _control.RaiseAsync(new ConfigChanged(new HashSet<string> { ConfigMessage.RailwayKind }, [])); // a push about something else
        await Task.Delay(100);
        Assert.That(cut.Markup, Does.Not.Contain("changed elsewhere"), "still waiting for our own display");
    }

    [Test]
    public async Task A_change_elsewhere_after_our_save_is_still_noticed() {
        var cut = await RenderAsync();
        Act(() => Field(cut, "Occupied block shown as").Change("outline"));
        await SaveAsync(cut);

        await ChangeElsewhereAsync(Opened with { OccupiedStyle = "outline", ShowLabels = true });

        cut.Eventually(() => Assert.That(cut.Markup, Does.Contain("changed elsewhere")), TimeSpan.FromSeconds(5));
    }

    // ---- helpers

    private async Task ChangeElsewhereAsync(DisplayConfig now) {
        _control.State = With(now);
        await _control.RaiseAsync(new ConfigChanged(new HashSet<string> { ConfigMessage.RailwayKind }, []));
    }

    private IReadOnlyList<ConfigEdit> SentEdits() => (IReadOnlyList<ConfigEdit>)_control.Calls.Last(c => c.Method == "EditAsync").Args[0]!;

    private DisplayConfig Sent() => JsonSerializer.Deserialize<DisplayConfig>(((ConfigEdit.SetDisplay)SentEdits().Single()).Item.GetRawText(), ApiJson.Options)!;

    private static IElement Field(IRenderedComponent<DisplayForm> cut, string label) {
        var l = cut.FindAll("label").FirstOrDefault(e => e.TextContent.Trim() == label) ?? throw new AssertionException($"no label '{label}'");
        return cut.Find($"[id='{l.GetAttribute("for")}']");
    }

    private static string? Value(IRenderedComponent<DisplayForm> cut, string label) => Field(cut, label).GetAttribute("value");

    /// <summary>The colour a colour picker shows, as #RRGGBB; null for none.</summary>
    private static string? Colour(IRenderedComponent<DisplayForm> cut, string label) => ColourPicking.Shown(cut.FindAll(".dcc-colour-field"), label);

    /// <summary>Picks a colour by typing its code into the picker; null presses None.</summary>
    private static void PickColour(IRenderedComponent<DisplayForm> cut, string label, string? colour) => ColourPicking.Pick(() => cut.FindAll(".dcc-colour-field"), label, colour);

    private static string Chosen(IRenderedComponent<DisplayForm> cut, string label) =>
        Field(cut, label).QuerySelector("option[selected]")?.GetAttribute("value") ?? "";

    private async Task SaveAsync(IRenderedComponent<DisplayForm> cut) {
        IElement? save = null;
        cut.Eventually(() => {
            save = cut.FindAll("button").First(b => b.TextContent.Trim() == "Save");
            Assert.That(save.HasAttribute("disabled"), Is.False);
        }, Wait);
        await cut.InvokeAsync(() => save!.Click());
        cut.Eventually(() => Assert.That(_control.Calls.Any(c => c.Method == "EditAsync"), Is.True), Wait);
    }

    private async Task<IRenderedComponent<DisplayForm>> RenderAsync() {
        _session = await Sessions.ReadyAsync(_ctx, _control);
        var cut = _ctx.Render<DisplayForm>(p => p.AddCascadingValue(_session.State!));
        cut.Eventually(() => Assert.That(cut.FindAll("label").Any(l => l.TextContent.Trim() == "Whole-layout drawing"), Is.True), Wait);
        return cut;
    }
}
