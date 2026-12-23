using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace DCCRailway.Web.E2E;

/// <summary>Styles, words for states and the Settings pages (R3 of the 2026-12-23 refresh), in a real browser on the demo layout.</summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class StyleRulesTests {
    private static readonly (int Width, int Height)[] Sizes = [(1300, 900), (390, 844)];

    [Test]
    public async Task Appearance_and_Words_pass_the_layout_rules() {
        await using var server = await ServerProcess.StartAsync();
        var broken = new List<string>();
        foreach (var (width, height) in Sizes) {
            await using var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new() { Width = width, Height = height } });
            var page = await context.NewPageAsync();
            foreach (var (path, ready) in new[] { ("settings/appearance", ".dcc-style-plan"), ("settings/words", "table.dcc-list[data-kind='words']") }) {
                await page.GotoAsync($"{server.Url}/{path}");
                await Expect(page.Locator(ready)).ToBeVisibleAsync();
                await page.WaitForTimeoutAsync(300);
                var tabs = await page.EvaluateAsync<double>("""
                    () => {
                        const kids = [...document.querySelectorAll('.dcc-settings-tabs > a')];
                        const mid = k => { const r = k.getBoundingClientRect(); return r.top + r.height / 2; };
                        return Math.max(...kids.map(k => Math.abs(mid(k) - mid(kids[0]))));
                    }
                    """);
                if (tabs > 2) broken.Add($"{width} px {path}: the tabs are not one line ({tabs:0} px apart)");
                broken.AddRange((await LayoutRules.CheckAsync(page)).Select(b => $"{width} px {path}: {b}"));
            }
        }
        Assert.That(broken, Is.Empty);
    }

    [TestCase("Signal orange", "#2A2420")]
    [TestCase("Cobalt", "#17202B")]
    [TestCase("Heritage", "#16352A")]
    [TestCase("Transit", "#0E2A33")]
    public async Task The_heading_bar_is_the_styles_topbar(string style, string topbar) {
        await using var server = await ServerProcess.StartAsync();
        await using var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new() { Width = 1300, Height = 900 } });
        var page = await context.NewPageAsync();
        await Use(page, server, style);
        var background = await page.EvaluateAsync<string>("() => getComputedStyle(document.querySelector('header.dcc-heading')).backgroundColor");
        Assert.That(background, Is.EqualTo(Rgb(topbar)));
    }

    [Test]
    public async Task Heritage_says_normal_on_the_status_page() {
        await using var server = await ServerProcess.StartAsync();
        await using var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new() { Width = 1300, Height = 900 } });
        var page = await context.NewPageAsync();
        await Use(page, server, "Heritage");
        await page.GotoAsync($"{server.Url}/status");
        var chip = page.Locator("[aria-label^='Turnout ']").First;
        await Expect(chip).ToHaveAttributeAsync("aria-label", new System.Text.RegularExpressions.Regex(", (normal|reverse|not known)$"));
        await Expect(page.Locator("[aria-label^='Turnout '][aria-label$=', closed']")).ToHaveCountAsync(0);
    }

    [Test]
    public async Task A_built_in_styles_route_look_is_fixed() {
        await using var server = await ServerProcess.StartAsync();
        await using var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new() { Width = 1300, Height = 900 } });
        var page = await context.NewPageAsync();
        await page.GotoAsync($"{server.Url}/settings/appearance");
        await Expect(page.Locator(".dcc-style-plan .dcc-vopt").First).ToBeDisabledAsync(); // Cobalt: built in
        await Expect(page.Locator(".dcc-style-plan .dcc-card-h")).ToContainTextAsync("Built-in styles: make a copy to change these");
    }

    private static async Task Use(IPage page, ServerProcess server, string style) {
        await page.GotoAsync($"{server.Url}/settings/appearance");
        var row = page.Locator(".dcc-style-row").Filter(new() { HasText = style });
        await Expect(row).ToBeVisibleAsync();
        if (await row.Locator("button.dcc-style-use").CountAsync() > 0) await row.Locator("button.dcc-style-use").ClickAsync();
        await Expect(row.Locator(".dcc-style-inuse")).ToBeVisibleAsync();
    }

    private static string Rgb(string hex) =>
        $"rgb({Convert.ToInt32(hex[1..3], 16)}, {Convert.ToInt32(hex[3..5], 16)}, {Convert.ToInt32(hex[5..7], 16)})";
}
