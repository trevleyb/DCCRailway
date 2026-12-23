using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace DCCRailway.Web.E2E;

/// <summary>The Status board in a real browser: the kinds in the main column, Routes, Trains moving and Connections down the
/// side; one column on a phone with no sideways scroll; an occupied block in amber.</summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class StatusGridTests {
    private readonly List<IBrowserContext> _contexts = [];

    [TearDown]
    public async Task CloseContextsAsync() {
        foreach (var context in _contexts) await context.DisposeAsync();
        _contexts.Clear();
    }

    [Test] // R4a: Routes, Trains moving and Connections down the side, the kinds in the main column
    public async Task Routes_trains_and_connections_stack_down_the_side() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync(1400, 900);
        await page.GotoAsync(server.Url + "/status");
        await Expect(page.Locator("#dcc-trains")).ToBeVisibleAsync();

        var t = (await page.Locator("#dcc-turnouts").BoundingBoxAsync())!;
        var side = new List<LocatorBoundingBoxResult>();
        foreach (var id in new[] { "#dcc-routes", "#dcc-trains", "#dcc-connections" }) side.Add((await page.Locator(id).BoundingBoxAsync())!);
        Assert.Multiple(() => {
            Assert.That(side.Select(b => Math.Round(b.X)).Distinct(), Has.Exactly(1).Items, "one column");
            Assert.That(side.Select(b => Math.Round(b.Width)).Distinct(), Has.Exactly(1).Items, "one width");
            Assert.That(side[0].X, Is.GreaterThan(t.X + t.Width - 1), "beside the main column");
            Assert.That(side[1].Y, Is.GreaterThan(side[0].Y + side[0].Height - 1), "Trains moving under Routes");
            Assert.That(side[2].Y, Is.GreaterThan(side[1].Y + side[1].Height - 1), "Connections under Trains moving");
        });
    }

    [Test]
    public async Task On_a_phone_it_is_one_column() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync(390, 844);
        await page.GotoAsync(server.Url + "/status");
        await Expect(page.Locator("#dcc-turnouts")).ToBeVisibleAsync();

        var c = (await page.Locator("#dcc-connections").BoundingBoxAsync())!;
        var t = (await page.Locator("#dcc-turnouts").BoundingBoxAsync())!;
        var scroll = await page.EvaluateAsync<int>("document.documentElement.scrollWidth");
        Assert.Multiple(() => {
            Assert.That(c.Width, Is.EqualTo(t.Width).Within(1), "Connections is as wide as Turnouts");
            Assert.That(c.Y, Is.GreaterThan(t.Y), "and under it");
            Assert.That(scroll, Is.LessThanOrEqualTo(390), "no sideways scroll");
        });
    }

    [Test]
    public async Task An_occupied_block_is_amber() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync(1400, 900);
        await page.GotoAsync(server.Url + "/status");
        await Expect(page.Locator("#dcc-blocks")).ToBeVisibleAsync();

        await Forms.PostAsync(server, "/api/sim/blocks/A", """{"occupied":true}""");

        var occupied = page.Locator("#dcc-blocks .dcc-chip--occupied");
        await Expect(occupied).ToHaveCountAsync(1);
        await Expect(occupied).ToHaveCSSAsync("border-top-color", "rgb(242, 178, 48)");
        await SmokeTests.Screenshot(page, "status-grid.png");
    }

    [Test]
    public async Task The_heading_bar_is_dark_and_the_sidebar_marks_the_page() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync(1400, 900);
        await page.GotoAsync(server.Url + "/status");
        await Expect(page.Locator("#dcc-turnouts")).ToBeVisibleAsync();

        // The 2026-12-23 refresh: a dark bar in the style's --dcc-topbar (Cobalt's #1E2634), the open section in the soft fill.
        await Expect(page.Locator("header.dcc-heading")).ToHaveCSSAsync("background-color", "rgb(23, 32, 43)");
        await Expect(page.Locator(".dcc-side a[aria-current=page]")).ToHaveTextAsync("Status");
        var soft = await page.EvaluateAsync<string>("() => { const d = document.createElement('div'); d.style.background = 'var(--dcc-soft)'; document.body.append(d); const c = getComputedStyle(d).backgroundColor; d.remove(); return c; }");
        await Expect(page.Locator(".dcc-side a[aria-current=page]")).ToHaveCSSAsync("background-color", soft);

        var phone = await NewPageAsync(390, 844);
        await phone.GotoAsync(server.Url + "/status");
        await Expect(phone.Locator("#dcc-turnouts")).ToBeVisibleAsync();
        Assert.That(await phone.EvaluateAsync<int>("document.documentElement.scrollWidth"), Is.LessThanOrEqualTo(390), "no sideways scroll");
        await SmokeTests.Screenshot(phone, "status-phone-light.png");
    }

    private async Task<IPage> NewPageAsync(int width, int height) {
        var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = width, Height = height } });
        _contexts.Add(context);
        return await context.NewPageAsync();
    }
}
