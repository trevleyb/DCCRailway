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

    [Test]
    public async Task The_throttle_shell_has_power_and_stop_all_but_no_pages() {
        _session = await Sessions.ReadyAsync(_ctx, _control);

        var cut = Render();

        cut.Eventually(() => Assert.That(cut.Find("main").TextContent, Does.Contain("The throttle")), Wait);
        Assert.That(cut.FindAll(".dcc-topbar nav"), Is.Empty);
        Assert.That(cut.Find(".dcc-topbar button.dcc-stop-all"), Is.Not.Null);
        Assert.That(cut.Find(".dcc-topbar button.dcc-power"), Is.Not.Null);
        Assert.That(cut.FindAll("a.dcc-layout-name"), Is.Empty, "the layout name is not a link to Layouts");
        Assert.That(cut.Find(".dcc-layout-name").TextContent, Is.Not.Empty);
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
}
