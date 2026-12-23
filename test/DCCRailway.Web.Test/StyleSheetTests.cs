using Bunit;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.Shell;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Radzen;

namespace DCCRailway.Web.Test;

/// <summary>The style sheet both shells carry: this device's pick of style, as CSS custom properties, kept current.</summary>
[TestFixture]
public class StyleSheetTests {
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
        _ctx.Services.AddSingleton(TimeProvider.System);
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

    private async Task<IRenderedComponent<StyleSheet>> RenderAsync() {
        _session = await Sessions.ReadyAsync(_ctx, _control);
        return _ctx.Render<StyleSheet>(p => p.Add(x => x.State, _session.State));
    }

    private static string Sheet(IRenderedComponent<StyleSheet> cut) => cut.Find("style#dcc-style").TextContent;

    [Test]
    public async Task No_pick_shows_cobalt() {
        var cut = await RenderAsync();
        cut.WaitForAssertion(() => Assert.That(Sheet(cut), Does.Contain("--dcc-accent:#2952E3;")), Wait);
    }

    [Test]
    public async Task A_stored_pick_is_used() {
        _store.Values[StyleChoice.Key] = "heritage";
        var cut = await RenderAsync();
        cut.WaitForAssertion(() => Assert.That(Sheet(cut), Does.Contain("--dcc-accent:#1E6B4A;")), Wait);
    }

    [Test]
    public async Task StyleChoice_falls_back_to_cobalt_for_an_unknown_id() {
        _store.Values[StyleChoice.Key] = "gone";
        var cut = await RenderAsync();
        cut.WaitForAssertion(() => Assert.That(Sheet(cut), Does.Contain("--dcc-accent:#2952E3;")), Wait);
        Assert.That(_store.Values[StyleChoice.Key], Is.EqualTo("gone"));
    }

    [Test]
    public async Task Using_a_style_changes_the_sheet_at_once() {
        var cut = await RenderAsync();
        var choice = _ctx.Services.GetRequiredService<StyleChoice>();
        await cut.InvokeAsync(() => choice.UseAsync("transit"));
        cut.WaitForAssertion(() => Assert.That(Sheet(cut), Does.Contain("--dcc-accent:#0B7480;")), Wait);
        Assert.That(_store.Values[StyleChoice.Key], Is.EqualTo("transit"));
    }

    [Test]
    public async Task An_own_style_edited_elsewhere_restyles_at_once() {
        _store.Values[StyleChoice.Key] = "mine";
        var cut = await RenderAsync();
        cut.WaitForAssertion(() => Assert.That(Sheet(cut), Does.Contain("--dcc-accent:#7A3EC8;")), Wait);

        _control.State = _control.State with { Config = _control.State.Config with { Styles = [Mine with { Accent = "#1E6B4A" }] } };
        await _control.RaiseAsync(new ConfigChanged(new HashSet<string> { "styles" }, []));

        cut.WaitForAssertion(() => Assert.That(Sheet(cut), Does.Contain("--dcc-accent:#1E6B4A;")), Wait);
    }

    [Test]
    public async Task The_throttle_shell_has_the_sheet_too() {
        _session = await Sessions.ReadyAsync(_ctx, _control);
        var cut = _ctx.Render<ThrottleLayout>(layout => layout.Add(l => l.Body, page => page.AddMarkupContent(0, "<p>The throttle</p>")));
        cut.WaitForAssertion(() => Assert.That(cut.Find("style#dcc-style").TextContent, Does.Contain("--dcc-accent:#2952E3;")), Wait);
    }

    [Test]
    public async Task The_main_shell_has_the_sheet() {
        _session = await Sessions.ReadyAsync(_ctx, _control);
        var cut = _ctx.Render<MainLayout>(layout => layout.Add(l => l.Body, page => page.AddMarkupContent(0, "<p>A page</p>")));
        cut.WaitForAssertion(() => Assert.That(cut.Find("style#dcc-style").TextContent, Does.Contain("--dcc-accent:#2952E3;")), Wait);
    }

    // A railway whose state can't be read still gets a style (the top bar says what went wrong): built-in styles only.
    [Test]
    public async Task A_failing_snapshot_still_styles_the_page() {
        _store.Values[StyleChoice.Key] = "heritage";
        _session = await Sessions.ReadyAsync(_ctx, _control);
        _control.SnapshotError = new NullReferenceException("a bug");
        var cut = _ctx.Render<StyleSheet>(p => p.Add(x => x.State, _session.State));
        cut.WaitForAssertion(() => Assert.That(Sheet(cut), Does.Contain("--dcc-accent:#1E6B4A;")), Wait);
    }
}
