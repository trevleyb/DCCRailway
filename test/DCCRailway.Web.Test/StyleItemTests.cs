using DCCRailway.Web.Editing;
using System.Text.Json;
using AngleSharp.Dom;
using Bunit;
using Bunit.TestDoubles;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.Pages;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Radzen;
using static DCCRailway.Web.Test.Fakes.EventuallyExtensions;

namespace DCCRailway.Web.Test;

/// <summary>A style's page: made as a copy of another, or the layout's own edited, with a live preview and a contrast check.</summary>
[TestFixture]
public class StyleItemTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private static readonly StyleConfig Mine = new("mine", "Mine", "#7A3EC8", "#F4F1FA") { Radius = 4 };

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession? _session;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _ctx.Services.AddSingleton(new StyleChoice(new FakeDeviceStore()));
        var s = FakeControl.SnapshotOf();
        _control = new FakeControl(s with { Config = s.Config with { Styles = [Mine] } });
        _session = null;
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    [Test]
    public async Task Add_from_copies_the_style() {
        var cut = await RenderAsync("add/styles?from=heritage");
        Assert.Multiple(() => {
            Assert.That(Field(cut, "Id").GetAttribute("value") ?? "", Is.Empty);
            Assert.That(Field(cut, "Name").GetAttribute("value"), Is.EqualTo("Heritage copy"));
            Assert.That(Field(cut, "Accent").GetAttribute("value"), Is.EqualTo("#1e6b4a"));
            Assert.That(Checked(Box(cut, "Capital headings")), Is.True);
        });
    }

    [Test]
    public async Task Add_with_no_from_copies_cobalt() {
        var cut = await RenderAsync("add/styles");
        Assert.That(Field(cut, "Name").GetAttribute("value"), Is.EqualTo("Cobalt copy"));
    }

    [Test]
    public async Task Saving_sends_one_add_edit() {
        var cut = await RenderAsync("add/styles?from=cobalt");
        Type(cut, "Id", "club");
        Type(cut, "Name", "Club");
        Type(cut, "Accent", "#1e6b4a");
        await SaveAsync(cut);

        cut.Eventually(() => Assert.That(_control.Calls.Any(c => c.Method == "EditAsync"), Is.True), Wait);
        var edit = SentEdits().Single();
        Assert.That(edit, Is.InstanceOf<ConfigEdit.Add>());
        Assert.That(((ConfigEdit.Add)edit).Kind, Is.EqualTo(ConfigKind.Styles));
        var sent = Sent();
        Assert.That((sent.Id, sent.Name, sent.Accent, sent.Background, sent.Radius, sent.Glow),
            Is.EqualTo(("club", "Club", "#1E6B4A", "#F2F4F8", (int?)8, (bool?)null)));
    }

    [Test]
    public void Changing_the_accent_drops_the_copied_shades() {
        var copy = Styles.Default with { Id = "mine", Name = "Mine" };
        Assert.Multiple(() => {
            Assert.That(StyleFields.Recolour(copy, "#7A3EC8", copy.Background).Shades, Is.Null, "a new accent");
            Assert.That(StyleFields.Recolour(copy, copy.Accent, "#FFFFFF").Shades, Is.Null, "a new background");
            Assert.That(StyleFields.Recolour(copy, copy.Accent.ToLowerInvariant(), copy.Background).Shades, Is.EqualTo(copy.Shades), "the same colour typed another way");
        });
    }

    [Test]
    public void Changing_the_map_drops_the_copied_shades() {
        var copy = Styles.Find(null, "transit") with { Id = "mine", Name = "Mine" };
        Assert.Multiple(() => {
            Assert.That(StyleFields.Remap(copy, Styles.Lines).Shades, Is.Null);
            Assert.That(StyleFields.Remap(copy, Styles.Metro).Shades, Is.EqualTo(copy.Shades), "the same map");
        });
    }

    [Test]
    public void Clean_upper_cases_colours() {
        var c = StyleItem.Clean(new StyleConfig(" x ", " X ", "#7a3ec8", "#f4f1fa") { Map = Styles.Metro, TrackWest = "#c2255c", TrackEast = "#0b7480" });
        Assert.That((c.Id, c.Name, c.Accent, c.Background, c.TrackWest, c.TrackEast),
            Is.EqualTo(("x", "X", "#7A3EC8", "#F4F1FA", "#C2255C", "#0B7480")));
    }

    [Test]
    public void Clean_drops_defaults() {
        var c = StyleItem.Clean(Mine with { Radius = 12, Glow = true, Shadows = true, CapitalHeadings = false, Note = "  ", Map = Styles.Lines });
        Assert.That((c.Radius, c.Glow, c.Shadows, c.CapitalHeadings, c.Note, c.Map),
            Is.EqualTo(((int?)null, (bool?)null, (bool?)null, (bool?)null, (string?)null, (string?)null)));
    }

    [Test]
    public void Clean_drops_metro_colours_on_lines() {
        var c = StyleItem.Clean(Mine with { TrackWest = "#C2255C", TrackEast = "#0B7480" });
        Assert.That((c.TrackWest, c.TrackEast), Is.EqualTo(((string?)null, (string?)null)));
    }

    [Test]
    public async Task Metro_map_shows_the_two_line_colours() {
        var cut = await RenderAsync("settings/styles/mine");
        Assert.That(HasLabel(cut, "Westbound line") || HasLabel(cut, "Eastbound line"), Is.False);
        Act(() => Radio(cut, "Metro map").Change(true));
        cut.Eventually(() => Assert.That(HasLabel(cut, "Westbound line") && HasLabel(cut, "Eastbound line"), Is.True), Wait);
        Act(() => Radio(cut, "Lines").Change(true));
        cut.Eventually(() => Assert.That(HasLabel(cut, "Westbound line"), Is.False), Wait);
    }

    [Test]
    public async Task Dark_mode_is_chosen_with_three_buttons_and_light_is_left_out_on_save() {
        var cut = await RenderAsync("add/styles?from=cobalt");
        var legend = cut.FindAll("legend").SingleOrDefault(l => l.TextContent.Trim() == "Dark mode");
        Assert.That(legend, Is.Not.Null, "a Dark mode choice");
        var labels = legend!.ParentElement!.QuerySelectorAll("label").Select(l => l.TextContent.Trim());
        Assert.That(labels, Is.EqualTo(new[] { "Off", "On", "Follow the device" }));
        Assert.That(Checked(Radio(cut, "Follow the device")), Is.True, "a copy of Cobalt follows the device");
        Type(cut, "Id", "club");
        Act(() => Radio(cut, "Off").Change(true));
        await SaveAsync(cut);
        cut.Eventually(() => Assert.That(_control.Calls.Any(c => c.Method == "EditAsync"), Is.True), Wait);
        Assert.That(Sent().Mode, Is.Null, "light is the default, so it is left out");
        Assert.That(StyleItem.Clean(Mine with { Mode = Styles.Dark }).Mode, Is.EqualTo(Styles.Dark));
    }

    [Test]
    public async Task Corners_shows_its_value() {
        var cut = await RenderAsync("settings/styles/mine");
        Assert.That(cut.Find(".dcc-style-corners-value").TextContent.Trim(), Is.EqualTo("4 px"));
        Type(cut, "Corners", "9");
        cut.Eventually(() => Assert.That(cut.Find(".dcc-style-corners-value").TextContent.Trim(), Is.EqualTo("9 px")), Wait);
    }

    [Test]
    public async Task Undo_my_edits_puts_back_the_opened_style() {
        var cut = await RenderAsync("settings/styles/mine");
        Type(cut, "Accent", "#1e6b4a");
        cut.Eventually(() => Assert.That(Field(cut, "Accent").GetAttribute("value"), Is.EqualTo("#1e6b4a")), Wait);
        Act(() => Button(cut, "Undo my edits").Click());
        cut.Eventually(() => Assert.That(Field(cut, "Accent").GetAttribute("value"), Is.EqualTo("#7a3ec8")), Wait);
    }

    [Test]
    public async Task Contrast_line_warns_for_a_mid_grey_accent() {
        var cut = await RenderAsync("settings/styles/mine");
        Type(cut, "Accent", "#808080");
        cut.Eventually(() => Assert.That(cut.Find(".dcc-style-contrast").TextContent.Trim(),
            Is.EqualTo("Text on the accent: 4.1 to 1, hard to read. Try a darker or lighter accent.")), Wait);
    }

    [Test]
    public async Task Contrast_line_for_cobalt_is_easy_to_read() {
        var cut = await RenderAsync("add/styles?from=cobalt");
        Assert.That(cut.Find(".dcc-style-contrast").TextContent.Trim(), Is.EqualTo("Text on the accent: 6.1 to 1, easy to read."));
    }

    [Test]
    public async Task Background_contrast_line_warns_for_a_dark_background() {
        var cut = await RenderAsync("settings/styles/mine");
        Assert.That(cut.Find(".dcc-style-contrast--bg").TextContent.Trim(), Is.EqualTo("Text on the background: 5.7 to 1, easy to read."));
        Type(cut, "Background", "#333333");
        cut.Eventually(() => Assert.That(cut.Find(".dcc-style-contrast--bg").TextContent.Trim(),
            Is.EqualTo("Text on the background: 1.3 to 1, hard to read. Try a lighter background.")), Wait);
    }

    [Test]
    public async Task A_dark_style_previews_dark_only() {
        var cut = await RenderAsync("settings/styles/mine");
        Assert.That(cut.FindAll(".dcc-style-preview"), Has.Count.EqualTo(1), "a light style: one preview");
        Assert.That(cut.FindAll(".dcc-style-preview-caption"), Is.Empty);
        Act(() => Radio(cut, "On").Change(true));
        var darkBg = StyleTokens.Of(Mine, dark: true).Single(kv => kv.Key == "--dcc-bg").Value;
        cut.Eventually(() => {
            var previews = cut.FindAll(".dcc-style-preview");
            Assert.That(previews, Has.Count.EqualTo(1));
            Assert.That(previews[0].GetAttribute("style"), Does.Contain($"--dcc-bg:{darkBg};"));
        }, Wait);
    }

    [Test]
    public async Task A_dark_style_lists_its_dark_contrast() {
        var cut = await RenderAsync("settings/styles/mine");
        Assert.That(cut.FindAll(".dcc-style-contrast--dark"), Is.Empty, "a light style has no dark check");
        Act(() => Radio(cut, "Follow the device").Change(true));
        cut.Eventually(() => Assert.That(cut.Find(".dcc-style-contrast--dark").TextContent.Trim(),
            Does.Match(@"^Accent text on dark: \d+\.\d to 1, easy to read\.$")), Wait);
    }

    [Test] // deferred minor of the dark mode review: a very dark accent's fills lose their edges on the dark panel
    public async Task A_very_dark_accent_warns_its_fills_are_faint_in_dark() {
        var cut = await RenderAsync("settings/styles/mine");
        Act(() => Radio(cut, "Follow the device").Change(true));
        cut.Eventually(() => Assert.That(cut.FindAll(".dcc-style-contrast--fill"), Is.Empty, "the usual accent's fills show"), Wait);

        Type(cut, "Accent", "#101820");

        cut.Eventually(() => Assert.That(cut.Find(".dcc-style-contrast--fill").TextContent.Trim(),
            Does.Match(@"^Accent fills on dark: \d+\.\d to 1 against the panel, their edges hard to see\. Try a lighter accent\.$")), Wait);
    }

    [Test]
    public async Task Preview_follows_the_fields() {
        var cut = await RenderAsync("settings/styles/mine");
        Assert.That(cut.Find(".dcc-style-preview").GetAttribute("style"), Does.Contain("--dcc-accent:#7A3EC8;"));
        Type(cut, "Accent", "#1e6b4a");
        cut.Eventually(() => Assert.That(cut.Find(".dcc-style-preview").GetAttribute("style"), Does.Contain("--dcc-accent:#1E6B4A;")), Wait);
    }

    [Test]
    public async Task Built_in_ids_cannot_be_edited() {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        Nav.NavigateTo("settings/styles/cobalt");
        var cut = _ctx.Render<StyleItem>(p => {
            p.Add(c => c.Id, "cobalt");
            p.AddCascadingValue(_session!.State!);
        });
        cut.Eventually(() => Assert.That(cut.Markup, Does.Contain("There is no style cobalt on this layout.")), Wait);
    }

    // ---- helpers

    private BunitNavigationManager Nav => (BunitNavigationManager)_ctx.Services.GetRequiredService<NavigationManager>();

    private IReadOnlyList<ConfigEdit> SentEdits() => (IReadOnlyList<ConfigEdit>)_control.Calls.Last(c => c.Method == "EditAsync").Args[0]!;

    private StyleConfig Sent() => JsonSerializer.Deserialize<StyleConfig>(SentEdits().Last() switch {
        ConfigEdit.Add a    => a.Item.GetRawText(),
        ConfigEdit.Update u => u.Item.GetRawText(),
        var e               => throw new AssertionException(e.ToString())
    }, ApiJson.Options)!;

    private static bool HasLabel(IRenderedComponent<StyleItem> cut, string label) => cut.FindAll("label").Any(e => e.TextContent.Trim() == label);

    private static IElement Field(IRenderedComponent<StyleItem> cut, string label) {
        var l = cut.FindAll("label").FirstOrDefault(e => e.TextContent.Trim() == label) ?? throw new AssertionException($"no label '{label}' in {cut.Markup}");
        return cut.Find($"[id='{l.GetAttribute("for")}']");
    }

    private static IElement Box(IRenderedComponent<StyleItem> cut, string label) =>
        cut.FindAll("label").FirstOrDefault(e => e.TextContent.Trim() == label)?.QuerySelector("input[type=checkbox]")
        ?? throw new AssertionException($"no checkbox '{label}' in {cut.Markup}");

    private static IElement Radio(IRenderedComponent<StyleItem> cut, string label) =>
        cut.FindAll("label").FirstOrDefault(e => e.TextContent.Trim() == label)?.QuerySelector("input[type=radio]")
        ?? throw new AssertionException($"no radio '{label}' in {cut.Markup}");

    private static bool Checked(IElement input) => input.HasAttribute("checked");

    private static void Type(IRenderedComponent<StyleItem> cut, string label, string value) {
        Act(() => {
            var input = Field(cut, label);
            try {
                input.Input(value);
            } catch (MissingEventHandlerException) {
                input.Change(value);
            }
        });
    }

    private static IElement Button(IRenderedComponent<StyleItem> cut, string text) =>
        cut.FindAll("button").FirstOrDefault(b => b.TextContent.Trim() == text) ?? throw new AssertionException($"no button '{text}' in {cut.Markup}");

    private static async Task SaveAsync(IRenderedComponent<StyleItem> cut) {
        IElement? save = null;
        cut.Eventually(() => {
            save = Button(cut, "Save");
            Assert.That(save.HasAttribute("disabled"), Is.False, "Save is enabled");
        }, Wait);
        await cut.InvokeAsync(() => save!.Click());
    }

    private async Task<IRenderedComponent<StyleItem>> RenderAsync(string address) {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        Nav.NavigateTo(address);
        var parts = address.Split('?')[0].Trim('/').Split('/');
        var id = parts[0] == "add" ? null : Uri.UnescapeDataString(parts[2]);
        var cut = _ctx.Render<StyleItem>(p => {
            if (id is not null) p.Add(c => c.Id, id);
            p.AddCascadingValue(_session!.State!);
        });
        cut.Eventually(() => Assert.That(HasLabel(cut, "Id"), Is.True), Wait);
        return cut;
    }
}
