using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace DCCRailway.Web.E2E;

/// <summary>
/// Settings › Appearance in a real browser against a real dcc-server on the demo layout: a style picked restyles the app at once
/// and is remembered by this browser; a style made here is saved on the layout, and can be removed.
/// </summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class AppearanceTests {
    private readonly List<IBrowserContext> _contexts = [];

    [TearDown]
    public async Task CloseContextsAsync() {
        foreach (var context in _contexts) await context.DisposeAsync();
        _contexts.Clear();
    }

    private static Task<string> AccentAsync(IPage page) =>
        page.EvaluateAsync<string>("() => getComputedStyle(document.documentElement).getPropertyValue('--dcc-accent').trim()");

    private static async Task ExpectAccentAsync(IPage page, string accent) {
        for (var i = 0; i < 50 && await AccentAsync(page) != accent; i++) await Task.Delay(100);
        Assert.That(await AccentAsync(page), Is.EqualTo(accent));
    }

    [Test]
    public async Task Picking_a_style_restyles_the_app_and_is_remembered() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/settings/appearance");
        await ExpectAccentAsync(page, "#2952E3");

        var heritage = page.Locator(".dcc-style-row").Filter(new() { HasText = "Heritage" });
        await heritage.GetByRole(AriaRole.Button, new() { Name = "Use on this device" }).ClickAsync();
        await Expect(heritage.GetByRole(AriaRole.Button, new() { Name = "In use on this device" })).ToBeVisibleAsync();
        await ExpectAccentAsync(page, "#1E6B4A");

        await page.ReloadAsync();
        await ExpectAccentAsync(page, "#1E6B4A");

        await page.GotoAsync(server.Url + "/status");
        await ExpectAccentAsync(page, "#1E6B4A");
    }

    [Test]
    public async Task A_style_made_here_is_saved_on_the_layout() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/settings/appearance");
        var cobalt = page.Locator(".dcc-style-row").Filter(new() { HasText = "Cobalt" });
        await cobalt.GetByRole(AriaRole.Link, new() { Name = "Make a copy" }).ClickAsync();

        await page.GetByLabel("Id", new() { Exact = true }).FillAsync("club");
        await page.GetByLabel("Name", new() { Exact = true }).FillAsync("Club");
        await page.GetByLabel("Accent", new() { Exact = true }).FillAsync("#7a3ec8");
        await Expect(page.Locator(".dcc-style-preview").First).ToHaveAttributeAsync("style", new System.Text.RegularExpressions.Regex("--dcc-accent:#7A3EC8;")); // a copy of Cobalt previews light, then dark
        await page.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await page.WaitForURLAsync(server.Url + "/settings/appearance");

        var club = page.Locator(".dcc-style-row").Filter(new() { HasText = "Club" });
        await Expect(club.GetByRole(AriaRole.Link, new() { Name = "Edit" })).ToBeVisibleAsync();

        await club.GetByRole(AriaRole.Link, new() { Name = "Edit" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Remove style" }).ClickAsync();
        await page.Locator(".dcc-confirm-bar").GetByRole(AriaRole.Button, new() { Name = "Remove style" }).ClickAsync();
        await page.WaitForURLAsync(server.Url + "/settings/appearance");
        await Expect(page.Locator(".dcc-style-row").Filter(new() { HasText = "Club" })).ToHaveCountAsync(0);
    }

    private async Task<IPage> NewPageAsync() {
        var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 1280, Height = 800 } });
        _contexts.Add(context);
        return await context.NewPageAsync();
    }
}
