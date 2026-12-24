using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace DCCRailway.Web.E2E;

/// <summary>
/// The metro map in a real browser, on the demo layout's main-line panel, whose first piece is on <c>main-1</c>: Transit draws it
/// in its westbound magenta, Cobalt in the layout's own green, and a change of style on the device redraws it at once.
/// </summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class MetroMapTests {
    private const string Westbound = "rgb(194, 37, 92)", LayoutGreen = "rgb(46, 125, 50)"; // #C2255C, main-1's #2E7D32
    private readonly List<IBrowserContext> _contexts = [];

    [TearDown]
    public async Task CloseContextsAsync() {
        foreach (var context in _contexts) await context.DisposeAsync();
        _contexts.Clear();
    }

    [Test]
    public async Task Transit_draws_the_first_main_westbound() {
        await using var server = await ServerProcess.StartAsync();
        var page = await OpenAsync(server, "transit");
        await Expect(MainLeg(page)).ToHaveCSSAsync("stroke", Westbound);
    }

    [Test]
    public async Task Cobalt_keeps_the_layouts_line_colours() {
        await using var server = await ServerProcess.StartAsync();
        var page = await OpenAsync(server, "cobalt");
        await Expect(MainStripe(page)).ToHaveCSSAsync("stroke", LayoutGreen); // R11: the line's colour is the stripe on the slate track
    }

    [Test] // RF2
    public async Task The_plan_follows_a_change_of_style() {
        await using var server = await ServerProcess.StartAsync();
        var page = await OpenAsync(server, "cobalt");
        await Expect(MainStripe(page)).ToHaveCSSAsync("stroke", LayoutGreen); // R11: the line's colour is the stripe on the slate track

        await page.GetByRole(AriaRole.Link, new() { Name = "Settings", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "Appearance", Exact = true }).ClickAsync();
        var transit = page.Locator(".dcc-style-row").Filter(new() { HasText = "Transit" });
        await transit.GetByRole(AriaRole.Button, new() { Name = "Use on this device" }).ClickAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "Run trains", Exact = true }).ClickAsync();

        await Expect(MainLeg(page)).ToHaveCSSAsync("stroke", Westbound);
    }

    [Test] // the review: painting one line over another must show, so the editor keeps the lines' own colours
    public async Task The_panel_editor_keeps_the_lines_own_colours_in_transit() {
        await using var server = await ServerProcess.StartAsync();
        var page = await OpenAsync(server, "transit");
        await page.GotoAsync(server.Url + "/panels/main-line");
        await Expect(page.Locator(".dcc-pe-tools")).ToBeVisibleAsync();
        await Expect(page.Locator(".dcc-editor-canvas [data-piece='0'] .dcc-panel-line-accent").First).ToHaveCSSAsync("stroke", LayoutGreen);
    }

    private static ILocator MainLeg(IPage page) => page.Locator("[data-piece='0'] .dcc-panel-leg").First;

    private static ILocator MainStripe(IPage page) => page.Locator("[data-piece='0'] .dcc-panel-line-accent").First;

    private async Task<IPage> OpenAsync(ServerProcess server, string style) {
        var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new() { Width = 1400, Height = 900 } });
        _contexts.Add(context);
        await context.AddInitScriptAsync($"localStorage.setItem('dcc.style', '{style}')");
        var page = await context.NewPageAsync();
        await page.GotoAsync(server.Url + "/run");
        await Expect(page.Locator(".dcc-run-plan").First).ToBeVisibleAsync();
        return page;
    }
}
