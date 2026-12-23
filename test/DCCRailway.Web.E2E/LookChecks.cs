using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace DCCRailway.Web.E2E;

/// <summary>
/// The look, checked against screenshot baselines (see <see cref="ScreenshotCheck"/>): Run trains and the throttle in each
/// built-in style, and the Status board and the editing pages in Cobalt; and in dark, on a device set to dark, Run trains in each
/// style and a few key pages in Cobalt. Also, without a screenshot, that a moving loco's Stop and Emergency stop are red in every
/// style.
/// </summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class LookChecks {
    private static readonly ViewportSize Desktop = new() { Width = 1400, Height = 900 };
    private static readonly ViewportSize Phone = new() { Width = 390, Height = 844 };
    private static readonly Dictionary<string, string> Accents = new() {
        ["orange"] = "#F26B1D", ["cobalt"] = "#2952E3", ["heritage"] = "#1E6B4A", ["transit"] = "#0B7480"
    };
    private readonly List<IBrowserContext> _contexts = [];

    [TearDown]
    public async Task CloseContextsAsync() {
        foreach (var context in _contexts) await context.DisposeAsync();
        _contexts.Clear();
    }

    [Test] // RF5: the style really is the one named
    public async Task Run_trains_in_each_style([Values("orange", "cobalt", "heritage", "transit")] string style) {
        await using var server = await ServerProcess.StartAsync();
        var page = await OpenAsync(server, Desktop, style, "/run", ".dcc-run-plan");
        var accent = await page.EvaluateAsync<string>("() => getComputedStyle(document.documentElement).getPropertyValue('--dcc-accent').trim()");
        var ink = await page.EvaluateAsync<string>("() => getComputedStyle(document.documentElement).getPropertyValue('--dcc-accent-ink').trim()");
        Assert.Multiple(() => {
            Assert.That(accent, Is.EqualTo(Accents[style]).IgnoreCase);
            Assert.That(ink, Is.EqualTo(style == "orange" ? "#15202E" : "#FFFFFF").IgnoreCase, "text on the accent keeps 4.5:1");
        });
        await ScreenshotCheck.MatchAsync(page, $"run-trains-{style}");
    }

    [Test]
    public async Task The_throttle_in_each_style([Values("orange", "cobalt", "heritage", "transit")] string style) {
        await using var server = await ServerProcess.StartAsync();
        var page = await OpenAsync(server, Phone, style, "/throttle", "button.dcc-pick-loco");
        await ScreenshotCheck.MatchAsync(page, $"throttle-{style}");
    }

    [TestCase("status", false, "/status", "#dcc-turnouts", null)]
    [TestCase("status-phone", true, "/status", "#dcc-turnouts", null)]
    [TestCase("accessories", false, "/accessories", "table.dcc-list tbody tr", null)]
    [TestCase("turnout", false, "/accessories/turnouts/t1", ".dcc-form", null)]
    [TestCase("turnout-phone", true, "/accessories/turnouts/t1", ".dcc-form", null)]
    [TestCase("turntable", false, "/accessories/turntables/tt", ".dcc-wheel-preview .dcc-wheel-bay", null)]
    [TestCase("turntable-phone", true, "/accessories/turntables/tt", ".dcc-wheel-preview .dcc-wheel-bay", null)]
    [TestCase("loco", false, "/roster/gp9", ".dcc-form", null)]
    [TestCase("settings", false, "/settings", ".dcc-settings-tabs", "Layout name")]
    [TestCase("appearance", false, "/settings/appearance", ".dcc-style-preview", null)]
    [TestCase("panel-editor", false, "/panels/main-line", ".dcc-editor-tools", null)]
    [TestCase("panel-editor-phone", true, "/panels/main-line", ".dcc-editor-tools", null)]
    public async Task Pages_in_cobalt(string name, bool phone, string path, string ready, string? maskField) {
        await using var server = await ServerProcess.StartAsync();
        var page = await OpenAsync(server, phone ? Phone : Desktop, "cobalt", path, ready);
        // A field holding the random layout name is masked like the name in the top bar.
        await ScreenshotCheck.MatchAsync(page, name, maskField is null ? null : [page.GetByLabel(maskField)]);
    }

    [Test]
    public async Task Run_trains_in_each_style_dark([Values("orange", "cobalt", "heritage", "transit")] string style) {
        await using var server = await ServerProcess.StartAsync();
        var page = await OpenAsync(server, Desktop, style, "/run", ".dcc-run-plan", ColorScheme.Dark);
        await ScreenshotCheck.MatchAsync(page, $"run-trains-{style}-dark");
    }

    [Test]
    public async Task The_throttle_in_dark() {
        await using var server = await ServerProcess.StartAsync();
        var page = await OpenAsync(server, Phone, "cobalt", "/throttle", "button.dcc-pick-loco", ColorScheme.Dark);
        await ScreenshotCheck.MatchAsync(page, "throttle-cobalt-dark");
    }

    [TestCase("connections", false)]
    [TestCase("connections-phone", true)]
    public async Task Connections_in_cobalt(string name, bool phone) {
        // Deferred minor of the styling step 5 review: the event log's lines and their times change on every run, so the log
        // list is masked; its card, filters and the rest of the page are checked.
        await using var server = await ServerProcess.StartAsync();
        var page = await OpenAsync(server, phone ? Phone : Desktop, "cobalt", "/connections", ".dcc-conn-card");
        await ScreenshotCheck.MatchAsync(page, name, [page.Locator(".dcc-log")]);
    }

    [TestCase("status-dark", "/status", "#dcc-turnouts", null)]
    [TestCase("accessories-dark", "/accessories", "table.dcc-list tbody tr", null)] // the list table, its header and rows in dark
    [TestCase("turnout-dark", "/accessories/turnouts/t1", ".dcc-form", null)]
    [TestCase("settings-dark", "/settings", ".dcc-settings-tabs", "Layout name")]
    [TestCase("panel-editor-dark", "/panels/main-line", ".dcc-editor-tools", null)]
    public async Task Pages_in_cobalt_dark(string name, string path, string ready, string? maskField) {
        await using var server = await ServerProcess.StartAsync();
        var page = await OpenAsync(server, Desktop, "cobalt", path, ready, ColorScheme.Dark);
        await ScreenshotCheck.MatchAsync(page, name, maskField is null ? null : [page.GetByLabel(maskField)]);
    }

    [Test] // the step 4 review's coverage gap: every style, and a loco that is moving
    public async Task A_moving_loco_stop_is_red_in_each_style([Values("orange", "cobalt", "heritage", "transit")] string style) {
        await using var server = await ServerProcess.StartAsync();
        var page = await OpenAsync(server, Phone, style, "/throttle", "button.dcc-pick-loco");
        await page.Locator("button.dcc-pick-loco").Filter(new() { HasTextRegex = new System.Text.RegularExpressions.Regex("^gp9 ") }).ClickAsync();
        await Expect(page.Locator(".dcc-throttle-loco")).ToContainTextAsync("gp9");
        await Expect(page.Locator("input.dcc-lever")).ToBeEnabledAsync();
        await page.Locator("input.dcc-lever").FillAsync("20");

        await Expect(page.Locator("button.dcc-throttle-stop").First).ToHaveCSSAsync("border-top-color", "rgb(212, 47, 30)"); // R7b: the danger button's red edge
        await Expect(page.Locator(".dcc-heading button.dcc-stop-all")).ToHaveCSSAsync("background-color", "rgb(212, 47, 30)");
    }

    /// <summary>A browser of the given size whose device has picked <paramref name="style"/>, on <paramref name="path"/>
    /// once <paramref name="ready"/> shows; the device's light or dark setting is <paramref name="scheme"/> (light when null).</summary>
    private async Task<IPage> OpenAsync(ServerProcess server, ViewportSize size, string style, string path, string ready, ColorScheme? scheme = null) {
        var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = size, ColorScheme = scheme ?? ColorScheme.Light });
        _contexts.Add(context);
        await context.AddInitScriptAsync($"localStorage.setItem('dcc.style', '{style}')");
        var page = await context.NewPageAsync();
        await page.GotoAsync(server.Url + path);
        await Expect(page.Locator(ready).First).ToBeVisibleAsync();
        // R4a: the heading bar's connection lamps settle (every one lit) and the fonts finish loading before the picture, or a
        // shot taken while simB is still connecting differs on its name by a few pixels.
        await page.WaitForFunctionAsync("""
            () => { const dots = [...document.querySelectorAll('.dcc-heading-conns .dcc-lampdot')];
                    return dots.every(d => d.classList.contains('dcc-lampdot--on')); }
            """);
        await page.EvaluateAsync("() => document.fonts.ready.then(() => true)");
        return page;
    }
}
