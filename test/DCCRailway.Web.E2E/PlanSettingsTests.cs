using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;
using static DCCRailway.Web.E2E.SmokeTests;

namespace DCCRailway.Web.E2E;

/// <summary>
/// Plan settings in a real browser against a real dcc-server on the demo layout: the whole-layout drawing chosen and shown on
/// Status, a line's colour changed and the panels redrawn, numbers on the plan hidden, and the page on a phone.
/// </summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class PlanSettingsTests {
    private static readonly ViewportSize Phone = new() { Width = 390, Height = 844 };
    private readonly List<IBrowserContext> _contexts = [];

    [TearDown]
    public async Task CloseContextsAsync() {
        foreach (var context in _contexts) await context.DisposeAsync();
        _contexts.Clear();
    }

    [Test]
    public async Task A_whole_layout_chosen_in_plan_settings_shows_on_status() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/settings");
        await page.GetByRole(AriaRole.Link, new() { Name = "Plan", Exact = true }).ClickAsync();

        await page.GetByLabel("Whole-layout drawing").SelectOptionAsync("yard");
        await SaveDisplayAsync(page);

        await page.GotoAsync(server.Url + "/status");
        var whole = page.Locator("section.dcc-whole-layout");
        await Expect(whole.GetByRole(AriaRole.Heading, new() { Name = "Whole layout" })).ToBeVisibleAsync();
        await Expect(whole.Locator("svg.dcc-panel")).ToHaveAttributeAsync("aria-label", "Panel Yard");
        Directory.CreateDirectory(E2ERun.ScreenshotFolder);
        await Screenshot(page, "status-whole-layout.png");
        await whole.GetByRole(AriaRole.Link, new() { Name = "Open on Run trains" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Group, new() { Name = "Panels", Exact = true }).GetByRole(AriaRole.Button))
            .ToHaveTextAsync(["Yard", "Main line", "All panels"]);
    }

    [Test]
    public async Task A_line_colour_changed_redraws_the_panels() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/settings/plan");
        var row = page.Locator(".dcc-line-row").Filter(new() { HasText = "Main line" }).Filter(new() { HasText = "Changed from built in" });
        await row.GetByRole(AriaRole.Link).ClickAsync();

        await page.Locator(".dcc-colour-button").ClickAsync(); // the colour picker: a code typed in its box
        await page.GetByLabel("Colour code").FillAsync("#FF0000");
        await page.GetByLabel("Colour code").BlurAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await page.WaitForURLAsync(server.Url + "/settings/plan");

        await page.GotoAsync(server.Url + "/run?panel=main-line");
        await Expect(page.Locator(".dcc-panel-box svg.dcc-panel")).ToBeVisibleAsync();
        // A level line has no height, which Playwright counts as hidden: count the red legs instead.
        await Expect(page.Locator(".dcc-panel-box .dcc-panel-line-accent[stroke$=', #FF0000)']")).Not.ToHaveCountAsync(0); // R11: var(--dcc-plan-accent, #FF0000): the line's stripe, unless a metro style
    }

    [Test]
    public async Task Hiding_numbers_removes_the_labels() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/run?panel=main-line");
        await Expect(page.Locator(".dcc-panel-box .dcc-panel-label").First).ToBeVisibleAsync();
        await Screenshot(page, "panel-numbers.png");

        await page.GotoAsync(server.Url + "/settings/plan");
        await page.GetByLabel("Show numbers on the plan").SelectOptionAsync("false");
        await SaveDisplayAsync(page);

        await page.GotoAsync(server.Url + "/run?panel=main-line");
        await Expect(page.Locator(".dcc-panel-box svg.dcc-panel")).ToBeVisibleAsync();
        await Expect(page.Locator(".dcc-panel-box .dcc-panel-label")).ToHaveCountAsync(0);
    }

    [Test]
    public async Task Plan_settings_fits_a_phone() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync(Phone);
        await page.GotoAsync(server.Url + "/settings/plan");
        await Expect(page.Locator(".dcc-line-row").First).ToBeVisibleAsync();

        Assert.That(await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth"), Is.LessThanOrEqualTo(Phone.Width));
        foreach (var control in await page.Locator(".dcc-display-form select, .dcc-display-form input, .dcc-display-form button, .dcc-line-row a").AllAsync()) {
            var box = (await control.BoundingBoxAsync())!;
            Assert.That(box.Height, Is.GreaterThanOrEqualTo(44), $"{await control.GetAttributeAsync("id") ?? await control.TextContentAsync()} is {box.Height} high");
        }
        await Screenshot(page, "plan-settings-phone.png");
    }

    private static async Task SaveDisplayAsync(IPage page) {
        var form = page.Locator(".dcc-display-form");
        await form.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        try {
            await Expect(form.Locator(".dcc-form-saved")).ToHaveTextAsync("Saved.", new() { Timeout = 8000 });
        } catch (PlaywrightException) {
            TestContext.Out.WriteLine("FORM: " + await form.InnerTextAsync());
            throw;
        }
    }

    private async Task<IPage> NewPageAsync(ViewportSize? viewport = null) {
        var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = viewport ?? new ViewportSize { Width = 1280, Height = 800 } });
        _contexts.Add(context);
        return await context.NewPageAsync();
    }
}
