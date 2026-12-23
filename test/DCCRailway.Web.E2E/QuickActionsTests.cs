using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace DCCRailway.Web.E2E;

/// <summary>The quick-actions bar (R6): typed on one page, acted on the layout without leaving it; it fits a phone.</summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class QuickActionsTests {
    private readonly List<IBrowserContext> _contexts = [];

    [Test]
    public async Task Throw_t1_then_enter_throws_it_from_any_page() {
        await using var server = await ServerProcess.StartAsync();
        var page = await PageAsync(1300, 900);
        await page.GotoAsync(server.Url + "/run");
        await Expect(Piece(page, "Turnout t1, closed")).ToBeVisibleAsync();

        var find = page.GetByRole(AriaRole.Combobox, new() { Name = "Find", Exact = true });
        await find.FillAsync("throw t1");
        await Expect(page.Locator(".dcc-qa-row").First).ToContainTextAsync("t1");
        await SmokeTests.Screenshot(page, "quick-actions.png");
        await find.PressAsync("Enter");

        await Expect(Piece(page, "Turnout t1, thrown")).ToBeVisibleAsync();
        await Expect(page.Locator(".dcc-findrow-said")).ToHaveTextAsync("Turnout t1: thrown");
        Assert.That(page.Url, Does.EndWith("/run"), "acted without leaving the page");
    }

    [Test]
    public async Task The_results_fit_a_phone() {
        await using var server = await ServerProcess.StartAsync();
        var page = await PageAsync(390, 844);
        await page.GotoAsync(server.Url + "/status");
        await page.Locator("header.dcc-heading button.dcc-heading-find").ClickAsync();
        await page.GetByRole(AriaRole.Combobox, new() { Name = "Find", Exact = true }).FillAsync("t");
        await Expect(page.Locator(".dcc-qa-row").First).ToBeVisibleAsync();
        await Forms.AssertFitsAPhoneAsync(page, 390, "the quick-actions results");
    }

    private static ILocator Piece(IPage page, string name) => page.GetByRole(AriaRole.Button, new() { Name = name, Exact = true });

    private async Task<IPage> PageAsync(int width, int height) {
        var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new() { Width = width, Height = height } });
        _contexts.Add(context);
        return await context.NewPageAsync();
    }

    [TearDown]
    public async Task CloseAsync() {
        foreach (var c in _contexts) await c.CloseAsync();
        _contexts.Clear();
    }
}
