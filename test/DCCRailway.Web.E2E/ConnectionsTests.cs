using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;
using static DCCRailway.Web.E2E.Forms;

namespace DCCRailway.Web.E2E;

/// <summary>
/// The Connections page against a real dcc-server on the simulator: a connection test, the live log with what caused each line,
/// a practice link dropped and coming back, and every page of Plan 1C on a phone.
/// </summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class ConnectionsTests {
    private static readonly ViewportSize Phone = new() { Width = 390, Height = 844 };

    private readonly List<IBrowserContext> _contexts = [];

    [TearDown]
    public async Task CloseContextsAsync() {
        foreach (var context in _contexts) await context.DisposeAsync();
        _contexts.Clear();
    }

    [Test]
    public async Task Testing_a_simulator_says_it_works() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/connections");
        var card = Card(page, "simB");

        await card.GetByRole(AriaRole.Button, new() { Name = "Test", Exact = true }).ClickAsync();

        await Expect(card.Locator(".dcc-connection-test-answer")).ToContainTextAsync(new Regex("Works: Connected in \\d+ ms"), new() { Timeout = 10_000 });
    }

    [Test]
    public async Task Throwing_a_turnout_shows_in_the_log_with_the_web_app_as_cause() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/connections");
        await Expect(page.Locator("ol.dcc-log")).ToBeAttachedAsync();

        // Thrown from another page of the app: the log hears it as it happens.
        var other = await NewPageAsync();
        await other.GotoAsync(server.Url + "/status");
        await SmokeTests.Chip(other, "t1").ClickAsync();
        await Expect(SmokeTests.Chip(other, "t1")).ToContainTextAsync("thrown");

        var line = page.Locator("ol.dcc-log > li").Filter(new() { HasTextRegex = new Regex("Turnout t1 .*thrown") }).Filter(new() { HasText = "by the web app" });
        await Expect(line.First).ToBeVisibleAsync(new() { Timeout = 5_000 });
    }

    [Test]
    public async Task Dropping_a_practice_link_shows_lost_then_connected() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/connections");
        var card = Card(page, "sim");
        await Expect(card).ToContainTextAsync("A practice railway: nothing real moves");
        await Expect(LayoutTests.LinkLamp(page, "sim")).ToHaveClassAsync(new Regex("dcc-lampdot--on"));

        await card.GetByRole(AriaRole.Button, new() { Name = "Drop the link for practice", Exact = true }).ClickAsync();

        await Expect(LayoutTests.LinkLamp(page, "sim")).ToHaveClassAsync(new Regex("dcc-lampdot--off"));
        await Expect(card.Locator(".dcc-connection-reason")).ToContainTextAsync("link dropped for practice");
        await Expect(LayoutTests.LinkLamp(page, "sim")).ToHaveClassAsync(new Regex("dcc-lampdot--on"), new() { Timeout = 30_000 });
        await Expect(page.Locator("ol.dcc-log > li").Filter(new() { HasText = "Connection sim lost: link dropped for practice" }).First).ToBeVisibleAsync();
    }

    [Test]
    public async Task On_a_phone_every_new_page_fits_and_every_control_is_44_px_tall() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync(Phone);
        await page.GotoAsync(server.Url + "/status");
        await Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToBeVisibleAsync();
        // The heading bar's buttons on a phone (Find, Power, Stop all) are tap targets like any other.
        foreach (var button in new[] { ".dcc-heading-find", ".dcc-power", ".dcc-stop-all" })
            Assert.That((await page.Locator($"header.dcc-heading {button}").BoundingBoxAsync())!.Height, Is.GreaterThanOrEqualTo(44), $"{button} is under 44 px tall");

        foreach (var (path, ready) in new (string, string)[] {
                     ("/roster", "table.dcc-list[data-kind=roster]"), ("/roster/gp9", ".dcc-function"), ("/add/locos", ".dcc-functions"),
                     ("/connections", ".dcc-conn-card"), ("/connections/sim", ".dcc-connection-test"), ("/add/connections", ".dcc-connection-test"),
                     ("/settings", ".dcc-form-buttons"), ("/add/looks", ".dcc-look-controls"), ("/layouts", ".dcc-layout")
                 }) {
            await GoAsync(page, path);
            await Expect(page.Locator(ready).First).ToBeVisibleAsync();
            await AssertFitsAPhoneAsync(page, Phone.Width, path);
        }
    }

    private static ILocator Card(IPage page, string id) =>
        page.Locator(".dcc-conn-card").Filter(new() { Has = page.Locator(".dcc-conn-name", new() { HasTextRegex = new Regex("^" + Regex.Escape(id) + "$") }) });

    private async Task<IPage> NewPageAsync(ViewportSize? viewport = null) {
        var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = viewport ?? new ViewportSize { Width = 1280, Height = 900 } });
        _contexts.Add(context);
        return await context.NewPageAsync();
    }
}
