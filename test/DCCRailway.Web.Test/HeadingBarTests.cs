using DCCRailway.Service.Config;
using AngleSharp.Dom;
using Bunit;
using DCCRailway.Controller.Connections;
using DCCRailway.Service.Api;
using DCCRailway.Web.State;
using DCCRailway.Web.Shell;
using DCCRailway.Web.Test.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Radzen;

namespace DCCRailway.Web.Test;

/// <summary>The heading bar across the top of every page (2026-12-23 refresh): logo, layout switcher, connection lamps, clock,
/// power, Stop all. Power and Stop all behaviour is in ShellTests (they render the whole shell).</summary>
[TestFixture]
public class HeadingBarTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private FakeDeviceStore _store = null!;
    private FakeTimeProvider _clock = null!;
    private RailwaySession? _session;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _store = new FakeDeviceStore();
        _ctx.Services.AddSingleton(new DCCRailway.Web.State.StyleChoice(_store));
        _clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 23, 10, 42, 5, TimeSpan.Zero));
        _clock.SetLocalTimeZone(TimeZoneInfo.Utc);
        _ctx.Services.AddSingleton<TimeProvider>(_clock);
        _control = new FakeControl();
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    private void Railway(string? layout, params (string Id, ConnectionState State)[] connections) {
        var snapshot = FakeControl.SnapshotOf();
        _control.State = snapshot with {
            Config = snapshot.Config with { Name = layout },
            Connections = connections.Select(c => new ConnectionSnapshot(c.Id, "Simulator", c.State, true, null)).ToList(),
        };
    }

    private async Task<IRenderedComponent<MainLayout>> RenderAsync() {
        _session = await Sessions.ReadyAsync(_ctx, _control);
        return _ctx.Render<MainLayout>(l => l.Add(x => x.Body, b => b.AddMarkupContent(0, "<p>The page</p>")));
    }

    private static IElement Bar(IRenderedComponent<MainLayout> cut) => cut.Find("header.dcc-heading");

    [Test]
    public async Task The_bar_shows_logo_name_switcher_clock_power_and_stop_all() {
        Railway("Demo layout", ("sim", ConnectionState.Connected));
        var cut = await RenderAsync();
        var bar = Bar(cut);
        Assert.Multiple(() => {
            Assert.That(bar.QuerySelector("svg.dcc-logo"), Is.Not.Null);
            Assert.That(bar.QuerySelector(".dcc-heading-brand")!.TextContent, Does.Contain("DCCRailway"));
            Assert.That(bar.QuerySelector("button.dcc-switcher")!.TextContent, Does.Contain("Demo layout"));
            Assert.That(bar.QuerySelector(".dcc-clock")!.TextContent, Is.EqualTo("10:42"));
            Assert.That(bar.QuerySelector("button.dcc-power"), Is.Not.Null);
            Assert.That(bar.QuerySelector("button.dcc-stop-all")!.ClassList, Does.Contain("dcc-b--stop"));
            Assert.That(cut.FindAll(".dcc-topbar"), Is.Empty, "the old bar is gone from the full app");
        });
    }

    [Test]
    public async Task Up_to_four_connections_each_get_a_lamp() {
        Railway("x", ("sim", ConnectionState.Connected), ("simB", ConnectionState.Faulted), ("nce", ConnectionState.Connecting));
        var cut = await RenderAsync();
        var lamps = Bar(cut).QuerySelectorAll(".dcc-heading-conns > .dcc-lampline");
        Assert.That(lamps.Select(l => (l.TextContent.Trim(), l.QuerySelector(".dcc-lampdot")!.ClassName.Split(' ').Last())), Is.EqualTo(new[] {
            ("onsim", "dcc-lampdot--on"), ("offsimB", "dcc-lampdot--off"), ("not knownnce", "dcc-lampdot--unknown") }));
    }

    [Test]
    public async Task More_than_four_connections_become_a_count_linking_to_connections() {
        Railway("x", ("a", ConnectionState.Connected), ("b", ConnectionState.Connected), ("c", ConnectionState.Connected),
            ("d", ConnectionState.Connected), ("e", ConnectionState.Connected), ("f", ConnectionState.Faulted));
        var cut = await RenderAsync();
        var count = Bar(cut).QuerySelector("a.dcc-heading-count")!;
        Assert.Multiple(() => {
            Assert.That(count.GetAttribute("href"), Is.EqualTo("connections"));
            Assert.That(count.TextContent, Does.Contain("5 linked").And.Contain("1 not"));
            Assert.That(Bar(cut).QuerySelectorAll(".dcc-heading-conns > .dcc-lampline"), Is.Empty, "one lamp each only up to four");
        });
    }

    [Test]
    public async Task No_connections_show_no_lamps() {
        Railway("x");
        var cut = await RenderAsync();
        Assert.That(Bar(cut).QuerySelectorAll(".dcc-heading-conns *"), Is.Empty);
    }

    [Test]
    public async Task The_clock_shows_hours_and_minutes_and_moves_on() {
        Railway("x");
        var cut = await RenderAsync();
        Assert.That(Bar(cut).QuerySelector(".dcc-clock")!.TextContent, Is.EqualTo("10:42"));
        _clock.Advance(TimeSpan.FromMinutes(1));
        cut.WaitForAssertion(() => Assert.That(Bar(cut).QuerySelector(".dcc-clock")!.TextContent, Is.EqualTo("10:43")), Wait);
    }

    [TestCase(true, "Power on", "dcc-b--good", "Turn power off")]
    [TestCase(false, "Power off", "dcc-b--danger", "Turn power on")]
    public async Task The_power_button_shows_the_state_and_says_what_a_tap_does(bool power, string text, string cls, string action) {
        var snapshot = FakeControl.SnapshotOf();
        _control.State = snapshot with { Connections = [new ConnectionSnapshot("sim", "Simulator", ConnectionState.Connected, power, null)] };
        var cut = await RenderAsync();
        var button = Bar(cut).QuerySelector("button.dcc-power")!;
        Assert.Multiple(() => {
            Assert.That(button.QuerySelector(".dcc-power-state")!.TextContent.Trim(), Is.EqualTo(text));
            Assert.That(button.ClassList, Does.Contain(cls));
            Assert.That(button.QuerySelector(".dcc-power-action")!.TextContent.Trim(), Is.EqualTo(action));
        });
    }

    [Test]
    public async Task Power_says_the_styles_words() {
        var snapshot = FakeControl.SnapshotOf();
        var mine = Styles.Default with { Id = "mine", Name = "Mine", Words = new StyleWords { Power = "live-dead" } };
        _control.State = snapshot with {
            Config = snapshot.Config with { Styles = [mine] },
            Connections = [new ConnectionSnapshot("sim", "Simulator", ConnectionState.Connected, true, null)],
        };
        _store.Values[DCCRailway.Web.State.StyleChoice.Key] = "mine";
        var cut = await RenderAsync();
        cut.WaitForAssertion(() => Assert.That(Bar(cut).QuerySelector(".dcc-power-state")!.TextContent.Trim(), Is.EqualTo("Power live")), Wait);
    }

    [Test]
    public async Task The_switcher_lists_layout_sets_and_switches() {
        Railway("Demo");
        _control.LayoutList = new LayoutsReply(true, "demo", [
            new LayoutInfo("test", "Test layout", null, true, null, false), new LayoutInfo("demo", "Demo layout", null, true, null, true)]);
        var cut = await RenderAsync();
        Bar(cut).QuerySelector("button.dcc-switcher")!.Click();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".dcc-switcher-menu .dcc-switcher-item").Select(b => (b.QuerySelector("b")!.TextContent.Trim(), b.GetAttribute("aria-current"))),
            Is.EqualTo(new[] { ("Test layout", (string?)null), ("Demo layout", "true") })), Wait);
        Assert.That(cut.Find(".dcc-switcher-menu a").GetAttribute("href"), Is.EqualTo("layouts"));
        cut.FindAll(".dcc-switcher-menu .dcc-switcher-item")[0].Click();
        Assert.That(_control.Calls.Any(c => c.Method == "SwitchLayoutAsync"), Is.False, "switching stops every train: it asks first");
        Assert.That(cut.Find(".dcc-switcher-menu .dcc-switcher-ask").TextContent, Does.Contain("Switching stops every train and loads 'Test layout'"));
        cut.FindAll(".dcc-switcher-menu button").Single(b => b.TextContent.Trim() == "Switch").Click();
        cut.WaitForAssertion(() => Assert.That(_control.Calls.Single(c => c.Method == "SwitchLayoutAsync").Args, Is.EqualTo(new object?[] { "test" })), Wait);
    }

    [Test] // R4b (prototype §4b): a lamp for the check and when it was saved; the loaded one says Loaded
    public async Task Each_layout_in_the_switcher_has_a_lamp_and_when_it_was_saved() {
        Railway("Demo");
        var saved = DateTimeOffset.Now.AddDays(-30);
        _control.LayoutList = new LayoutsReply(true, "demo", [
            new LayoutInfo("test", "Test layout", null, true, null, false),
            new LayoutInfo("demo", "Demo layout", saved, true, null, true),
            new LayoutInfo("club", "Club layout", saved, false, "t14 has no address", false)]);
        var cut = await RenderAsync();
        Bar(cut).QuerySelector("button.dcc-switcher")!.Click();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".dcc-switcher-menu .dcc-switcher-item"), Has.Count.EqualTo(3)), Wait);

        var items = cut.FindAll(".dcc-switcher-menu .dcc-switcher-item");
        string Lamp(int i) => items[i].QuerySelector(".dcc-lampdot")!.ClassName!;
        string Said(int i) => items[i].QuerySelector(".dcc-switcher-saved")!.TextContent.Trim();
        Assert.Multiple(() => {
            Assert.That(Said(0), Is.EqualTo("Never"));
            Assert.That(Said(1), Is.EqualTo("Loaded"));
            Assert.That(Said(2), Is.EqualTo(DCCRailway.Web.Pages.Layouts.SavedText(saved, DateTimeOffset.Now, TimeZoneInfo.Local)));
            Assert.That(Lamp(0), Does.Contain("dcc-lampdot--on"));
            Assert.That(Lamp(2), Does.Contain("dcc-lampdot--off"));
            Assert.That(items[2].HasAttribute("disabled"), Is.True, "one with a problem cannot be switched to");
            Assert.That(items[2].GetAttribute("title"), Is.EqualTo("t14 has no address"));
        });
    }

    [Test]
    public async Task The_switcher_without_sets_offers_manage_layouts() {
        Railway("Demo");
        _control.LayoutList = new LayoutsReply(false, "layout", [new LayoutInfo("layout", "Demo", null, true, null, true)]);
        var cut = await RenderAsync();
        Bar(cut).QuerySelector("button.dcc-switcher")!.Click();
        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-switcher-menu a").TextContent.Trim(), Is.EqualTo("Manage layouts…")), Wait);
        Assert.That(cut.FindAll(".dcc-switcher-menu .dcc-switcher-item"), Is.Empty, "nothing to switch to");
    }

    [Test]
    public async Task A_long_layout_name_is_cut_with_its_full_name_on_hover() {
        const string name = "The Chelsea and Balmain Railway and Tramway Company, as modelled in 1934";
        Railway(name);
        var cut = await RenderAsync();
        var label = Bar(cut).QuerySelector("button.dcc-switcher .dcc-switcher-name")!;
        Assert.That(label.GetAttribute("title"), Is.EqualTo(name));
    }
}
