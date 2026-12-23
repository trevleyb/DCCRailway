using System.Text.Json;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace DCCRailway.Web.E2E;

/// <summary>
/// The throttle page in real phone-sized browsers against a real dcc-server on the simulator: two windows driving two locos,
/// two windows on one loco moving together, a closed window's loco stopped by the server, and the loco and look remembered.
/// </summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class ThrottleTests {
    private static readonly ViewportSize Phone = new() { Width = 390, Height = 844 };

    private readonly List<IBrowserContext> _contexts = [];

    [TearDown]
    public async Task CloseContextsAsync() {
        foreach (var context in _contexts) await context.DisposeAsync();
        _contexts.Clear();
    }

    [Test]
    public async Task Two_windows_drive_two_locos() {
        await using var server = await ServerProcess.StartAsync();
        var a = await ThrottleAsync(server, "gp9");
        var b = await ThrottleAsync(server, "switcher");

        await SetLeverAsync(a, 40);
        await SetLeverAsync(b, 20);

        await Expect(Words(a)).ToHaveTextAsync("speed 40 of 126");
        await Expect(Words(b)).ToHaveTextAsync("speed 20 of 126");
        Assert.That(await SpeedAsync(server, "gp9"), Is.EqualTo(40));
        Assert.That(await SpeedAsync(server, "switcher"), Is.EqualTo(20));
    }

    [Test]
    public async Task The_phone_throttle_has_the_dial_and_says_its_way() {
        await using var server = await ServerProcess.StartAsync();
        var page = await ThrottleAsync(server, "gp9");

        await SetLeverAsync(page, 63);

        await Expect(page.Locator(".dcc-dial-speed")).ToHaveTextAsync("63");
        await Expect(page.Locator(".dcc-dial-direction")).ToHaveTextAsync("STEP · FORWARD"); // R7b: the prototype's caption
        await Expect(page.Locator(".dcc-reverser button")).ToHaveTextAsync(new[] { "← Reverse", "Forward →" });
        await Expect(page.Locator(".dcc-simple-cab > button.dcc-throttle-stop")).ToHaveTextAsync("Stop this train");
        await SmokeTests.Screenshot(page, "throttle-phone.png");
    }

    [Test]
    public async Task One_loco_in_two_windows_moves_together() {
        await using var server = await ServerProcess.StartAsync();
        var a = await ThrottleAsync(server, "gp9");
        var b = await ThrottleAsync(server, "gp9");
        await Expect(a.Locator(".dcc-held-by")).ToHaveTextAsync("Also driven by Web throttle");
        await Expect(b.Locator(".dcc-held-by")).ToHaveTextAsync("Also driven by Web throttle");

        await SetLeverAsync(a, 60);

        await Expect(Words(b)).ToHaveTextAsync("speed 60 of 126");
        await Expect(b.Locator("input.dcc-lever")).ToHaveValueAsync("60");
    }

    [Test]
    public async Task Closing_a_window_stops_its_loco() {
        await using var server = await ServerProcess.StartAsync();
        var a = await ThrottleAsync(server, "gp9");
        await SetLeverAsync(a, 30);
        await Expect(Words(a)).ToHaveTextAsync("speed 30 of 126");
        Assert.That(await SpeedAsync(server, "gp9"), Is.EqualTo(30));

        await a.CloseAsync(new() { RunBeforeUnload = false }); // the tab goes; nothing on the page runs

        var deadline = DateTime.UtcNow.AddSeconds(6);
        int? speed;
        int sessions;
        do {
            await Task.Delay(250);
            speed = await SpeedAsync(server, "gp9");
            sessions = (await GetAsync(server, "/api/throttles")).GetProperty("sessions").GetArrayLength();
        } while ((speed != 0 || sessions != 0) && DateTime.UtcNow < deadline);
        Assert.That((speed, sessions), Is.EqualTo(((int?)0, 0)), "within 6 s the server stops the loco and drops the session");
    }

    [Test]
    public async Task The_throttle_remembers_its_loco_and_look_after_a_reload() {
        await using var server = await ServerProcess.StartAsync();
        var page = await ThrottleAsync(server, "gp9");
        await page.Locator("button.dcc-throttle-setup").ClickAsync(); // R7b: ⚙
        await page.Locator("select.dcc-look").SelectOptionAsync("diesel");
        await Expect(page.Locator(".dcc-diesel-cab")).ToBeVisibleAsync();

        await page.ReloadAsync();

        await Expect(page.Locator(".dcc-throttle-loco")).ToHaveTextAsync("gp9 GP9");
        await Expect(page.Locator(".dcc-diesel-cab")).ToBeVisibleAsync();
        await Expect(page.Locator("select.dcc-look")).ToHaveValueAsync("diesel");
    }

    /// <summary>A new phone-sized window on /throttle with <paramref name="loco"/> picked.</summary>
    private async Task<IPage> ThrottleAsync(ServerProcess server, string loco) {
        var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = Phone });
        _contexts.Add(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync(server.Url + "/throttle");
        await page.Locator("button.dcc-pick-loco").Filter(new() { HasTextRegex = new System.Text.RegularExpressions.Regex("^" + loco + " ") }).ClickAsync();
        await Expect(page.Locator(".dcc-throttle-loco")).ToContainTextAsync(loco);
        await Expect(page.Locator("input.dcc-lever")).ToBeEnabledAsync();
        return page;
    }

    /// <summary>Moves the lever and lets go: Playwright's fill sets a range's value and fires input then change.</summary>
    private static Task SetLeverAsync(IPage page, int value) => page.Locator("input.dcc-lever").FillAsync(value.ToString(System.Globalization.CultureInfo.InvariantCulture));

    private static ILocator Words(IPage page) => page.Locator(".dcc-lever-words");

    private static async Task<int?> SpeedAsync(ServerProcess server, string loco) {
        var state = await GetAsync(server, "/api/state");
        foreach (var l in state.GetProperty("locos").EnumerateArray())
            if (l.GetProperty("id").GetString() == loco)
                return l.TryGetProperty("speed", out var s) && s.ValueKind == JsonValueKind.Number ? s.GetInt32() : null;
        return null;
    }

    private static async Task<JsonElement> GetAsync(ServerProcess server, string path) {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        var text = await http.GetStringAsync(server.Url + path);
        return JsonDocument.Parse(text).RootElement.Clone();
    }
}
