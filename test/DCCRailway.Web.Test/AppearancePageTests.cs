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
    private RailwaySession? _session;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _store = new FakeDeviceStore();
        _ctx.Services.AddSingleton(new StyleChoice(_store));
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

    private static IElement UseButton(IElement row) => row.QuerySelector("button.dcc-style-use")!;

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
                Is.EqualTo(new[] { "Accent #2952E3", "Background #EDF1F7", "Track #3F4E63" }));
        });
    }

    [Test]
    public async Task Cobalt_is_in_use_when_nothing_is_picked() {
        var cut = await RenderAsync();
        var use = UseButton(Row(cut, "Cobalt"));
        Assert.Multiple(() => {
            Assert.That(use.TextContent.Trim(), Is.EqualTo("In use on this device"));
            Assert.That(use.GetAttribute("aria-pressed"), Is.EqualTo("true"));
            Assert.That(UseButton(Row(cut, "Heritage")).TextContent.Trim(), Is.EqualTo("Use on this device"));
            Assert.That(UseButton(Row(cut, "Heritage")).GetAttribute("aria-pressed"), Is.EqualTo("false"));
        });
    }

    [Test]
    public async Task Use_on_this_device_keeps_the_pick() {
        var cut = await RenderAsync();
        UseButton(Row(cut, "Heritage")).Click();
        cut.WaitForAssertion(() => {
            Assert.That(_store.Values.GetValueOrDefault(StyleChoice.Key), Is.EqualTo("heritage"));
            Assert.That(UseButton(Row(cut, "Heritage")).TextContent.Trim(), Is.EqualTo("In use on this device"));
            Assert.That(UseButton(Row(cut, "Cobalt")).TextContent.Trim(), Is.EqualTo("Use on this device"));
        }, Wait);
    }

    [Test]
    public async Task A_removed_style_shows_cobalt_in_use() {
        _store.Values[StyleChoice.Key] = "gone";
        var cut = await RenderAsync();
        cut.WaitForAssertion(() => Assert.That(UseButton(Row(cut, "Cobalt")).GetAttribute("aria-pressed"), Is.EqualTo("true")), Wait);
        Assert.That(cut.FindAll("button.dcc-style-use[aria-pressed=true]"), Has.Count.EqualTo(1));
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
    public async Task A_device_style_previews_light_and_dark() {
        var cut = await RenderAsync(); // Cobalt follows the device
        var darkBg = StyleTokens.Of(Styles.Default, dark: true).Single(kv => kv.Key == "--dcc-bg").Value;
        var previews = cut.FindAll(".dcc-style-preview");
        Assert.Multiple(() => {
            Assert.That(previews, Has.Count.EqualTo(2));
            Assert.That(previews[0].GetAttribute("style"), Does.Contain("--dcc-bg:#EDF1F7;"));
            Assert.That(previews[1].GetAttribute("style"), Does.Contain($"--dcc-bg:{darkBg};"));
            Assert.That(cut.FindAll(".dcc-style-preview-caption").Select(c => c.TextContent.Trim()), Is.EqualTo(new[] { "Light", "Dark" }));
        });
    }

    [Test]
    public async Task Preview_carries_the_tokens_and_hides_from_readers() {
        var cut = await RenderAsync();
        var preview = cut.Find(".dcc-style-preview");
        Assert.Multiple(() => {
            Assert.That(preview.GetAttribute("style"), Does.Contain("--dcc-accent:#2952E3;"));
            Assert.That(preview.QuerySelector(".dcc-visually-hidden")!.TextContent.Trim(), Is.EqualTo("Preview of Cobalt"));
            Assert.That(preview.QuerySelector(".dcc-style-preview-body")!.GetAttribute("aria-hidden"), Is.EqualTo("true"));
            Assert.That(preview.QuerySelectorAll("button, a, input, [tabindex]"), Is.Empty);
        });
    }

    [Test]
    public async Task Settings_links_to_appearance() {
        _session = await Sessions.ReadyAsync(_ctx, _control);
        var cut = _ctx.Render<Settings>(p => p.AddCascadingValue(_session.State));
        cut.WaitForAssertion(() => {
            var section = cut.Find("section.dcc-appearance-link");
            Assert.That(section.QuerySelector("h2")!.TextContent.Trim(), Is.EqualTo("Appearance"));
            Assert.That(section.QuerySelector("a")!.GetAttribute("href"), Is.EqualTo("settings/appearance"));
        }, Wait);
    }
}
