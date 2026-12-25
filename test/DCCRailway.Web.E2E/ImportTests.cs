using System.IO.Compression;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace DCCRailway.Web.E2E;

/// <summary>
/// Phase 3's "Ends with": ChelseaAndBalmain.json imported through the web app, without the 24 turnouts named Yard Signal, and
/// the Status board showing the rest by area; the same file again proposes only what was left out. And a backup downloaded from
/// Settings is the config folder as a zip.
/// </summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class ImportTests {
    private static readonly string Fixture = Path.Combine(TestContext.CurrentContext.TestDirectory, "fixtures", "ChelseaAndBalmain.json");
    private static readonly string JmriPanel = Path.Combine(TestContext.CurrentContext.TestDirectory, "fixtures", "jmri-panel.xml");

    /// <summary>The turnouts the board must show under each area of Trevor's layout.</summary>
    private static readonly (string Area, int Count)[] TurnoutAreas = [
        ("Chelsea Yard", 20), ("Chelsea Roundhouse", 14), ("New Richmond", 10), ("Chelsea Junction", 9), ("Beaconsville", 8), ("Shorthills", 6)
    ];

    private readonly List<IBrowserContext> _contexts = [];

    [TearDown]
    public async Task CloseContextsAsync() {
        foreach (var context in _contexts) await context.DisposeAsync();
        _contexts.Clear();
    }

    [Test]
    public async Task Importing_ChelseaAndBalmain_shows_its_turnouts_by_area_on_the_status_board() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/settings/backup");
        await page.GetByRole(AriaRole.Link, new() { Name = "Import a file", Exact = true }).ClickAsync();
        await Expect(page).ToHaveURLAsync(new Regex("/settings/import$"));

        await page.GetByLabel("Connection for what it adds", new() { Exact = true }).SelectOptionAsync("sim");
        await page.GetByLabel("Choose a file", new() { Exact = true }).SetInputFilesAsync(Fixture);

        await Expect(page.Locator(".dcc-import-summary")).ToHaveTextAsync(
            "ChelseaAndBalmain.json: 208 to add or change, 0 already the same, 140 cannot be imported.", new() { Timeout = 30_000 });
        await page.Locator(".dcc-import-notes button").ClickAsync(); // the notes start folded away
        var lamps = page.Locator(".dcc-import-notices li").Filter(new() { HasText = "24 turnouts named Yard Signal look like signal lamps" });
        await lamps.GetByRole(AriaRole.Button, new() { Name = "Leave these out", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Import 184 items", Exact = true }).ClickAsync();

        await Expect(page).ToHaveURLAsync(new Regex("/status$"), new() { Timeout = 30_000 });
        foreach (var (area, count) in TurnoutAreas) await Expect(Turnouts(AreaGroup(page, "Turnouts", area))).ToHaveCountAsync(count);
        await Expect(AreaGroup(page, "Turnouts", "Yard Signal")).ToHaveCountAsync(0);

        await page.GotoAsync(server.Url + "/settings/import");
        await page.GetByLabel("Connection for what it adds", new() { Exact = true }).SelectOptionAsync("sim");
        await page.GetByLabel("Choose a file", new() { Exact = true }).SetInputFilesAsync(Fixture);

        await Expect(page.Locator(".dcc-import-summary")).ToHaveTextAsync(
            "ChelseaAndBalmain.json: 24 to add or change, 184 already the same, 140 cannot be imported.", new() { Timeout = 30_000 });
    }

    [Test]
    public async Task Importing_a_jmri_panel_file_adds_its_drawing_to_run_trains() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/settings/backup");
        await page.GetByRole(AriaRole.Link, new() { Name = "Import a file", Exact = true }).ClickAsync();

        await page.GetByLabel("What the file is", new() { Exact = true }).SelectOptionAsync("jmri-panel");
        await page.GetByLabel("Connection for what it adds", new() { Exact = true }).SelectOptionAsync("sim");
        await page.GetByLabel("Choose a file", new() { Exact = true }).SetInputFilesAsync(JmriPanel);

        await Expect(page.Locator(".dcc-import-summary")).ToHaveTextAsync(new Regex("^jmri-panel\\.xml: "), new() { Timeout = 30_000 });
        await page.Locator(".dcc-import-notes button").ClickAsync(); // the notes start folded away
        await Expect(page.Locator(".dcc-import-notices li").Filter(new() { HasText = "is the whole layout: choose it as the whole-layout drawing in Plan settings" }))
            .ToHaveCountAsync(1);
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new Regex("^Import \\d+ items$") }).ClickAsync();
        await Expect(page).ToHaveURLAsync(new Regex("/status$"), new() { Timeout = 30_000 });

        await page.GotoAsync(server.Url + "/run");
        await page.GetByRole(AriaRole.Group, new() { Name = "Panels", Exact = true })
            .GetByRole(AriaRole.Button, new() { Name = "Chelsea and Balmain Railroad", Exact = true }).ClickAsync();
        var panel = page.GetByRole(AriaRole.Group, new() { Name = "Panel Chelsea and Balmain Railroad", Exact = true });
        await Expect(panel).ToBeVisibleAsync();
        var turnouts = panel.GetByRole(AriaRole.Button, new() { NameRegex = new Regex("^Turnout (?!button)") });
        await Expect(turnouts.First).ToBeVisibleAsync();
        Assert.That(await turnouts.CountAsync(), Is.GreaterThan(50));
        Directory.CreateDirectory(E2ERun.ScreenshotFolder);
        await page.ScreenshotAsync(new() { Path = Path.Combine(E2ERun.ScreenshotFolder, "jmri-panel-import.png"), FullPage = true });
    }

    [Test]
    public async Task A_backup_downloads_the_layout_as_a_zip() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/settings/backup");
        var button = page.GetByRole(AriaRole.Button, new() { Name = "Download a backup", Exact = true });
        await Expect(button).ToBeEnabledAsync();

        var download = await page.RunAndWaitForDownloadAsync(() => button.ClickAsync());

        Assert.That(download.SuggestedFilename, Does.Match(@"^layout-\d{8}-\d{4}\.zip$"));
        var path = Path.Combine(E2ERun.Output.Folder, "downloads", Guid.NewGuid().ToString("N") + ".zip");
        await download.SaveAsAsync(path);
        using var zip = ZipFile.OpenRead(path);
        Assert.That(zip.Entries.Select(e => e.FullName), Is.SupersetOf(new[] { "railway.json", "turnouts.json" }));
    }

    private async Task<IPage> NewPageAsync() {
        var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 1280, Height = 800 } });
        _contexts.Add(context);
        return await context.NewPageAsync();
    }

    /// <summary>The group under a section's area heading (an h3), as <see cref="StatusBoardTests"/> finds it.</summary>
    private static ILocator AreaGroup(IPage page, string section, string area) =>
        page.GetByRole(AriaRole.Region, new() { Name = section, Exact = true }).Locator(".dcc-area-group")
            .Filter(new() { Has = page.GetByRole(AriaRole.Heading, new() { NameRegex = new System.Text.RegularExpressions.Regex("^" + System.Text.RegularExpressions.Regex.Escape(area) + @"(, \d+)?$"), Level = 3 }) });

    /// <summary>Every turnout chip in <paramref name="scope"/>, by its accessible name: "Turnout", the id, then its name or state.</summary>
    private static ILocator Turnouts(ILocator scope) => scope.GetByRole(AriaRole.Button, new() { NameRegex = new Regex(@"^Turnout \S+[ ,]") });
}
