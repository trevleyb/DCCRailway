using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace DCCRailway.Web.E2E;

/// <summary>
/// The web app in a real browser against a real dcc-server on the simulator. The demo layout's turnouts t1 and t2 are both
/// closed at start-up. Every wait is one of Playwright's auto-waiting assertions; there are no fixed sleeps.
/// </summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class SmokeTests {
    private const string Token = "s3cret";

    /// <summary>The banner and the chips' "not known" follow up to 12 s of silence: 15 s to see them.</summary>
    private static readonly LocatorAssertionsToBeVisibleOptions WithinLostLink = new() { Timeout = 15_000 };

    private readonly List<IBrowserContext> _contexts = [];

    [TearDown]
    public async Task CloseContextsAsync() {
        foreach (var context in _contexts) await context.DisposeAsync();
        _contexts.Clear();
    }

    [Test]
    public async Task Sign_in_throw_a_turnout_and_see_it_in_a_second_browser() {
        await using var server = await ServerProcess.StartAsync(token: Token);
        var a = await NewPageAsync();
        var watchA = Watch(a, server);
        await a.GotoAsync(server.Url);
        await SignInAsync(a, Token);
        var chipA = Chip(a, "t1");
        await Expect(chipA).ToContainTextAsync("closed");

        var b = await NewPageAsync(); // a separate browser profile
        await b.GotoAsync(server.Url + "/status");
        await SignInAsync(b, Token);
        var chipB = Chip(b, "t1");
        await Expect(chipB).ToContainTextAsync("closed");

        await chipA.ClickAsync();
        await Expect(chipA).ToContainTextAsync("thrown");
        await Expect(chipB).ToContainTextAsync("thrown");
        await Expect(chipA).ToHaveAccessibleNameAsync("Turnout t1, thrown");

        Assert.That(watchA.ConsoleErrors, Is.Empty, "browser console errors");
        Assert.That(watchA.ForeignRequests, Is.Empty, "requests to a host other than the server");
    }

    [Test]
    public async Task A_wrong_token_is_refused_with_a_message() {
        await using var server = await ServerProcess.StartAsync(token: Token);
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url);
        await SignInAsync(page, "wrong");
        await Expect(page.GetByRole(AriaRole.Alert)).ToContainTextAsync("That token was not accepted");
        await Expect(page.GetByLabel("Access token")).ToBeVisibleAsync();
    }

    [Test]
    public async Task Refreshing_a_deep_link_loads_the_app() {
        await using var server = await ServerProcess.StartAsync(token: null);
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/status");
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Layout status" })).ToBeVisibleAsync();
        await page.ReloadAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Layout status" })).ToBeVisibleAsync();
        await Expect(Chip(page, "t1")).ToContainTextAsync("closed");
    }

    [Test]
    public async Task Stopping_the_server_shows_the_banner_and_not_known() {
        await using var server = await ServerProcess.StartAsync(token: null);
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/status");
        await Expect(Chip(page, "t1")).ToContainTextAsync("closed");

        await server.StopAsync();

        await Expect(page.GetByText("Lost the link to the server")).ToBeVisibleAsync(WithinLostLink);
        await Expect(Chip(page, "t1")).ToContainTextAsync("not known");
        await Expect(Chip(page, "t2")).ToContainTextAsync("not known");
        Directory.CreateDirectory(E2ERun.ScreenshotFolder);
        await Screenshot(page, "status-lost-link.png");

        // Stop all stays usable with no link, and says when it did not get through.
        await page.GetByRole(AriaRole.Button, new() { Name = "Stop all" }).ClickAsync();
        await Expect(page.Locator(".rz-notification-item")).ToContainTextAsync("Stop all failed");
    }

    [Test]
    public async Task With_no_token_the_app_opens_on_the_status_page() {
        await using var server = await ServerProcess.StartAsync(token: null);
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url);
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Layout status" })).ToBeVisibleAsync();
        await Expect(page).ToHaveURLAsync(server.Url + "/status");
        await Expect(page.GetByText("2 turnouts, 0 thrown, 0 not known")).ToBeVisibleAsync();
        await Expect(page.GetByLabel("Access token")).ToHaveCountAsync(0);
    }

    [Test]
    public async Task After_signing_in_a_reload_stays_signed_in() {
        await using var server = await ServerProcess.StartAsync(token: Token);
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url);
        await SignInAsync(page, Token);
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Layout status" })).ToBeVisibleAsync();

        await page.ReloadAsync();

        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Layout status" })).ToBeVisibleAsync();
        await Expect(Chip(page, "t1")).ToContainTextAsync("closed");
        await Expect(page.GetByLabel("Access token")).ToHaveCountAsync(0);
    }

    [Test]
    public async Task A_new_server_on_the_same_port_brings_the_page_back_without_a_reload() {
        await using var server = await ServerProcess.StartAsync(token: Token);
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url);
        await SignInAsync(page, Token);
        await Expect(Chip(page, "t1")).ToContainTextAsync("closed");
        var banner = page.GetByText("Lost the link to the server");

        await server.StopAsync();
        await Expect(banner).ToBeVisibleAsync(WithinLostLink);
        await Expect(Chip(page, "t1")).ToContainTextAsync("not known");

        await server.StartAgainAsync();

        await Expect(banner).ToBeHiddenAsync();
        await Expect(Chip(page, "t1")).ToContainTextAsync("closed");
        await Expect(Chip(page, "t2")).ToContainTextAsync("closed");
        await Expect(page.GetByText("2 turnouts, 0 thrown, 0 not known")).ToBeVisibleAsync();
        await Expect(page.GetByLabel("Access token")).ToHaveCountAsync(0);
    }

    [Test]
    public async Task Stop_all_and_the_power_button_work_without_an_error() {
        await using var server = await ServerProcess.StartAsync(token: null);
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/status");
        await Expect(Chip(page, "t1")).ToContainTextAsync("closed");
        var powerState = page.Locator(".dcc-power-state");

        await page.GetByRole(AriaRole.Button, new() { Name = "Stop all" }).ClickAsync();

        await page.GetByRole(AriaRole.Button, new() { Name = "Turn power on" }).ClickAsync();
        await Expect(powerState).ToHaveTextAsync("Power on");
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Turn power off" })).ToBeEnabledAsync();

        await page.GetByRole(AriaRole.Button, new() { Name = "Turn power off" }).ClickAsync();
        await Expect(powerState).ToHaveTextAsync("Power off");
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Turn power on" })).ToBeEnabledAsync();

        // Stop all and both power calls have returned by now: any failure would have been notified.
        await Expect(page.Locator(".rz-notification-item")).ToHaveCountAsync(0);
    }

    [Test]
    public async Task On_a_phone_nothing_overflows_sideways() {
        await using var server = await ServerProcess.StartAsync(token: null);
        var page = await NewPageAsync(new ViewportSize { Width = 390, Height = 844 });
        await page.GotoAsync(server.Url + "/status");
        await Expect(Chip(page, "t2")).ToContainTextAsync("closed");
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Stop all" })).ToBeVisibleAsync();

        var scrollWidth = await page.EvaluateAsync<int>("document.documentElement.scrollWidth");
        Assert.That(scrollWidth, Is.EqualTo(390), "the page is wider than the phone's screen");
    }

    [Test]
    public async Task Screenshots_of_the_status_and_sign_in_pages() {
        await using var server = await ServerProcess.StartAsync(token: Token);
        Directory.CreateDirectory(E2ERun.ScreenshotFolder);

        var signIn = await NewPageAsync(new ViewportSize { Width = 1280, Height = 800 });
        await signIn.GotoAsync(server.Url);
        await Expect(signIn.GetByLabel("Access token")).ToBeVisibleAsync();
        // The heading takes the focus on navigation, but is not a control: it has no focus ring.
        var heading = signIn.GetByRole(AriaRole.Heading, new() { Name = "DCCRailway" });
        await Expect(heading).ToBeFocusedAsync();
        Assert.That(await heading.EvaluateAsync<string>("h => getComputedStyle(h).outlineStyle"), Is.EqualTo("none"));
        await Screenshot(signIn, "sign-in.png");

        await SignInAsync(signIn, Token);
        await Expect(Chip(signIn, "t2")).ToContainTextAsync("closed");
        await Screenshot(signIn, "status-desktop.png");

        var phone = await NewPageAsync(new ViewportSize { Width = 390, Height = 844 });
        await phone.GotoAsync(server.Url);
        await SignInAsync(phone, Token);
        await Expect(Chip(phone, "t2")).ToContainTextAsync("closed");
        await Screenshot(phone, "status-phone.png");
    }

    private async Task<IPage> NewPageAsync(ViewportSize? viewport = null) {
        var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = viewport ?? new ViewportSize { Width = 1280, Height = 800 } });
        _contexts.Add(context);
        return await context.NewPageAsync();
    }

    private static async Task SignInAsync(IPage page, string token) {
        await page.GetByLabel("Access token").FillAsync(token);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in" }).ClickAsync();
    }

    private static ILocator Chip(IPage page, string id) =>
        page.GetByRole(AriaRole.Button, new() { NameRegex = new Regex("^Turnout " + Regex.Escape(id) + ",") });

    private static Task Screenshot(IPage page, string name) =>
        page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(E2ERun.ScreenshotFolder, name), FullPage = true });

    /// <summary>Records what a page logs as an error and every request it makes to a host other than the server.</summary>
    private static PageWatch Watch(IPage page, ServerProcess server) {
        var watch = new PageWatch();
        var origin = new Uri(server.Url);
        page.Console += (_, message) => {
            if (message.Type == "error") watch.Add(watch.ConsoleErrors, message.Text);
        };
        page.PageError += (_, error) => watch.Add(watch.ConsoleErrors, error);
        page.Request += (_, request) => {
            var url = new Uri(request.Url);
            if (url.Scheme is "data" or "blob") return;
            if (url.Host != origin.Host || url.Port != origin.Port) watch.Add(watch.ForeignRequests, request.Url);
        };
        page.WebSocket += (_, socket) => {
            var url = new Uri(socket.Url);
            if (url.Host != origin.Host || url.Port != origin.Port) watch.Add(watch.ForeignRequests, socket.Url);
        };
        return watch;
    }

    private sealed class PageWatch {
        public List<string> ConsoleErrors { get; } = [];
        public List<string> ForeignRequests { get; } = [];

        public void Add(List<string> list, string item) {
            lock (list) list.Add(item);
        }
    }
}
