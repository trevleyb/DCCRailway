using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace DCCRailway.Web.E2E;

/// <summary>
/// The throttle app on the throttle port, in phone-sized browsers against a real dcc-server: it drives, it installs to the home
/// screen, and Phase 2's end: phones on the throttle port, a phone that sleeps, and the port refusing a config edit.
/// </summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class ThrottleAppTests {
    private static readonly ViewportSize Phone = new() { Width = 390, Height = 844 };

    private readonly List<IBrowserContext> _contexts = [];

    [TearDown]
    public async Task CloseContextsAsync() {
        foreach (var context in _contexts) await context.DisposeAsync();
        _contexts.Clear();
    }

    [Test]
    public async Task The_throttle_app_opens_on_the_throttle_port_and_drives() {
        await using var server = await ServerProcess.StartAsync(throttle: true);
        var (_, page) = await PhoneAsync(server.ThrottleUrl!);
        await PickAsync(page, "gp9");

        await page.Locator("input.dcc-lever").FillAsync("30");

        await Expect(page.Locator(".dcc-lever-words")).ToHaveTextAsync("speed 30 of 126");
        Assert.That(await SpeedAsync(server, "gp9"), Is.EqualTo(30));
        await Expect(page.Locator(".dcc-heading .dcc-switcher")).ToHaveCountAsync(0); // R7b: the driver bar
        await Expect(page.Locator(".dcc-heading .dcc-heading-find")).ToHaveCountAsync(0);
        await Expect(page.Locator(".dcc-heading .dcc-stop-all")).ToBeVisibleAsync();
    }

    [Test]
    public async Task Picking_a_style_on_the_throttle_app_changes_its_colours() {
        await using var server = await ServerProcess.StartAsync(throttle: true);
        var (_, page) = await PhoneAsync(server.ThrottleUrl!);
        await PickAsync(page, "gp9");

        await page.Locator("select.dcc-style-pick").SelectOptionAsync("transit");

        await Expect(page.Locator("html")).ToHaveCSSAsync("--dcc-accent", "#0B7480");
        await Expect(page.Locator(".dcc-heading button.dcc-stop-all")).ToBeVisibleAsync(); // R7b: Stop all in the driver bar
        await SmokeTests.Screenshot(page, "throttle-app-transit.png");
    }

    [Test]
    public async Task The_throttle_app_installs_to_the_home_screen() {
        await using var server = await ServerProcess.StartAsync(throttle: true);
        using var http = new HttpClient { BaseAddress = new Uri(server.ThrottleUrl!), Timeout = TimeSpan.FromSeconds(15) };

        var manifest = JsonDocument.Parse(await http.GetStringAsync("manifest.webmanifest")).RootElement;
        Assert.That(manifest.GetProperty("display").GetString(), Is.EqualTo("standalone"));
        Assert.That(manifest.GetProperty("start_url").GetString(), Is.EqualTo("./"));
        var sizes = new List<string>();
        foreach (var icon in manifest.GetProperty("icons").EnumerateArray()) {
            if (icon.GetProperty("type").GetString() != "image/png") continue;
            sizes.Add(icon.GetProperty("sizes").GetString()!);
            using var image = await http.GetAsync(icon.GetProperty("src").GetString());
            Assert.That((image.StatusCode, image.Content.Headers.ContentType?.MediaType), Is.EqualTo((System.Net.HttpStatusCode.OK, "image/png")));
        }
        Assert.That(sizes, Is.SupersetOf(new[] { "192x192", "512x512" }));

        var (_, page) = await PhoneAsync(server.ThrottleUrl!);
        await Expect(page.Locator("link[rel=manifest]")).ToHaveCountAsync(1);
        var touchIcon = await page.Locator("link[rel=apple-touch-icon]").GetAttributeAsync("href");
        using (var icon = await http.GetAsync(touchIcon)) Assert.That(icon.StatusCode, Is.EqualTo(System.Net.HttpStatusCode.OK));
        await Expect(page.Locator("meta[name=apple-mobile-web-app-capable][content=yes]")).ToHaveCountAsync(1);
        await Expect(page.Locator("meta[name=mobile-web-app-capable][content=yes]")).ToHaveCountAsync(1);
        // R7a: no viewport-fit=cover: the one app's frame does not handle notch insets (ruling)
    }

    // ---- Phase 2 ends with: phones on the throttle port, with its own token

    private const string MainToken = "main-e2e-token", ThrottleToken = "throttle-e2e-token";

    private static Task<ServerProcess> GuardedAsync() => ServerProcess.StartAsync(token: MainToken, throttle: true, throttleToken: ThrottleToken);

    /// <summary>A phone that scanned the throttle code: the throttle port's address with its token after #.</summary>
    private async Task<(IBrowserContext Context, IPage Page)> ScannedAsync(ServerProcess server) {
        var phone = await PhoneAsync(server.ThrottleUrl + "#token=" + ThrottleToken);
        await Expect(phone.Page.Locator("button.dcc-pick-loco").First).ToBeVisibleAsync();
        return phone;
    }

    [Test]
    public async Task A_scanned_link_opens_the_throttle_app_signed_in() {
        await using var server = await GuardedAsync();

        var (_, page) = await ScannedAsync(server);

        await Expect(page).ToHaveURLAsync(server.ThrottleUrl + "drive"); // R7a: the port's front door is the driver page
        await Expect(page.Locator(".dcc-sign-in")).ToHaveCountAsync(0);
        await page.ReloadAsync();
        await Expect(page.Locator("button.dcc-pick-loco").First).ToBeVisibleAsync();
        await Expect(page).ToHaveURLAsync(server.ThrottleUrl + "drive"); // R7a: the port's front door is the driver page
    }

    [Test]
    public async Task Two_phones_drive_two_locos() {
        await using var server = await GuardedAsync();
        var (_, a) = await ScannedAsync(server);
        var (_, b) = await ScannedAsync(server);
        await PickAsync(a, "gp9");
        await PickAsync(b, "switcher");

        await a.Locator("input.dcc-lever").FillAsync("40");
        await b.Locator("input.dcc-lever").FillAsync("20");

        await Expect(a.Locator(".dcc-lever-words")).ToHaveTextAsync("speed 40 of 126");
        await Expect(b.Locator(".dcc-lever-words")).ToHaveTextAsync("speed 20 of 126");
        Assert.That((await SpeedAsync(server, "gp9"), await SpeedAsync(server, "switcher")), Is.EqualTo(((int?)40, (int?)20)));
    }

    [Test]
    public async Task A_phone_that_sleeps_lets_its_loco_stop() {
        await using var server = await GuardedAsync();
        var (context, page) = await ScannedAsync(server);
        await PickAsync(page, "gp9");
        await page.Locator("input.dcc-lever").FillAsync("30");
        await Expect(page.Locator(".dcc-lever-words")).ToHaveTextAsync("speed 30 of 126");

        await context.SetOfflineAsync(true); // asleep: no heartbeat reaches the server

        Assert.That(await WithinAsync(TimeSpan.FromSeconds(6), async () => await SpeedAsync(server, "gp9") == 0), Is.True,
            "the server stops the loco within the heartbeat grace");
        await context.SetOfflineAsync(false); // awake
        await Expect(page.Locator(".dcc-throttle-notice[role=status]")).ToContainTextAsync("The server stopped gp9",
            new() { Timeout = 6000 });
        Assert.That(await SpeedAsync(server, "gp9"), Is.EqualTo(0), "waking does not set it moving");
    }

    [Test]
    public async Task One_loco_on_two_phones_moves_together() {
        await using var server = await GuardedAsync();
        var (_, a) = await ScannedAsync(server);
        var (_, b) = await ScannedAsync(server);
        await PickAsync(a, "gp9");
        await PickAsync(b, "gp9");
        await Expect(b.Locator(".dcc-held-by")).ToHaveTextAsync("Also driven by Web throttle");

        await a.Locator("input.dcc-lever").FillAsync("60");

        await Expect(b.Locator(".dcc-lever-words")).ToHaveTextAsync("speed 60 of 126");
        await Expect(b.Locator("input.dcc-lever")).ToHaveValueAsync("60");
    }

    [Test]
    public async Task The_throttle_port_refuses_a_config_edit() {
        await using var server = await GuardedAsync();
        using var http = new HttpClient { BaseAddress = new Uri(server.ThrottleUrl!), Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", ThrottleToken);

        using var reply = await http.PostAsync("api/config/edits", new StringContent(
            """[{"op":"setSettings","item":{"name":"Taken over"}}]""", System.Text.Encoding.UTF8, "application/json"));

        Assert.That(reply.StatusCode, Is.EqualTo(System.Net.HttpStatusCode.Forbidden));
        Assert.That(await reply.Content.ReadAsStringAsync(), Does.Contain("not available on the throttle port"));
        var config = (await GetAsync(server, "/api/state")).GetProperty("config");
        Assert.That(config.GetProperty("name").GetString(), Is.EqualTo(server.LayoutName), "the layout is unchanged");
    }

    [Test]
    public async Task Connect_a_phone_on_a_local_only_server_says_how_to_reach_it() {
        await using var server = await GuardedAsync();
        var (_, page) = await PhoneAsync(server.Url + "/connections#token=" + MainToken);

        await page.GetByRole(AriaRole.Button, new() { Name = "Connect a phone" }).ClickAsync();

        await Expect(page.Locator(".dcc-connect-phone")).ToContainTextAsync("This server listens only on this computer, so a phone cannot reach it.");
        await Expect(page.Locator(".dcc-connect-phone svg")).ToHaveCountAsync(0);
    }

    /// <summary>Polls <paramref name="done"/> every 250 ms until it holds or <paramref name="limit"/> passes.</summary>
    private static async Task<bool> WithinAsync(TimeSpan limit, Func<Task<bool>> done) {
        var deadline = DateTime.UtcNow + limit;
        do {
            if (await done()) return true;
            await Task.Delay(250);
        } while (DateTime.UtcNow < deadline);
        return await done();
    }

    /// <summary>A new phone-sized window on <paramref name="url"/>.</summary>
    private async Task<(IBrowserContext Context, IPage Page)> PhoneAsync(string url) {
        var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = Phone });
        _contexts.Add(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync(url);
        return (context, page);
    }

    private static async Task PickAsync(IPage page, string loco) {
        await page.Locator("button.dcc-pick-loco").Filter(new() { HasTextRegex = new Regex("^" + loco + " ") }).ClickAsync();
        await Expect(page.Locator(".dcc-throttle-loco")).ToContainTextAsync(loco);
        await Expect(page.Locator("input.dcc-lever")).ToBeEnabledAsync();
    }

    private static async Task<int?> SpeedAsync(ServerProcess server, string loco) {
        var state = await GetAsync(server, "/api/state");
        foreach (var l in state.GetProperty("locos").EnumerateArray())
            if (l.GetProperty("id").GetString() == loco)
                return l.TryGetProperty("speed", out var s) && s.ValueKind == JsonValueKind.Number ? s.GetInt32() : null;
        return null;
    }

    /// <summary>A GET on the main port, with the server's token if it has one.</summary>
    private static async Task<JsonElement> GetAsync(ServerProcess server, string path) {
        using var reply = await server.GetAsync(path);
        return JsonDocument.Parse(await reply.Content.ReadAsStringAsync()).RootElement.Clone();
    }
}
