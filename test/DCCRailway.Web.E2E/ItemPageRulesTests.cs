using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace DCCRailway.Web.E2E;

/// <summary>
/// The item pages (R5, prototype §2d, §4, §7, §9): the layout rules hold wide and on a phone, nothing scrolls sideways; the
/// loco's function keys are two tables side by side when wide and one above the other on a phone.
/// </summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class ItemPageRulesTests {
    private static readonly string[] Pages = ["roster/gp9", "add/locos", "roster/gp9/decoder", "connections/sim", "accessories/turnouts/t1",
        "settings"];

    [TestCase(1300, 900)]
    [TestCase(390, 844)]
    public async Task The_item_pages_keep_the_rules(int width, int height) {
        await using var server = await ServerProcess.StartAsync();
        var page = await PageAsync(width, height);
        var broken = new List<string>();
        foreach (var path in Pages) {
            await page.GotoAsync($"{server.Url}/{path}");
            await Expect(page.Locator("h1")).ToBeVisibleAsync();
            await page.WaitForTimeoutAsync(400);
            broken.AddRange((await LayoutRules.CheckAsync(page)).Select(b => $"/{path}: {b}"));
            var scroll = await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth - document.documentElement.clientWidth");
            if (scroll > 0) broken.Add($"/{path} scrolls sideways by {scroll} px");
        }
        Assert.That(broken, Is.Empty);
    }

    [TestCase(1300, true)]
    [TestCase(390, false)]
    public async Task The_function_keys_are_side_by_side_when_wide(int width, bool beside) {
        await using var server = await ServerProcess.StartAsync();
        var page = await PageAsync(width, 900);
        await page.GotoAsync($"{server.Url}/roster/gp9");
        var tables = page.Locator("table.dcc-fkeys-table");
        await Expect(tables).ToHaveCountAsync(2);
        var first = (await tables.Nth(0).BoundingBoxAsync())!;
        var second = (await tables.Nth(1).BoundingBoxAsync())!;
        Assert.That(Math.Abs(first.Y - second.Y) < 1, Is.EqualTo(beside), $"first at {first.X},{first.Y}; second at {second.X},{second.Y}");
    }

    [Test] // final review M2: the decoder page's controls are 44 px on a phone
    public async Task The_decoder_page_fits_a_phone() {
        await using var server = await ServerProcess.StartAsync();
        var page = await PageAsync(390, 844);
        await page.GotoAsync($"{server.Url}/roster/gp9/decoder");
        await Expect(page.Locator(".dcc-decoder-top")).ToBeVisibleAsync();
        await Forms.AssertFitsAPhoneAsync(page, 390, "/roster/gp9/decoder");
    }

    private readonly List<IBrowserContext> _contexts = [];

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
