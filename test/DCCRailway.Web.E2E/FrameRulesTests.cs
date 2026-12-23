using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace DCCRailway.Web.E2E;

/// <summary>The frame round every page (2026-12-23 refresh) keeps the layout rules on every section page, wide and on a phone.</summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class FrameRulesTests {
    private static readonly string[] Pages = ["run", "status", "throttle", "routes", "accessories", "roster", "connections", "layouts", "settings"];

    [Test]
    public async Task Every_section_page_keeps_the_rules() {
        await using var server = await ServerProcess.StartAsync();
        await using var wide = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new() { Width = 1300, Height = 900 } });
        var page = await wide.NewPageAsync();
        var broken = new List<string>();
        foreach (var path in Pages) {
            await page.GotoAsync($"{server.Url}/{path}");
            await Expect(page.Locator($".dcc-side a[href='{path}'][aria-current=page]")).ToBeVisibleAsync();
            await page.WaitForTimeoutAsync(300); // let the page's first data arrive
            broken.AddRange((await LayoutRules.CheckAsync(page)).Select(b => $"/{path}: {b}"));
        }
        Assert.That(broken, Is.Empty);
    }

    [Test]
    public async Task On_a_phone_the_tab_bar_takes_the_sidebars_place() {
        await using var server = await ServerProcess.StartAsync();
        await using var phone = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new() { Width = 390, Height = 844 }, HasTouch = true });
        var page = await phone.NewPageAsync();
        var wider = new List<string>();
        foreach (var path in Pages) {
            await page.GotoAsync($"{server.Url}/{path}");
            await Expect(page.Locator(".dcc-tabbar")).ToBeVisibleAsync();
            await Expect(page.Locator(".dcc-side")).ToBeHiddenAsync();
            await page.WaitForTimeoutAsync(300);
            var scroll = await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth - document.documentElement.clientWidth");
            if (scroll > 0) wider.Add($"/{path} scrolls sideways by {scroll} px");
        }
        Assert.That(wider, Is.Empty);
    }

    // final review of R1: between a phone and a computer (a tablet upright) and on the narrowest phones the bar stayed too wide
    [TestCase(768, 1024)]
    [TestCase(320, 640)]
    public async Task The_heading_bar_fits_every_width(int width, int height) {
        await using var server = await ServerProcess.StartAsync();
        await using var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new() { Width = width, Height = height } });
        var page = await context.NewPageAsync();
        var wider = new List<string>();
        foreach (var path in Pages) {
            await page.GotoAsync($"{server.Url}/{path}");
            await Expect(page.Locator("header.dcc-heading")).ToBeVisibleAsync();
            await page.WaitForTimeoutAsync(300);
            var bar = await page.EvaluateAsync<int>("() => { const h = document.querySelector('header.dcc-heading'); return h.scrollWidth - h.clientWidth; }");
            var doc = await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth - document.documentElement.clientWidth");
            var stop = await page.EvaluateAsync<double>("() => document.querySelector('.dcc-stop-all').getBoundingClientRect().right");
            if (bar > 0) wider.Add($"/{path}: the bar is {bar} px too wide");
            if (doc > 0) wider.Add($"/{path}: the page scrolls sideways by {doc} px");
            if (stop > width) wider.Add($"/{path}: Stop all ends at {stop:0} px, past the screen's {width}");
        }
        Assert.That(wider, Is.Empty);
    }
}
