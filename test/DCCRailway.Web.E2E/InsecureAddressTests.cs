using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace DCCRailway.Web.E2E;

/// <summary>
/// The apps opened from an address that is not this machine's own, as a phone or another computer on the layout's network
/// opens them (<c>http://192.168.1.20:8081/</c>). A browser counts such a page as not secure and leaves out
/// <c>crypto.subtle</c>, which the .NET runtime checks for before it starts. Chrome is told that <c>lan.test</c> is
/// 127.0.0.1, so the page is on a plain-http, non-local address while nothing leaves this machine.
/// </summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class InsecureAddressTests {
    private const string Host = "lan.test";

    private IPlaywright? _playwright;
    private IBrowser? _browser;

    [OneTimeSetUp]
    public async Task StartAsync() {
        if (Environment.GetEnvironmentVariable("DCC_E2E") != "1") Assert.Ignore("end-to-end tests run with scripts/test.sh --e2e");
        _playwright = await Playwright.CreateAsync();
        var channel = Environment.GetEnvironmentVariable(E2ERun.ChannelVariable) is { Length: > 0 } named ? named : "chrome";
        _browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions {
            Channel = channel, Headless = true, Args = [$"--host-resolver-rules=MAP {Host} 127.0.0.1"]
        });
    }

    [OneTimeTearDown]
    public async Task StopAsync() {
        if (_browser is not null) await _browser.DisposeAsync();
        _playwright?.Dispose();
    }

    private static string OnLan(string url) => url.Replace("127.0.0.1", Host, StringComparison.Ordinal);

    private async Task<IPage> OpenAsync(string url) {
        var context = await _browser!.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 390, Height = 844 } });
        var page = await context.NewPageAsync();
        await page.GotoAsync(url);
        Assert.That(await page.EvaluateAsync<bool>("() => window.isSecureContext"), Is.False, "the page is on an address a browser counts as not secure");
        return page;
    }

    [Test]
    public async Task The_throttle_app_starts_from_another_machines_address() {
        await using var server = await ServerProcess.StartAsync(throttle: true);

        var page = await OpenAsync(OnLan(server.ThrottleUrl!));

        await Expect(page.GetByText("Pick a loco")).ToBeVisibleAsync(new() { Timeout = 20_000 });
        await page.Context.CloseAsync();
    }

    [Test]
    public async Task The_web_app_starts_from_another_machines_address() {
        await using var server = await ServerProcess.StartAsync();

        var page = await OpenAsync(OnLan(server.Url + "/status"));

        await Expect(page.Locator("header.dcc-heading")).ToBeVisibleAsync(new() { Timeout = 20_000 });
        await page.Context.CloseAsync();
    }
}
