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
}
