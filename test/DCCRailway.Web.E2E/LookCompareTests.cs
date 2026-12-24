using Microsoft.Playwright;

namespace DCCRailway.Web.E2E;

/// <summary>
/// R11: pictures of Run trains for comparing with the concept and the prototype, on the demo layout and on a layout folder of
/// the person's own (DCC_COMPARE_LAYOUT). Runs only when DCC_COMPARE=1; writes to DCC_COMPARE_OUT (else the screenshots folder).
/// </summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class LookCompareTests {
    [Test]
    public async Task Run_trains_for_comparing() {
        if (Environment.GetEnvironmentVariable("DCC_COMPARE") != "1") Assert.Ignore("set DCC_COMPARE=1");
        var output = Environment.GetEnvironmentVariable("DCC_COMPARE_OUT") ?? E2ERun.ScreenshotFolder;
        Directory.CreateDirectory(output);
        var layouts = new List<(string Name, string? From)> { ("demo", null) };
        if (Environment.GetEnvironmentVariable("DCC_COMPARE_LAYOUT") is { Length: > 0 } own) layouts.Add(("own", own));
        await using (var mock = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new() { Width = 1300, Height = 900 }, DeviceScaleFactor = 2 })) {
            var page = await mock.NewPageAsync();
            var mockups = Path.Combine(E2ERun.RepositoryRoot, "docs", "superpowers", "mockups");
            foreach (var (shot, file) in new[] { ("prototype", Path.Combine(mockups, "2026-12-23-refresh", "prototype.html")), ("concept", Path.Combine(mockups, "2026-12-21-look", "Main.dc.html")) }) {
                await page.GotoAsync(new Uri(file).AbsoluteUri);
                await page.WaitForTimeoutAsync(1500);
                await page.ScreenshotAsync(new() { Path = Path.Combine(output, $"{shot}.png") });
            }
        }
        foreach (var (name, from) in layouts) {
            await using var server = await ServerProcess.StartAsync(layoutFrom: from);
            await using var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new() { Width = 1300, Height = 900 }, DeviceScaleFactor = 2 });
            var page = await context.NewPageAsync();
            foreach (var path in new[] { "run", "throttle", "status", "panels/main-line" }) {
                await page.GotoAsync($"{server.Url}/{path}");
                await page.Locator(".dcc-frame > main :is(h1, h2)").First.WaitForAsync();
                await page.WaitForTimeoutAsync(900);
                await page.ScreenshotAsync(new() { Path = Path.Combine(output, $"{name}-{path.Replace('/', '-')}.png") });
            }
            await page.GotoAsync($"{server.Url}/run");
            await page.Locator("button.dcc-pick-loco").First.ClickAsync();
            await page.WaitForTimeoutAsync(1200);
            await page.ScreenshotAsync(new() { Path = Path.Combine(output, $"{name}-run-driving.png") });
        }
    }
}
