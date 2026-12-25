using AngleSharp.Dom;
using Bunit;
using DCCRailway.Service.Config;
using DCCRailway.Web.Pages;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Radzen;

namespace DCCRailway.Web.Test;

/// <summary>Settings › Appearance: the styles, built in then the layout's own, and which one this device uses.</summary>
[TestFixture]
public class AppearancePageTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private static readonly StyleConfig Mine = new("mine", "Mine", "#7A3EC8", "#F4F1FA");

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private FakeDeviceStore _store = null!;
    private PlayedSounds _player = null!;

    private sealed class PlayedSounds : ISoundPlayer {
        public List<Sound> Played { get; } = [];

        public ValueTask PlayAsync(Sound sound) {
            Played.Add(sound);
            return ValueTask.CompletedTask;
        }
    }
    private RailwaySession? _session;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _store = new FakeDeviceStore();
        _ctx.Services.AddSingleton(new StyleChoice(_store));
        _ctx.Services.AddSingleton(new SoundPrefs(_store));
        _player = new PlayedSounds();
        _ctx.Services.AddSingleton<ISoundPlayer>(_player);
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

    private async Task<IRenderedComponent<Appearance>> RenderAsync() {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        var cut = _ctx.Render<Appearance>(p => p.AddCascadingValue(_session.State));
        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".dcc-style-row"), Is.Not.Empty), Wait);
        return cut;
    }

    private static IElement Row(IRenderedComponent<Appearance> cut, string name) =>
        cut.FindAll(".dcc-style-row").Single(r => r.QuerySelector(".dcc-style-name")!.TextContent.Trim() == name);

    private static IElement? UseButton(IElement row) => row.QuerySelector("button.dcc-style-use");

    private static string ThisDevice(IElement row) => row.QuerySelector("td:last-child")!.TextContent.Trim();

    [Test]
    public async Task Lists_the_four_built_in_then_the_layouts_own() {
        var cut = await RenderAsync();
        var rows = cut.FindAll(".dcc-style-row");
        Assert.Multiple(() => {
            Assert.That(rows.Select(r => r.QuerySelector(".dcc-style-name")!.TextContent.Trim()),
                Is.EqualTo(new[] { "Signal orange", "Cobalt", "Heritage", "Transit", "Mine" }));
            Assert.That(rows.Take(4).Select(r => r.QuerySelector(".dcc-style-kind")!.TextContent.Trim()), Is.All.EqualTo("Built in"));
            Assert.That(rows[4].QuerySelector("a.dcc-style-edit")!.GetAttribute("href"), Is.EqualTo("settings/styles/mine"));
            Assert.That(rows[1].QuerySelectorAll(".dcc-swatch").Select(s => s.GetAttribute("aria-label")),
                Is.EqualTo(new[] { "Accent #2952E3", "Background #F2F4F8", "Track #3F4E63" }));
        });
    }

    [Test]
    public async Task Cobalt_is_in_use_when_nothing_is_picked() {
        var cut = await RenderAsync();
        Assert.Multiple(() => {
            Assert.That(ThisDevice(Row(cut, "Cobalt")), Is.EqualTo("In use on this device"));
            Assert.That(Row(cut, "Cobalt").QuerySelector(".dcc-style-inuse")!.ClassList, Does.Contain("dcc-pill--soft"), "a soft chip, not a button");
            Assert.That(UseButton(Row(cut, "Cobalt")), Is.Null);
            Assert.That(UseButton(Row(cut, "Heritage"))!.TextContent.Trim(), Is.EqualTo("Use on this device"));
            Assert.That(Row(cut, "Cobalt").ClassList, Does.Contain("is-selected"));
        });
    }

    [Test]
    public async Task Use_on_this_device_keeps_the_pick() {
        var cut = await RenderAsync();
        UseButton(Row(cut, "Heritage"))!.Click();
        cut.WaitForAssertion(() => {
            Assert.That(_store.Values.GetValueOrDefault(StyleChoice.Key), Is.EqualTo("heritage"));
            Assert.That(ThisDevice(Row(cut, "Heritage")), Is.EqualTo("In use on this device"));
            Assert.That(UseButton(Row(cut, "Cobalt"))!.TextContent.Trim(), Is.EqualTo("Use on this device"));
        }, Wait);
    }

    [Test]
    public async Task A_removed_style_shows_cobalt_in_use() {
        _store.Values[StyleChoice.Key] = "gone";
        var cut = await RenderAsync();
        cut.WaitForAssertion(() => Assert.That(ThisDevice(Row(cut, "Cobalt")), Is.EqualTo("In use on this device")), Wait);
        Assert.That(cut.FindAll(".dcc-style-row .dcc-style-inuse"), Has.Count.EqualTo(1));
    }

    [Test]
    public async Task The_styles_table_has_the_prototypes_columns() {
        var cut = await RenderAsync();
        var table = cut.Find("table.dcc-list[data-kind='styles']");
        Assert.Multiple(() => {
            Assert.That(table.QuerySelectorAll("th").Select(h => h.TextContent.Trim()), Is.EqualTo(new[] { "Colours", "Style", "Kind", "", "This device" }));
            Assert.That(Row(cut, "Cobalt").QuerySelector(".dcc-style-kind")!.ClassList, Does.Contain("dcc-pill--grey"));
            Assert.That(Row(cut, "Mine").QuerySelector(".dcc-style-kind")!.TextContent.Trim(), Is.EqualTo("Yours"));
            Assert.That(Row(cut, "Mine").QuerySelector(".dcc-style-kind")!.ClassList, Does.Contain("dcc-pill--soft"));
            Assert.That(Row(cut, "Mine").QuerySelectorAll(".dcc-style-actions a").Select(a => a.TextContent.Trim()), Is.EqualTo(new[] { "Make a copy", "Edit" }));
            Assert.That(cut.Find(".dcc-style-note").TextContent.Trim(),
                Is.EqualTo("Each device picks its own style. The four built in are always there; copy one to make your own."));
        });
    }

    [Test]
    public async Task Your_style_can_be_edited_from_its_name_on_a_phone() {
        var cut = await RenderAsync();
        Assert.Multiple(() => {
            Assert.That(Row(cut, "Mine").QuerySelector("td:nth-child(2) a.dcc-style-edit-phone")!.GetAttribute("href"), Is.EqualTo("settings/styles/mine"));
            Assert.That(Row(cut, "Cobalt").QuerySelector("a.dcc-style-edit-phone"), Is.Null, "built in: nothing to edit");
        });
    }

    [Test]
    public async Task The_plan_card_shows_the_styles_route_look() {
        var cut = await RenderAsync();
        var card = cut.Find(".dcc-style-plan");
        Assert.Multiple(() => {
            Assert.That(card.QuerySelector(".dcc-card-h")!.TextContent, Does.StartWith("How Cobalt draws the plan"));
            Assert.That(card.QuerySelector(".dcc-card-h")!.TextContent, Does.Contain("Built-in styles: make a copy to change these"));
            Assert.That(card.QuerySelectorAll(".dcc-vopt").Select(o => o.TextContent.Trim()), Is.EqualTo(new[] { "Soft band", "Dark line", "Not shown" }));
            Assert.That(card.QuerySelectorAll(".dcc-vopt").Select(o => o.GetAttribute("aria-checked")), Is.EqualTo(new[] { "true", "false", "false" }));
            Assert.That(card.QuerySelectorAll(".dcc-vopt").Select(o => o.HasAttribute("disabled")), Is.All.True, "a built-in style cannot change");
        });
    }

    [Test]
    public async Task Picking_a_route_look_saves_your_style() {
        _store.Values[StyleChoice.Key] = "mine";
        var cut = await RenderAsync();
        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-style-plan .dcc-card-h").TextContent, Does.StartWith("How Mine draws the plan")), Wait);
        Assert.That(cut.Find(".dcc-style-plan .dcc-card-h").TextContent, Does.Not.Contain("Built-in"));
        cut.FindAll(".dcc-vopt").Single(o => o.TextContent.Trim() == "Dark line").Click();
        cut.WaitForAssertion(() => Assert.That(SentStyle().RouteLook, Is.EqualTo(Styles.Line)), Wait);
    }

    [Test]
    public async Task The_preview_shows_the_light_words_and_the_dark_mode() {
        var cut = await RenderAsync();
        var card = cut.Find(".dcc-style-preview-card");
        Assert.Multiple(() => {
            Assert.That(card.QuerySelector(".dcc-card-h")!.TextContent.Trim(), Is.EqualTo("Preview · Cobalt"));
            Assert.That(card.QuerySelectorAll(".dcc-lampline .dcc-lamp-text").Select(l => l.TextContent.Trim()), Is.EqualTo(new[] { "On", "Off", "Not known" }));
            Assert.That(card.QuerySelectorAll(".dcc-b").Select(b => b.TextContent.Trim()), Is.EqualTo(new[] { "Selected", "Button", "Stop" }));
            var mode = card.QuerySelector("select.dcc-style-mode")!;
            Assert.That(mode.QuerySelectorAll("option").Select(o => o.TextContent.Trim()), Is.EqualTo(new[] { "Light", "Dark", "Follow the device" }));
            Assert.That(mode.HasAttribute("disabled"), Is.True, "built in");
        });
    }

    [Test]
    public async Task The_dark_mode_of_your_style_is_saved() {
        _store.Values[StyleChoice.Key] = "mine";
        var cut = await RenderAsync();
        cut.WaitForAssertion(() => Assert.That(cut.Find("select.dcc-style-mode").HasAttribute("disabled"), Is.False), Wait);
        cut.Find("select.dcc-style-mode").Change(Styles.Dark);
        cut.WaitForAssertion(() => Assert.That(SentStyle().Mode, Is.EqualTo(Styles.Dark)), Wait);
    }

    private StyleConfig SentStyle() {
        var edits = (IReadOnlyList<DCCRailway.Service.Config.ConfigEdit>)_control.Calls.Last(c => c.Method == "EditAsync").Args[0]!;
        var item = edits.Last() switch {
            DCCRailway.Service.Config.ConfigEdit.Update u => u.Item.GetRawText(),
            var e => throw new AssertionException(e.ToString())
        };
        return System.Text.Json.JsonSerializer.Deserialize<StyleConfig>(item, DCCRailway.Service.Api.ApiJson.Options)!;
    }

    [Test]
    public async Task Make_a_copy_links_to_add_from() {
        var cut = await RenderAsync();
        Assert.Multiple(() => {
            Assert.That(Row(cut, "Transit").QuerySelector("a.dcc-style-copy")!.GetAttribute("href"), Is.EqualTo("add/styles?from=transit"));
            Assert.That(cut.FindAll("a").Single(a => a.TextContent.Trim() == "Add a style").GetAttribute("href"), Is.EqualTo("add/styles"));
        });
    }

    [Test]
    public async Task Preview_carries_the_tokens_and_hides_from_readers() {
        _store.Values[StyleChoice.Key] = "mine"; // no mode: always light, so the preview carries its light set
        var cut = await RenderAsync();
        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-style-preview").GetAttribute("style"), Does.Contain("--dcc-accent:#7A3EC8;")), Wait);
        var preview = cut.Find(".dcc-style-preview");
        Assert.Multiple(() => {
            Assert.That(preview.QuerySelector(".dcc-visually-hidden")!.TextContent.Trim(), Is.EqualTo("Preview of Mine"));
            Assert.That(preview.QuerySelector(".dcc-style-preview-body")!.GetAttribute("aria-hidden"), Is.EqualTo("true"));
            Assert.That(preview.QuerySelectorAll("button, a, input, [tabindex]"), Is.Empty);
        });
    }

    [Test]
    public async Task A_style_that_follows_the_device_previews_in_the_pages_own_colours() {
        var cut = await RenderAsync(); // Cobalt follows the device
        Assert.That(cut.Find(".dcc-style-preview").HasAttribute("style"), Is.False);
    }

    [Test]
    public async Task Settings_links_to_appearance() {
        _session = await Sessions.ReadyAsync(_ctx, _control);
        var cut = _ctx.Render<Settings>(p => p.AddCascadingValue(_session.State));
        cut.WaitForAssertion(() => {
            var tab = cut.FindAll("nav.dcc-settings-tabs a").Single(a => a.TextContent.Trim() == "Appearance");
            Assert.That(tab.GetAttribute("href"), Is.EqualTo("settings/appearance"));
        }, Wait);
    }

    [Test]
    public async Task Sounds_are_on_and_turning_them_off_is_kept_on_this_device() {
        var cut = await RenderAsync();
        var toggle = cut.Find("#dcc-sounds-on");
        Assert.That(toggle.HasAttribute("checked"), Is.True);

        await cut.InvokeAsync(() => toggle.Change(false));

        Assert.That(_store.Values.GetValueOrDefault(SoundPrefs.Key), Is.EqualTo("off"));
        cut.WaitForAssertion(() => Assert.That(cut.Find("#dcc-sounds-on").HasAttribute("checked"), Is.False), Wait);
        Assert.That(_player.Played, Is.Empty);
    }

    [Test]
    public async Task Turning_sounds_on_plays_the_start_up_sound() {
        _store.Values[SoundPrefs.Key] = "off";
        var cut = await RenderAsync();
        cut.WaitForAssertion(() => Assert.That(cut.Find("#dcc-sounds-on").HasAttribute("checked"), Is.False), Wait);

        await cut.InvokeAsync(() => cut.Find("#dcc-sounds-on").Change(true));

        Assert.That(_player.Played, Is.EqualTo(new[] { Sound.Start }));
        Assert.That(_store.Values, Does.Not.ContainKey(SoundPrefs.Key));
    }
}
