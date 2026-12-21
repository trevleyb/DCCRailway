using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace DCCRailway.Web.E2E;

/// <summary>The Status board as a grid of cards, in a real browser: Connections beside Trains moving, bottoms lined up; one
/// column below 1100 px with no sideways scroll; an occupied block in amber.</summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class StatusGridTests {
    private readonly List<IBrowserContext> _contexts = [];

    [TearDown]
    public async Task CloseContextsAsync() {
        foreach (var context in _contexts) await context.DisposeAsync();
        _contexts.Clear();
    }

    [Test]
    public async Task Connections_and_trains_moving_line_up() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync(1400, 900);
        await page.GotoAsync(server.Url + "/status");
        await Expect(page.Locator("#dcc-trains")).ToBeVisibleAsync();

        var c = (await page.Locator("#dcc-connections").BoundingBoxAsync())!;
        var t = (await page.Locator("#dcc-trains").BoundingBoxAsync())!;
        Assert.Multiple(() => {
            Assert.That(t.X, Is.GreaterThan(c.X + c.Width - 1), "Trains moving is beside Connections");
            Assert.That(t.Y, Is.EqualTo(c.Y).Within(1), "their tops line up");
            Assert.That(t.Y + t.Height, Is.EqualTo(c.Y + c.Height).Within(1), "their bottoms line up");
        });
    }

    [Test]
    public async Task Below_1100_px_it_is_one_column() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync(1099, 900);
        await page.GotoAsync(server.Url + "/status");
        await Expect(page.Locator("#dcc-turnouts")).ToBeVisibleAsync();

        var c = (await page.Locator("#dcc-connections").BoundingBoxAsync())!;
        var t = (await page.Locator("#dcc-turnouts").BoundingBoxAsync())!;
        var scroll = await page.EvaluateAsync<int>("document.documentElement.scrollWidth");
        Assert.Multiple(() => {
            Assert.That(c.X + c.Width, Is.EqualTo(t.X + t.Width).Within(30), "Connections is as wide as Turnouts");
            Assert.That(scroll, Is.LessThanOrEqualTo(1099), "no sideways scroll");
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
    public async Task The_top_bar_is_light() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync(1400, 900);
        await page.GotoAsync(server.Url + "/status");
        await Expect(page.Locator("#dcc-turnouts")).ToBeVisibleAsync();

        await Expect(page.Locator(".dcc-topbar")).ToHaveCSSAsync("background-color", "rgb(255, 255, 255)");
        await Expect(page.Locator(".dcc-topbar nav a[aria-current=page]")).ToHaveCSSAsync("background-color", "rgb(41, 82, 227)");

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
