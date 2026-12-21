using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace DCCRailway.Web.E2E;

/// <summary>A connection's own panel against a real dcc-server: the simulator's pretend cab bus, found from its page.</summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class ConnectionDevicesTests {
    private readonly List<IBrowserContext> _contexts = [];

    [TearDown]
    public async Task CloseContextsAsync() {
        foreach (var context in _contexts) await context.DisposeAsync();
        _contexts.Clear();
    }

    [Test]
    public async Task Finding_a_simulators_devices_lists_its_cab_bus() {
        await using var server = await ServerProcess.StartAsync();
        var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 1280, Height = 900 } });
        _contexts.Add(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync(server.Url + "/connections/sim");

        await page.GetByRole(AriaRole.Button, new() { Name = "Find devices on the cab bus", Exact = true }).ClickAsync();

        var aiu = page.Locator(".dcc-devices tbody tr").Filter(new() { HasText = "AIU" });
        await Expect(aiu).ToBeVisibleAsync(new() { Timeout = 10_000 });
        await Expect(aiu.Locator("td").First).ToHaveTextAsync("8");
        await Expect(page.Locator(".dcc-devices tbody tr")).ToHaveCountAsync(4);
    }
}
