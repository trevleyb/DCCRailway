using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace DCCRailway.Web.E2E;

/// <summary>
/// The list pages (R4a, prototype §5–§8): the layout rules hold wide and on a phone; every accessory kind's table has the same
/// column widths; the roster's headings stay on one line; the details panel is 260 px wide; and the connection cards are all one
/// height with their buttons on one bottom line.
/// </summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class ListRulesTests {
    private static readonly string[] Pages = ["accessories/turnouts", "accessories/sensors", "roster", "status", "connections",
        "routes", "layouts", "trains", "stock", "signal-systems", "settings/plan"];
    private static readonly string[] Kinds = ["turnouts", "lights", "sensors", "signals", "blocks", "turntables"];

    [TestCase(1300, 900)]
    [TestCase(390, 844)]
    public async Task The_list_pages_keep_the_rules(int width, int height) {
        await using var server = await ServerProcess.StartAsync();
        await using var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new() { Width = width, Height = height } });
        var page = await context.NewPageAsync();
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

    [Test] // R4b (prototype §11)
    public async Task The_picked_route_is_drawn_on_its_panel_beside_the_list() {
        await using var server = await ServerProcess.StartAsync();
        var page = await WideAsync();
        await page.GotoAsync($"{server.Url}/routes");
        await Expect(page.Locator("table.dcc-list[data-kind=routes] tbody tr.is-selected")).ToBeVisibleAsync();
        var plan = page.Locator(".dcc-route-plan");
        await Expect(plan).ToBeVisibleAsync();
        if (await plan.Locator("svg").CountAsync() > 0) await Expect(plan.Locator(".dcc-panel-trace").First).ToBeAttachedAsync();
        var list = await page.Locator("table.dcc-list[data-kind=routes]").BoundingBoxAsync();
        var side = await page.Locator(".dcc-route-side").BoundingBoxAsync();
        Assert.That(side!.X, Is.GreaterThan(list!.X + list.Width - 1), "the details are beside the list");
    }

    [Test]
    public async Task Every_accessory_kind_has_the_same_column_widths() {
        await using var server = await ServerProcess.StartAsync();
        var page = await WideAsync();
        var widths = new Dictionary<string, string>();
        foreach (var kind in Kinds) {
            await page.GotoAsync($"{server.Url}/accessories/{kind}");
            await Expect(page.Locator(".dcc-list-tabs a[aria-current=page]")).ToBeVisibleAsync();
            await page.WaitForTimeoutAsync(500);
            var table = page.Locator("table.dcc-list[data-kind=accessories]");
            if (await table.CountAsync() == 0) continue; // a kind with none has no table
            widths[kind] = string.Join(",", await page.EvaluateAsync<int[]>(
                "() => [...document.querySelectorAll('table.dcc-list thead th')].map(th => Math.round(th.getBoundingClientRect().width))"));
        }
        Assert.That(widths, Is.Not.Empty);
        Assert.That(widths.Values.Distinct(), Has.Exactly(1).Items, string.Join("; ", widths.Select(w => $"{w.Key}: {w.Value}")));
    }

    [Test]
    public async Task Roster_headings_stay_on_one_line_and_the_details_are_260_px() {
        await using var server = await ServerProcess.StartAsync();
        var page = await WideAsync();
        await page.GotoAsync($"{server.Url}/roster");
        await Expect(page.Locator("table.dcc-list[data-kind=roster] tbody tr[data-id]").First).ToBeVisibleAsync();
        var tall = await page.EvaluateAsync<string[]>(
            "() => [...document.querySelectorAll('table.dcc-list thead th')].filter(th => th.textContent.trim() && th.scrollHeight > 30).map(th => th.textContent.trim())");
        Assert.That(tall, Is.Empty, "a heading wraps onto two lines");
        var details = await page.Locator("aside.dcc-details").BoundingBoxAsync();
        Assert.That(details!.Width, Is.EqualTo(260).Within(1));
    }

    [Test]
    public async Task Connection_cards_are_one_height_with_their_buttons_on_one_line() {
        await using var server = await ServerProcess.StartAsync();
        var page = await WideAsync();
        await page.GotoAsync($"{server.Url}/connections");
        await Expect(page.Locator(".dcc-conn-card").First).ToBeVisibleAsync();
        await page.WaitForTimeoutAsync(400);
        var heights = await page.EvaluateAsync<int[]>("() => [...document.querySelectorAll('.dcc-grid3 > .dcc-item')].map(c => Math.round(c.getBoundingClientRect().height))");
        var bottoms = await page.EvaluateAsync<int[]>("() => [...document.querySelectorAll('.dcc-conn-buttons')].map(b => Math.round(b.getBoundingClientRect().bottom))");
        Assert.Multiple(() => {
            Assert.That(heights.Distinct(), Has.Exactly(1).Items, string.Join(",", heights));
            Assert.That(bottoms.Distinct(), Has.Exactly(1).Items, string.Join(",", bottoms));
        });
    }

    private static async Task<IPage> WideAsync() {
        var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new() { Width = 1300, Height = 900 } });
        return await context.NewPageAsync();
    }
}
