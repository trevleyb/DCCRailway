using System.Text;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace DCCRailway.Web.E2E;

/// <summary>
/// Dark mode in a real browser: a style that follows the device goes dark on a dark device and follows a change without a reload;
/// a light-only style stays light; stop red and occupied amber keep their colours; Radzen's own surfaces and the track plan go dark.
/// Cobalt (the default, following the device) unless said otherwise. Its dark colours come from StyleTokens: the page background
/// #1C242F, the panel #242D3A, the text #E6EBF2.
/// </summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class DarkModeTests {
    private const string DarkBg = "rgb(29, 36, 47)", DarkPanel = "rgb(36, 46, 58)", DarkText = "rgb(230, 235, 242)";
    private const string LightBg = "rgb(242, 244, 248)", White = "rgb(255, 255, 255)";
    private readonly List<IBrowserContext> _contexts = [];

    [TearDown]
    public async Task CloseContextsAsync() {
        foreach (var context in _contexts) await context.DisposeAsync();
        _contexts.Clear();
    }

    [Test]
    public async Task A_dark_device_gets_the_dark_palette() {
        await using var server = await ServerProcess.StartAsync();
        var page = await OpenAsync(server, ColorScheme.Dark, "/status", "#dcc-turnouts");
        Assert.That(await BodyBackgroundAsync(page), Is.EqualTo(DarkBg));
        Assert.That(await page.EvaluateAsync<string>("() => getComputedStyle(document.documentElement).colorScheme"), Is.EqualTo("dark"));
    }

    [Test] // RF2
    public async Task The_page_follows_the_device_without_a_reload() {
        await using var server = await ServerProcess.StartAsync();
        var page = await OpenAsync(server, ColorScheme.Light, "/status", "#dcc-turnouts");
        Assert.That(await BodyBackgroundAsync(page), Is.EqualTo(LightBg));
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
        await Expect(page.Locator("body")).ToHaveCSSAsync("background-color", DarkBg);
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light });
        await Expect(page.Locator("body")).ToHaveCSSAsync("background-color", LightBg);
    }

    [Test]
    public async Task A_light_only_style_stays_light_on_a_dark_device() {
        await using var server = await ServerProcess.StartAsync();
        await PostAsync(server, "/api/config/edits",
            """[{"op":"add","kind":"styles","item":{"id":"light-test","name":"Light test","accent":"#7A3EC8","background":"#F4F1FA"}}]""");
        var page = await OpenAsync(server, ColorScheme.Dark, "/status", "#dcc-turnouts", "light-test");
        await Expect(page.Locator("body")).ToHaveCSSAsync("background-color", "rgb(244, 241, 250)");
    }

    [Test] // RF4
    public async Task Stop_and_occupied_keep_their_colours_in_dark() {
        await using var server = await ServerProcess.StartAsync();
        var throttle = await OpenAsync(server, ColorScheme.Dark, "/throttle", "button.dcc-pick-loco");
        await throttle.Locator("button.dcc-pick-loco").Filter(new() { HasTextRegex = new System.Text.RegularExpressions.Regex("^gp9 ") }).ClickAsync();
        await Expect(throttle.Locator(".dcc-heading button.dcc-stop-all")).ToHaveCSSAsync("background-color", "rgb(212, 47, 30)"); // R7b: no card block

        var status = await OpenAsync(server, ColorScheme.Dark, "/status", "#dcc-turnouts");
        await PostAsync(server, "/api/sim/blocks/A", """{"occupied":true}""");
        await Expect(status.Locator(".dcc-chip--occupied").First).ToHaveCSSAsync("border-top-color", "rgb(242, 178, 48)");
    }

    [Test] // RF5
    public async Task Radzen_surfaces_are_dark_too() {
        await using var server = await ServerProcess.StartAsync();
        var page = await OpenAsync(server, ColorScheme.Dark, "/accessories/turnouts/t1", ".dcc-form");
        await page.Locator(".rz-dropdown").First.ClickAsync();
        var list = page.Locator(".rz-dropdown-panel").Filter(new() { Visible = true }).First; // each dropdown has its own, hidden
        await Expect(list).ToBeVisibleAsync();
        await Expect(list).ToHaveCSSAsync("background-color", DarkPanel);

        var field = page.Locator(".rz-textbox").First;
        Assert.That(await field.EvaluateAsync<string>("e => getComputedStyle(e).color"), Is.EqualTo(DarkText), "field text is light");
    }

    [Test]
    public async Task The_plan_is_drawn_in_the_dark_palette() {
        await using var server = await ServerProcess.StartAsync();
        var page = await OpenAsync(server, ColorScheme.Dark, "/run", ".dcc-run-plan");
        // the SVG's colours are var() in presentation attributes: this is where a browser that ignored them would show
        // a known turnout's marker is the text colour with words in the panel's colour: light on dark here
        // R11: the concept's ring: the panel's colour, its number in the text colour
        await Expect(page.Locator(".dcc-turnout-number rect").First).ToHaveCSSAsync("fill", DarkPanel);
        await Expect(page.Locator(".dcc-turnout-number text").First).ToHaveCSSAsync("fill", DarkText);
    }

    private async Task<IPage> OpenAsync(ServerProcess server, ColorScheme scheme, string path, string ready, string style = "cobalt") {
        var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions {
            ViewportSize = new() { Width = 1400, Height = 900 }, ColorScheme = scheme
        });
        _contexts.Add(context);
        await context.AddInitScriptAsync($"localStorage.setItem('dcc.style', '{style}')");
        var page = await context.NewPageAsync();
        await page.GotoAsync(server.Url + path);
        await Expect(page.Locator(ready).First).ToBeVisibleAsync();
        return page;
    }

    private static Task<string> BodyBackgroundAsync(IPage page) =>
        page.EvaluateAsync<string>("() => getComputedStyle(document.body).backgroundColor");

    private static async Task PostAsync(ServerProcess server, string path, string json) {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        using var reply = await http.PostAsync(server.Url + path, new StringContent(json, Encoding.UTF8, "application/json"));
        Assert.That((int)reply.StatusCode, Is.InRange(200, 299), await reply.Content.ReadAsStringAsync());
    }
}
