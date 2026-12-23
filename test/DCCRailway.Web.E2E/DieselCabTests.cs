using System.Text.Json;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace DCCRailway.Web.E2E;

/// <summary>
/// R7c: the diesel cab (prototype §1d, §5b) in a real browser against a real dcc-server: a notch eases the loco on the server, the
/// emergency brake stops it, the ⚙ setup is kept, and the cab fits a phone, full screen and sideways.
/// </summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class DieselCabTests {
    private static readonly ViewportSize Phone = new() { Width = 390, Height = 844 };
    private static readonly ViewportSize Sideways = new() { Width = 844, Height = 390 };

    private readonly List<IBrowserContext> _contexts = [];

    [TearDown]
    public async Task CloseContextsAsync() {
        foreach (var context in _contexts) await context.DisposeAsync();
        _contexts.Clear();
    }

    [Test]
    public async Task A_notch_eases_the_loco_on_the_server() {
        await using var server = await ServerProcess.StartAsync();
        var page = await CabAsync(server);

        await Stop(page, "Reverser", "fwd").ClickAsync();
        await Stop(page, "Throttle", "4").ClickAsync();

        var seen = new List<int>();
        for (var i = 0; i < 80 && (seen.Count == 0 || seen[^1] != 63); i++) {
            await Task.Delay(100);
            if (await SpeedAsync(server, "gp9") is { } s) seen.Add(s);
        }
        Assert.That(seen.Distinct().Count(), Is.GreaterThan(2), "eased in steps: " + string.Join(",", seen));
        Assert.That(seen[^1], Is.EqualTo(63));
        await Expect(page.Locator("output.dcc-dcab-lcd")).ToContainTextAsync("N4");
    }

    [Test]
    public async Task Emergency_stops_at_once() {
        await using var server = await ServerProcess.StartAsync();
        var page = await CabAsync(server);
        await Stop(page, "Reverser", "fwd").ClickAsync();
        await Stop(page, "Throttle", "8").ClickAsync();
        await WaitForAsync(server, s => s >= 20);

        await Stop(page, "Brake", "emergency").ClickAsync();

        await WaitForAsync(server, s => s == 0, TimeSpan.FromSeconds(1));
        await Expect(Stop(page, "Throttle", "0")).ToHaveAttributeAsync("aria-checked", "true");
    }

    [Test]
    public async Task The_setup_is_kept_after_a_reload() {
        await using var server = await ServerProcess.StartAsync();
        var page = await CabAsync(server);
        await page.Locator("button.dcc-throttle-setup").ClickAsync();
        await page.Locator("input.dcc-dset-notches").FillAsync("5");
        await page.Locator("input.dcc-dset-notches").BlurAsync();
        await page.Locator("button.dcc-dset-save").ClickAsync();

        await page.ReloadAsync();

        await Expect(page.Locator("[aria-label=Throttle] .dcc-handle-stop")).ToHaveTextAsync(new[] { "5", "4", "3", "2", "1", "IDLE" });
    }

    [Test]
    public async Task The_cab_fits_a_phone() {
        await using var server = await ServerProcess.StartAsync();
        var page = await CabAsync(server);

        await Forms.AssertFitsAPhoneAsync(page, Phone.Width, "the diesel cab");
        Assert.That(await LayoutRules.CheckAsync(page), Is.Empty);
        await SmokeTests.Screenshot(page, "diesel-cab.png");
    }

    [Test]
    public async Task Full_screen_fills_the_window_and_turns_sideways() {
        await using var server = await ServerProcess.StartAsync();
        var page = await CabAsync(server);

        await page.Locator("button.dcc-throttle-full").ClickAsync();

        var card = page.Locator("section.dcc-throttle.dcc-throttle--full");
        await Expect(card).ToBeVisibleAsync();
        var box = await card.BoundingBoxAsync();
        Assert.That((box!.X, box.Y, box.Width, box.Height), Is.EqualTo((0f, 0f, (float)Phone.Width, (float)Phone.Height)));
        await Expect(card.Locator("button.dcc-stop-all")).ToBeInViewportAsync();
        await Expect(card.Locator("button.dcc-throttle-full")).ToBeInViewportAsync();
        await Expect(page.Locator("button.dcc-dcab-fnkey")).ToBeVisibleAsync();
        await SmokeTests.Screenshot(page, "diesel-full.png");

        await page.SetViewportSizeAsync(Sideways.Width, Sideways.Height);

        Assert.That(await page.EvaluateAsync<int>("document.documentElement.scrollWidth"), Is.LessThanOrEqualTo(Sideways.Width));
        await Expect(page.Locator("[aria-label=Brake]")).ToBeInViewportAsync();
        await Expect(page.Locator("[aria-label=Throttle]")).ToBeInViewportAsync();
        await SmokeTests.Screenshot(page, "diesel-landscape.png");
    }

    private async Task<IPage> CabAsync(ServerProcess server) {
        var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = Phone });
        _contexts.Add(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync(server.Url + "/throttle");
        await page.Locator("button.dcc-pick-loco").Filter(new() { HasTextRegex = new System.Text.RegularExpressions.Regex("^gp9 ") }).ClickAsync();
        await Expect(page.Locator(".dcc-throttle-loco")).ToContainTextAsync("gp9");
        await page.Locator("button.dcc-throttle-setup").ClickAsync();
        await page.Locator("select.dcc-look").SelectOptionAsync("diesel");
        await page.Locator("button.dcc-throttle-done").ClickAsync();
        await Expect(Stop(page, "Throttle", "4")).ToBeEnabledAsync();
        return page;
    }

    private static ILocator Stop(IPage page, string handle, string value) =>
        page.Locator($"[role=radiogroup][aria-label='{handle}'] button.dcc-handle-stop[data-value='{value}']");

    private static async Task WaitForAsync(ServerProcess server, Func<int, bool> ok, TimeSpan? within = null) {
        var end = DateTime.UtcNow + (within ?? TimeSpan.FromSeconds(10));
        int? last = null;
        while (DateTime.UtcNow < end) {
            last = await SpeedAsync(server, "gp9");
            if (last is { } s && ok(s)) return;
            await Task.Delay(50);
        }
        Assert.Fail($"gp9's speed never got there (last {last})");
    }

    private static async Task<int?> SpeedAsync(ServerProcess server, string loco) {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        using var doc = JsonDocument.Parse(await http.GetStringAsync(server.Url + "/api/state"));
        foreach (var l in doc.RootElement.GetProperty("locos").EnumerateArray())
            if (l.GetProperty("id").GetString() == loco)
                return l.TryGetProperty("speed", out var s) && s.ValueKind == JsonValueKind.Number ? s.GetInt32() : null;
        return null;
    }
}
