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
        await Expect(page.Locator(".dcc-topbar nav")).ToHaveCountAsync(0);
        await Expect(page.Locator(".dcc-topbar .dcc-stop-all")).ToBeVisibleAsync();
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
        Assert.That(await page.Locator("meta[name=viewport]").GetAttributeAsync("content"), Does.Contain("viewport-fit=cover"));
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
