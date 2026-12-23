using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;
using static DCCRailway.Web.E2E.Forms;
using static DCCRailway.Web.E2E.SmokeTests;

namespace DCCRailway.Web.E2E;

/// <summary>
/// Routes from the plan in a real browser against a real dcc-server on the demo layout: a route traced on the main line, saved,
/// set from the Routes page and marked along its track on Run trains; a suggested route added; the route page on a phone.
/// </summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class RoutesFromPlanTests {
    private static readonly ViewportSize Phone = new() { Width = 390, Height = 844 };
    private readonly List<IBrowserContext> _contexts = [];

    [TearDown]
    public async Task CloseContextsAsync() {
        foreach (var context in _contexts) await context.DisposeAsync();
        _contexts.Clear();
    }

    [Test]
    public async Task A_route_traced_on_the_main_line_is_set_and_marked_along_its_track() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync();
        page.SetDefaultTimeout(20_000);
        await page.GotoAsync(server.Url + "/add/routes");
        var form = page.Locator(".dcc-form");
        await TextAsync(form, "Id", "A-to-D");

        var trace = page.Locator(".dcc-route-trace");
        await trace.GetByLabel("Panel", new() { Exact = true }).SelectOptionAsync("main-line");
        await trace.Locator("[data-piece='0']").ClickAsync();
        await Expect(trace.Locator(".dcc-trace-status")).ToHaveTextAsync("Starts at block A. Tap where it ends.");
        await trace.Locator("[data-piece='10']").ClickAsync();
        await Expect(trace.Locator(".dcc-trace-status")).ToHaveTextAsync("1 way from block A to block D.");
        Directory.CreateDirectory(E2ERun.ScreenshotFolder);
        await Screenshot(page, "route-traced.png");
        await trace.GetByRole(AriaRole.Button, new() { Name = "Use this way" }).ClickAsync();
        await Expect(page.Locator(".dcc-would")).ToContainTextAsync("t2");
        await SaveAsync(page, "/routes");

        var row = page.Locator("table.dcc-list[data-kind=routes] tbody tr[data-id='A-to-D']");
        await row.GetByRole(AriaRole.Button, new() { Name = "Set route A-to-D", Exact = true }).ClickAsync();
        await Expect(row.Locator("td").Nth(3)).ToHaveTextAsync("Set");

        await page.GotoAsync(server.Url + "/run?panel=main-line");
        var box = page.Locator(".dcc-panel-box");
        await Expect(box.Locator("[data-piece]").First).ToBeVisibleAsync();
        await Expect(box.Locator("line.dcc-panel-route")).ToHaveCountAsync(0); // the turnouts show the path; nothing is recoloured
        await Screenshot(page, "route-marked.png");
    }

    [Test]
    public async Task A_suggested_route_is_added() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync();
        page.SetDefaultTimeout(20_000);
        await page.GotoAsync(server.Url + "/routes");
        await page.GetByRole(AriaRole.Link, new() { Name = "Suggest routes from the plan" }).ClickAsync();

        var names = page.Locator(".dcc-suggestion-name");
        await Expect(names).ToHaveTextAsync(["A to D", "C to A"]); // C runs on through the link to the yard: an open end
        await page.Locator(".dcc-suggestion").Filter(new() { HasText = "A to D" }).GetByRole(AriaRole.Button, new() { Name = "Show" }).ClickAsync();
        await Expect(page.Locator(".dcc-suggestions .dcc-panel-trace").First).ToBeAttachedAsync();
        await Screenshot(page, "route-suggestions.png");
        await page.Locator(".dcc-suggestion").Filter(new() { HasText = "A to D" }).GetByRole(AriaRole.Button, new() { Name = "Add this route" }).ClickAsync();

        await Expect(names).ToHaveTextAsync(["C to A"]);
        var routes = await GetAsync(server, "/api/routes");
        Assert.That(routes.ToString(), Does.Contain("\"A-to-D\""));
    }

    [Test]
    public async Task The_route_page_fits_a_phone() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync(Phone);
        page.SetDefaultTimeout(20_000);
        await page.GotoAsync(server.Url + "/routes/A-to-B");
        await Expect(page.Locator(".dcc-route-trace svg.dcc-panel")).ToBeVisibleAsync();
        await Expect(page.Locator(".dcc-would li").First).ToBeVisibleAsync();

        Assert.That(await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth"), Is.LessThanOrEqualTo(Phone.Width));
        foreach (var control in await page.Locator(".dcc-route-trace select, .dcc-route-trace button, .dcc-clashes a").AllAsync()) {
            var b = (await control.BoundingBoxAsync())!;
            Assert.That(b.Height, Is.GreaterThanOrEqualTo(44), $"{await control.TextContentAsync()} is {b.Height} high");
        }
        await Screenshot(page, "route-page-phone.png");
    }

    private async Task<IPage> NewPageAsync(ViewportSize? viewport = null) {
        var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = viewport ?? new ViewportSize { Width = 1280, Height = 900 } });
        _contexts.Add(context);
        return await context.NewPageAsync();
    }
}
