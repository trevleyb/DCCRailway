using Bunit;
using DCCRailway.Web.Shell;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Radzen;

namespace DCCRailway.Web.Test.Throttle;

/// <summary>The throttle app's shell: the railway's power and Stop all, no pages, and a token from the link.</summary>
[TestFixture]
public class ThrottleLayoutTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession? _session;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _ctx.Services.AddSingleton(new DCCRailway.Web.State.StyleChoice(new DCCRailway.Web.Test.Fakes.FakeDeviceStore()));
        _ctx.Services.AddSingleton<TimeProvider>(new Microsoft.Extensions.Time.Testing.FakeTimeProvider()); // the heading bar's clock
        _control = new FakeControl();
        _session = null;
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    private IRenderedComponent<ThrottleLayout> Render() =>
        _ctx.Render<ThrottleLayout>(layout => layout.Add(l => l.Body, page => page.AddMarkupContent(0, "<p>The throttle</p>")));

    [Test] // R7b: the driver page's bar is the new heading bar, with the layout's name, power and Stop all only
    public async Task The_driver_bar_has_power_and_stop_all_only() {
        _session = await Sessions.ReadyAsync(_ctx, _control);
        var cut = Render();

        cut.Eventually(() => Assert.That(cut.Find("main").TextContent, Does.Contain("The throttle")), Wait);
        Assert.Multiple(() => {
            Assert.That(cut.FindAll(".dcc-topbar"), Is.Empty, "the old bar is gone");
            Assert.That(cut.FindAll(".dcc-heading button.dcc-stop-all"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll(".dcc-heading button.dcc-power"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll(".dcc-heading .dcc-switcher"), Is.Empty, "no layout switching on the throttle port");
            Assert.That(cut.FindAll(".dcc-heading .dcc-heading-find"), Is.Empty, "no Find: the pages it finds are not here");
            Assert.That(cut.Find(".dcc-heading .dcc-heading-layout").TextContent.Trim(), Is.Not.Empty, "the layout's name, as words");
        });
    }

    [Test]
    public void A_link_token_signs_the_throttle_app_in() {
        var tokens = new FakeTokenStore();
        _ctx.Services.AddSingleton<ITokenStore>(tokens);
        _session = Sessions.New(_control, new FakeServerHandler { Accepted = "tt" }, tokens);
        _ctx.Services.AddSingleton(_session);
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("#token=tt");

        var cut = Render();

        cut.Eventually(() => Assert.That(_session.Status, Is.EqualTo(SessionStatus.Ready)), Wait);
        cut.Eventually(() => Assert.That(cut.Find("main").TextContent, Does.Contain("The throttle")), Wait);
        Assert.That(tokens.Token, Is.EqualTo("tt"));
        Assert.That(nav.Uri, Is.EqualTo(nav.BaseUri), "the token is gone from the address bar, and never went to sign in");
    }

    [Test] // review I3: a phone has no tab bar on /drive, so the driver bar keeps Sign out (dcc.css keeps .dcc-heading--driver .dcc-sign-out)
    public async Task The_driver_bar_is_marked_so_a_phone_keeps_sign_out() {
        _session = await Sessions.ReadyAsync(_ctx, _control);
        var cut = Render();
        cut.Eventually(() => Assert.That(cut.Find("header.dcc-heading").ClassList, Does.Contain("dcc-heading--driver")), Wait);
        var css = File.ReadAllText(Path.Combine(Repo.Root, "src", "DCCRailway.Web", "wwwroot", "css", "dcc.css"));
        Assert.That(css, Does.Contain(".dcc-heading--driver .dcc-sign-out"));
    }
}
