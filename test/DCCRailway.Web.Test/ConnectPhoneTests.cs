using Bunit;
using DCCRailway.Service.Api;
using DCCRailway.Web.Components;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Radzen;
using static DCCRailway.Web.Test.Fakes.EventuallyExtensions;

namespace DCCRailway.Web.Test;

/// <summary>"Connect a phone": a QR code for the throttle port and one for the full app, shown only while open.</summary>
[TestFixture]
public class ConnectPhoneTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    /// <summary>A throttle token no text on the page could hold by chance.</summary>
    private const string ThrottleToken = "zq7-throttle-key";

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private FakeTokenStore _tokens = null!;
    private RailwaySession _session = null!;

    [SetUp]
    public async Task SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _tokens = new FakeTokenStore { Token = "t" };
        _ctx.Services.AddSingleton<ITokenStore>(_tokens);
        _control = new FakeControl();
        _control.Addresses = new ServerAddressesReply(["http://192.168.1.20:8080/"], ["http://192.168.1.20:8081/"], ThrottleToken);
        _session = await Sessions.ReadyAsync(_ctx, _control);
    }

    [TearDown]
    public async Task TearDown() {
        await _ctx.DisposeAsync();
        await _session.DisposeAsync();
        await _control.DisposeAsync();
    }

    private IRenderedComponent<ConnectPhone> Render() => _ctx.Render<ConnectPhone>(p => p.AddCascadingValue(_session.State!));

    private static IRenderedComponent<ConnectPhone> Open(IRenderedComponent<ConnectPhone> cut) {
        Act(() => cut.Find("button.dcc-connect-phone-open").Click());
        return cut;
    }

    private static IReadOnlyList<string> Captions(IRenderedComponent<ConnectPhone> cut) =>
        cut.FindAll(".dcc-phone-code figcaption").Select(c => c.TextContent.Trim()).ToList();

    [Test]
    public void The_codes_show_only_while_the_panel_is_open() {
        var cut = Render();
        Assert.That(cut.FindAll("svg"), Is.Empty);
        Assert.That(_control.Calls.Where(c => c.Method == nameof(FakeControl.ServerAddressesAsync)), Is.Empty, "nothing asked until opened");

        Open(cut);
        cut.Eventually(() => Assert.That(cut.FindAll(".dcc-phone-code svg"), Has.Count.EqualTo(2)), Wait);
        Act(() => cut.Find("button.dcc-connect-phone-close").Click());

        Assert.That(cut.FindAll("svg"), Is.Empty);
    }

    [Test]
    public void The_throttle_code_carries_the_throttle_token_and_the_app_code_the_signed_in_token() {
        var cut = Open(Render());

        cut.Eventually(() => Assert.That(Captions(cut), Is.EqualTo(new[] {
            "Throttle — for drivers http://192.168.1.20:8081/", "Full app http://192.168.1.20:8080/" })), Wait);
        Assert.That(cut.Markup, Does.Contain(PhoneLinks.Svg(PhoneLinks.Link("http://192.168.1.20:8081/", ThrottleToken))));
        Assert.That(cut.Markup, Does.Contain(PhoneLinks.Svg(PhoneLinks.Link("http://192.168.1.20:8080/", "t"))));
        Assert.That(cut.Find(".dcc-connect-phone").TextContent, Does.Not.Contain(ThrottleToken).And.Not.Contain("#token"), "no token as text");
        Assert.That(cut.FindAll(".dcc-phone-code [role=img]").Select(e => e.GetAttribute("aria-label")),
            Is.EqualTo(new[] { "QR code: open the throttle on a phone", "QR code: open the full app on a phone" }));
    }

    [Test]
    public void With_no_token_the_codes_carry_none() {
        _tokens.Token = null;
        _control.Addresses = new ServerAddressesReply(["http://192.168.1.20:8080/"], ["http://192.168.1.20:8081/"], null);
        var cut = Open(Render());

        cut.Eventually(() => Assert.That(cut.FindAll(".dcc-phone-code svg"), Has.Count.EqualTo(2)), Wait);
        Assert.That(cut.Markup, Does.Contain(PhoneLinks.Svg("http://192.168.1.20:8081/")));
        Assert.That(cut.Markup, Does.Contain(PhoneLinks.Svg("http://192.168.1.20:8080/")));
    }

    [Test]
    public void It_says_the_code_is_the_token() {
        var cut = Open(Render());

        cut.Eventually(() => Assert.That(cut.Find(".dcc-connect-phone").TextContent,
            Does.Contain("Anyone who scans a code can use the railway as you can: the code is the token.")), Wait);
    }

    [Test]
    public void Several_addresses_offer_a_choice() {
        _control.Addresses = new ServerAddressesReply(["http://192.168.1.20:8080/", "http://10.0.0.5:8080/"],
            ["http://192.168.1.20:8081/", "http://10.0.0.5:8081/"], "tt");
        var cut = Open(Render());
        cut.Eventually(() => Assert.That(cut.Find("select.dcc-phone-address").GetAttribute("aria-label") ?? cut.Find("label[for]").TextContent, Does.Contain("Address")), Wait);

        Act(() => cut.Find("select.dcc-phone-address").Change("10.0.0.5"));

        cut.Eventually(() => Assert.That(Captions(cut), Is.EqualTo(new[] { "Throttle — for drivers http://10.0.0.5:8081/", "Full app http://10.0.0.5:8080/" })), Wait);
    }

    [Test]
    public void No_reachable_address_says_how_to_fix_it() {
        _control.Addresses = new ServerAddressesReply([], [], "tt");
        var cut = Open(Render());

        cut.Eventually(() => Assert.That(cut.Find(".dcc-connect-phone").TextContent, Does.Contain(
            "This server listens only on this computer, so a phone cannot reach it. Start it on all addresses: --port 8080 (the throttle "
            + "port is then 8081), or --urls http://0.0.0.0:8080 --throttle-urls http://0.0.0.0:8081.")), Wait);
        Assert.That(cut.FindAll("svg"), Is.Empty);
    }

    [Test]
    public void No_throttle_port_says_so_how_to_turn_it_on_and_still_offers_the_app() {
        _control.Addresses = new ServerAddressesReply(["http://192.168.1.20:8080/"], [], null, ThrottlePort: false);
        var cut = Open(Render());

        cut.Eventually(() => Assert.That(cut.FindAll(".dcc-phone-code svg"), Has.Count.EqualTo(1)), Wait);
        Assert.That(cut.Find(".dcc-phone-no-throttle").TextContent.Trim(), Is.EqualTo(
            "The throttle port is off. Start the server with --port <n> (the throttle port is then n+1), or add --throttle-urls http://0.0.0.0:<port>."));
        Assert.That(Captions(cut), Is.EqualTo(new[] { "Full app http://192.168.1.20:8080/" }));
    }

    [Test]
    public void A_throttle_port_on_this_computer_only_says_so_not_that_it_is_off() {
        _control.Addresses = new ServerAddressesReply(["http://192.168.1.20:8080/"], [], "tt", ThrottlePort: true);
        var cut = Open(Render());

        cut.Eventually(() => Assert.That(cut.FindAll(".dcc-phone-code svg"), Has.Count.EqualTo(1)), Wait);
        Assert.That(cut.Find(".dcc-phone-no-throttle").TextContent.Trim(), Is.EqualTo(
            "The throttle port listens only on this computer, so a phone cannot reach it. Start it with --throttle-urls http://0.0.0.0:<port>."));
    }

    [Test]
    public void Addresses_that_cannot_be_read_say_why() {
        _control.OnThrottle = (method, _) => method == nameof(FakeControl.ServerAddressesAsync) ? throw new InvalidOperationException("server unavailable") : Task.CompletedTask;
        var cut = Open(Render());

        cut.Eventually(() => Assert.That(cut.Find(".dcc-connect-phone [role=alert]").TextContent, Does.Contain("server unavailable")), Wait);
    }
}
