using System.Text.Json;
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

    /// <summary>
    /// How long the page may take to show a lost link (the banner, and every chip "not known"): the client treats 12 s with no
    /// frame (heartbeats come every 5 s) as a lost link, plus 2 s of slack for the browser and the render.
    /// </summary>
    private const float LostLinkLimit = 14_000;

    /// <summary>How long the page may take to recover once the server answers again: its next retry (every 2 s) plus a snapshot.</summary>
    private const float RecoveryLimit = 20_000;

    private static readonly LocatorAssertionsToBeVisibleOptions BannerWithinLimit = new() { Timeout = LostLinkLimit };
    private static readonly LocatorAssertionsToContainTextOptions NotKnownWithinLimit = new() { Timeout = LostLinkLimit };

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
        // B's event stream is connected once this shows: the page renders only when the session is ready, the session is ready
        // only when RailwayApiClient.ConnectAsync has returned, and that waits for the first snapshot, which is the first frame
        // of the event stream itself (the server subscribes the socket before it queues that snapshot, so no later event is lost).
        await Expect(chipB).ToContainTextAsync("closed");

        await chipA.ClickAsync();
        await Expect(chipA).ToContainTextAsync("thrown");
        await Expect(chipB).ToContainTextAsync("thrown");
        await Expect(chipA).ToHaveAccessibleNameAsync("Turnout t1 Main crossover, thrown");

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
        await RecordNotificationsAsync(page);
        await page.GotoAsync(server.Url + "/status");
        await Expect(Chip(page, "t1")).ToContainTextAsync("closed");

        await server.StopAsync();

        await Expect(page.GetByText("Lost the link to the server")).ToBeVisibleAsync(BannerWithinLimit);
        await Expect(Chip(page, "t1")).ToContainTextAsync("not known", NotKnownWithinLimit);
        await Expect(Chip(page, "t2")).ToContainTextAsync("not known", NotKnownWithinLimit);
        Directory.CreateDirectory(E2ERun.ScreenshotFolder);
        await Screenshot(page, "status-lost-link.png");

        // Stop all stays usable with no link, and says when it did not get through. (This also shows the notification
        // recorder sees a notification, which the power test relies on to say none appeared.)
        await page.GetByRole(AriaRole.Button, new() { Name = "Stop all" }).ClickAsync();
        await Expect(page.Locator(".rz-notification-item")).ToContainTextAsync("Stop all failed");
        Assert.That(await NotificationsAsync(page), Has.Some.Contains("Stop all failed"));
    }

    [Test]
    public async Task A_server_that_goes_silent_shows_the_banner_and_the_page_recovers_when_it_answers_again() {
        if (OperatingSystem.IsWindows()) Assert.Ignore("Freezing the server needs SIGSTOP and SIGCONT, which Windows does not have.");
        await using var server = await ServerProcess.StartAsync(token: null);
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/status");
        await Expect(Chip(page, "t1")).ToContainTextAsync("closed");
        var banner = page.GetByText("Lost the link to the server");

        // Frozen, the server keeps its sockets open and sends nothing: only the client's silence limit can notice.
        await server.SuspendAsync();
        try {
            await Expect(banner).ToBeVisibleAsync(BannerWithinLimit);
            await Expect(Chip(page, "t1")).ToContainTextAsync("not known", NotKnownWithinLimit);
            await Expect(Chip(page, "t2")).ToContainTextAsync("not known", NotKnownWithinLimit);
        } finally {
            await server.ResumeAsync(); // never leave a frozen process behind, whatever happened above
        }

        await Expect(banner).ToBeHiddenAsync(new() { Timeout = RecoveryLimit });
        await Expect(Chip(page, "t1")).ToContainTextAsync("closed", new() { Timeout = RecoveryLimit });
        await Expect(Chip(page, "t2")).ToContainTextAsync("closed", new() { Timeout = RecoveryLimit });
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
        await Expect(banner).ToBeVisibleAsync(BannerWithinLimit);
        await Expect(Chip(page, "t1")).ToContainTextAsync("not known", NotKnownWithinLimit);

        await server.StartAgainAsync(); // checks the new process is the one answering on the port

        await Expect(banner).ToBeHiddenAsync(new() { Timeout = RecoveryLimit });
        await Expect(Chip(page, "t1")).ToContainTextAsync("closed", new() { Timeout = RecoveryLimit });
        await Expect(Chip(page, "t2")).ToContainTextAsync("closed", new() { Timeout = RecoveryLimit });
        await Expect(page.GetByText("2 turnouts, 0 thrown, 0 not known")).ToBeVisibleAsync();
        await Expect(page.GetByLabel("Access token")).ToHaveCountAsync(0);
    }

    /// <summary>
    /// A server that ran with no token is restarted with one: the page cannot reconnect and no command reaches the server, so
    /// only the lost-link check sees the 401; the page goes to sign-in, and signing in brings the Status page back.
    /// </summary>
    [Test]
    public async Task A_server_restarted_with_a_token_asks_for_it() {
        await using var server = await ServerProcess.StartAsync(token: null);
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/status");
        await Expect(Chip(page, "t1")).ToContainTextAsync("closed");

        await server.StopAsync();
        await Expect(page.GetByText("Lost the link to the server")).ToBeVisibleAsync(BannerWithinLimit);
        await server.StartAgainAsync(Token);

        await Expect(page.GetByLabel("Access token")).ToBeVisibleAsync(new() { Timeout = RecoveryLimit });
        await SignInAsync(page, Token);
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Layout status" })).ToBeVisibleAsync();
        await Expect(Chip(page, "t1")).ToContainTextAsync("closed");
    }

    [Test]
    public async Task Signing_out_forgets_the_token_and_shows_the_sign_in_page() {
        await using var server = await ServerProcess.StartAsync(token: Token);
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url);
        await SignInAsync(page, Token);
        await Expect(Chip(page, "t1")).ToContainTextAsync("closed");
        Assert.That(await page.EvaluateAsync<string?>("localStorage.getItem('dcc.token')"), Is.EqualTo(Token));

        await page.GetByRole(AriaRole.Button, new() { Name = "Sign out" }).ClickAsync();

        await Expect(page.GetByLabel("Access token")).ToBeVisibleAsync();
        await Expect(page).ToHaveURLAsync(new Regex("/sign-in"));
        Assert.That(await page.EvaluateAsync<string?>("localStorage.getItem('dcc.token')"), Is.Null, "the token is gone from storage");
        await page.ReloadAsync();
        await Expect(page.GetByLabel("Access token")).ToBeVisibleAsync();
    }

    [Test]
    public async Task With_no_token_there_is_no_sign_out() {
        await using var server = await ServerProcess.StartAsync(token: null);
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/status");
        await Expect(Chip(page, "t1")).ToContainTextAsync("closed");
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Sign out" })).ToHaveCountAsync(0);
    }

    // Stop all has nothing the status page can show (it stops locos, which this page does not list): what is checked is that its
    // call and both power calls answer 2xx (Stop all with no failures), that no notification appears at any point, and that
    // the power state text follows the button.
    [Test]
    public async Task Stop_all_and_power_calls_answer_2xx_with_no_notification_and_the_power_state_follows() {
        await using var server = await ServerProcess.StartAsync(token: null);
        var page = await NewPageAsync();
        await RecordNotificationsAsync(page);
        await page.GotoAsync(server.Url + "/status");
        await Expect(Chip(page, "t1")).ToContainTextAsync("closed");
        await Expect(page.GetByText(server.LayoutName)).ToBeVisibleAsync();
        var powerState = page.Locator(".dcc-power-state");

        var estop = await page.RunAndWaitForResponseAsync(
            () => page.GetByRole(AriaRole.Button, new() { Name = "Stop all" }).ClickAsync(), r => IsPost(r, "/api/estop"));
        Assert.That(estop.Status, Is.InRange(200, 299), "POST /api/estop");
        using (var reply = JsonDocument.Parse(await estop.TextAsync())) {
            Assert.That(reply.RootElement.GetProperty("failures").GetArrayLength(), Is.Zero, "Stop all failures");
            Assert.That(reply.RootElement.GetProperty("cutPower").GetBoolean(), Is.False);
        }

        var on = await page.RunAndWaitForResponseAsync(
            () => page.GetByRole(AriaRole.Button, new() { Name = "Turn power on" }).ClickAsync(), r => IsPost(r, "/api/power"));
        Assert.That(on.Status, Is.InRange(200, 299), "POST /api/power (on)");
        await Expect(powerState).ToHaveTextAsync("Power on");
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Turn power off" })).ToBeEnabledAsync();

        var off = await page.RunAndWaitForResponseAsync(
            () => page.GetByRole(AriaRole.Button, new() { Name = "Turn power off" }).ClickAsync(), r => IsPost(r, "/api/power"));
        Assert.That(off.Status, Is.InRange(200, 299), "POST /api/power (off)");
        await Expect(powerState).ToHaveTextAsync("Power off");
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Turn power on" })).ToBeEnabledAsync();

        Assert.That(await NotificationsAsync(page), Is.Empty, "notifications shown during the test");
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
    public async Task On_a_phone_signed_in_nothing_overflows_sideways_and_sign_out_is_finger_sized() {
        await using var server = await ServerProcess.StartAsync(token: Token);
        var page = await NewPageAsync(new ViewportSize { Width = 390, Height = 844 });
        await page.GotoAsync(server.Url);
        await SignInAsync(page, Token);
        await Expect(Chip(page, "t2")).ToContainTextAsync("closed");
        var scrollWidth0 = await page.EvaluateAsync<int>("document.documentElement.scrollWidth");
        Assert.That(scrollWidth0, Is.EqualTo(390), "the page is wider than the phone's screen");
        // On a phone, Sign out is in the tab bar's More sheet (2026-12-23 refresh: no room for it in the heading bar).
        await page.Locator("nav.dcc-tabbar").GetByRole(AriaRole.Button, new() { Name = "More" }).ClickAsync();
        var signOut = page.Locator(".dcc-tabbar-more").GetByRole(AriaRole.Button, new() { Name = "Sign out" });
        await Expect(signOut).ToBeVisibleAsync();

        var scrollWidth = await page.EvaluateAsync<int>("document.documentElement.scrollWidth");
        Assert.That(scrollWidth, Is.EqualTo(390), "the page is wider than the phone's screen");
        var box = await signOut.BoundingBoxAsync();
        Assert.That(box, Is.Not.Null);
        Assert.Multiple(() => {
            Assert.That(box!.Height, Is.GreaterThanOrEqualTo(44), "sign out's height");
            Assert.That(box.Width, Is.GreaterThanOrEqualTo(44), "sign out's width");
            Assert.That(box.X + box.Width, Is.LessThanOrEqualTo(390), "sign out is on the screen");
        });
    }

    [Test]
    public async Task Screenshots_of_the_status_and_sign_in_pages() {
        await using var server = await ServerProcess.StartAsync(token: Token);
        Directory.CreateDirectory(E2ERun.ScreenshotFolder);

        var signIn = await NewPageAsync(new ViewportSize { Width = 1280, Height = 800 });
        await signIn.GotoAsync(server.Url);
        await Expect(signIn.GetByLabel("Access token")).ToBeVisibleAsync();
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

    [Test]
    public async Task The_sign_in_heading_takes_the_focus_without_a_focus_ring() {
        await using var server = await ServerProcess.StartAsync(token: Token);
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url);
        // The heading takes the focus on navigation (so a screen reader starts there), but is not a control: no ring.
        var heading = page.GetByRole(AriaRole.Heading, new() { Name = "DCCRailway" });
        await Expect(heading).ToBeFocusedAsync();
        Assert.That(await heading.EvaluateAsync<string>("h => getComputedStyle(h).outlineStyle"), Is.EqualTo("none"));
    }

    [Test]
    public async Task A_chip_s_id_and_state_word_share_a_baseline() {
        await using var server = await ServerProcess.StartAsync(token: null);
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/status");
        var chip = Chip(page, "t1");
        await Expect(chip).ToContainTextAsync("closed");
        // An empty inline-block sits with its bottom edge on the baseline of the line it is in: one in each span shows where
        // each span's baseline is.
        var baselines = await chip.EvaluateAsync<double[]>("""
            chip => [".dcc-chip-title", ".dcc-chip-state"].map(s => {
                const marker = document.createElement("span");
                marker.style.cssText = "display:inline-block;width:0;height:0";
                chip.querySelector(s).appendChild(marker);
                const y = marker.getBoundingClientRect().bottom;
                marker.remove();
                return y;
            })
            """);
        Assert.That(baselines[0], Is.EqualTo(baselines[1]).Within(0.5), "title and state baselines (px from the top)");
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

    private static bool IsPost(IResponse response, string path) =>
        response.Request.Method == "POST" && new Uri(response.Url).AbsolutePath == path;

    /// <summary>From the next navigation on, records the text of every Radzen notification the page shows, however briefly.</summary>
    internal static Task RecordNotificationsAsync(IPage page) => page.AddInitScriptAsync("""
        window.__dccNotifications = [];
        new MutationObserver(changes => {
            for (const change of changes) for (const node of change.addedNodes) {
                if (node.nodeType !== 1) continue;
                const items = node.matches(".rz-notification-item") ? [node] : node.querySelectorAll(".rz-notification-item");
                for (const item of items) window.__dccNotifications.push(item.textContent);
            }
        }).observe(document, { childList: true, subtree: true });
        """);

    internal static Task<string[]> NotificationsAsync(IPage page) => page.EvaluateAsync<string[]>("window.__dccNotifications");

    internal static ILocator Chip(IPage page, string id) =>
        page.GetByRole(AriaRole.Button, new() { NameRegex = new Regex("^Turnout " + Regex.Escape(id) + "[ ,]") }); // the id, then its name or its state

    internal static Task Screenshot(IPage page, string name) =>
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
