using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;
using static DCCRailway.Web.E2E.SmokeTests;

namespace DCCRailway.Web.E2E;

/// <summary>
/// The panel editor in a real browser against a real dcc-server on the demo layout: a panel drawn by dragging, its turnout set,
/// saved and then run on Run trains; a save the server refuses; undo and redo; and the editor on a phone.
/// </summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class PanelEditorTests {
    private static readonly ViewportSize Phone = new() { Width = 390, Height = 844 };
    private const int Px = 40; // a cell on the editor's sheet

    private readonly List<IBrowserContext> _contexts = [];

    [TearDown]
    public async Task CloseContextsAsync() {
        foreach (var context in _contexts) await context.DisposeAsync();
        _contexts.Clear();
    }

    [Test]
    public async Task A_new_panel_drawn_in_the_browser_runs_on_Run_trains() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/settings/panels");
        await page.GetByRole(AriaRole.Link, new() { Name = "Add a panel" }).ClickAsync();
        await page.GetByLabel("Id", new() { Exact = true }).FillAsync("test-loop");
        await page.GetByLabel("Columns", new() { Exact = true }).FillAsync("8");
        await page.GetByLabel("Columns", new() { Exact = true }).BlurAsync();
        await page.GetByLabel("Rows", new() { Exact = true }).FillAsync("4");
        await page.GetByLabel("Rows", new() { Exact = true }).BlurAsync();
        await Expect(page.Locator(".dcc-editor-sheet")).ToHaveAttributeAsync("style", new System.Text.RegularExpressions.Regex("width: 320px; height: 160px"));

        await Tool(page, "Draw track");
        await page.GetByLabel("Line for new track").SelectOptionAsync("main-1");
        await DragAsync(page, (0, 1), (6, 1));
        await DragAsync(page, (3, 1), (4, 0), (6, 0));
        await Expect(page.Locator(".dcc-editor-art [data-piece]")).ToHaveCountAsync(7 + 3);

        await Tool(page, "Select and move");
        await DragAsync(page, (3, 1));
        await Expect(page.Locator(".dcc-piece-fields h2")).ToHaveTextAsync("Left turnout");
        await Expect(page.Locator(".dcc-pe-cell")).ToContainTextAsync("Cell 3, 1");
        await page.Locator(".dcc-piece-fields").GetByLabel("Turnout", new() { Exact = true }).SelectOptionAsync("t1");
        Directory.CreateDirectory(E2ERun.ScreenshotFolder);
        await Screenshot(page, "panel-editor.png");
        await Expect(page.Locator(".dcc-autosave")).ToHaveTextAsync("Every change is saved as you make it");
        await page.GetByRole(AriaRole.Button, new() { Name = "Done" }).ClickAsync();
        await page.WaitForURLAsync(server.Url + "/settings/panels");

        await page.GotoAsync(server.Url + "/run?panel=test-loop");
        var t1 = page.Locator(".dcc-panel-box").GetByRole(AriaRole.Button, new() { Name = "Turnout t1, closed", Exact = true });
        await Expect(t1).ToBeVisibleAsync();
        await t1.ClickAsync();
        await Expect(page.Locator(".dcc-panel-box").GetByRole(AriaRole.Button, new() { Name = "Turnout t1, thrown", Exact = true })).ToBeVisibleAsync();
    }

    [Test]
    public async Task A_refused_save_shows_the_servers_words() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/add/panels");
        await page.GetByLabel("Id", new() { Exact = true }).FillAsync("main-line"); // saved as typed: that id is taken

        var checker = page.Locator(".dcc-checker");
        await Expect(checker).ToBeVisibleAsync();
        await Expect(checker).ToContainTextAsync("main-line");
        Assert.That(page.Url, Does.EndWith("/add/panels"), "the page stays, with the drawing");
    }

    [Test]
    public async Task Undo_and_redo_in_the_browser() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/add/panels");
        var drawn = page.Locator(".dcc-editor-art [data-piece]");
        await Tool(page, "Draw track");

        await DragAsync(page, (1, 2), (5, 2));
        await Expect(drawn).ToHaveCountAsync(5);
        await page.GetByRole(AriaRole.Button, new() { Name = "Undo" }).ClickAsync();
        await Expect(drawn).ToHaveCountAsync(0);
        await page.GetByRole(AriaRole.Button, new() { Name = "Redo" }).ClickAsync();
        await Expect(drawn).ToHaveCountAsync(5);
    }

    [Test]
    public async Task At_phone_width_the_editor_fits_and_its_tools_are_44px() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync(Phone);
        await page.GotoAsync(server.Url + "/panels/main-line");
        await Expect(page.Locator(".dcc-editor-art [data-piece]").First).ToBeVisibleAsync();

        var pageWidth = await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth");
        Assert.That(pageWidth, Is.LessThanOrEqualTo(Phone.Width), "the page does not scroll sideways");
        var canvas = page.Locator(".dcc-editor-canvas");
        var scrolls = await canvas.EvaluateAsync<bool>("c => c.scrollWidth > c.clientWidth");
        Assert.That(scrolls, Is.True, "a panel wider than the phone scrolls inside its box");
        foreach (var tool in await page.Locator("[role=toolbar] button").AllAsync()) {
            var box = (await tool.BoundingBoxAsync())!;
            var name = await tool.TextContentAsync();
            Assert.That(box.Width, Is.GreaterThanOrEqualTo(44), $"{name} is {box.Width} wide");
            Assert.That(box.Height, Is.GreaterThanOrEqualTo(44), $"{name} is {box.Height} high");
        }
        var layer = page.Locator(".dcc-editor-pointer");
        Assert.That(await layer.EvaluateAsync<string>("l => getComputedStyle(l).touchAction"), Is.EqualTo("pan-x pan-y"),
            "with Select a finger scrolls the drawing");
        await Tool(page, "Draw track");
        Assert.That(await layer.EvaluateAsync<string>("l => getComputedStyle(l).touchAction"), Is.EqualTo("none"), "with Track a finger draws");
        await Tool(page, "Select and move");
        await Screenshot(page, "panel-editor-phone.png");
    }

    [Test]
    public async Task Dragging_a_piece_from_the_palette_places_it() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/panels/main-line");
        var drawn = page.Locator(".dcc-editor-art [data-piece]");
        await Expect(drawn.First).ToBeVisibleAsync();
        var before = await drawn.CountAsync();

        await page.Locator(".dcc-pe-item[data-key='piece:tree']").DragToAsync(page.Locator(".dcc-editor-pointer"),
            new() { TargetPosition = new() { X = 20, Y = 20 } });

        await Expect(drawn).ToHaveCountAsync(before + 1);
        await Expect(page.Locator(".dcc-piece-fields h2")).ToHaveTextAsync("Tree");
        await Expect(page.Locator(".dcc-pe-cell")).ToContainTextAsync("Cell 0, 0");
        await Expect(page.Locator(".dcc-autosave")).ToHaveTextAsync("Every change is saved as you make it");
        Directory.CreateDirectory(E2ERun.ScreenshotFolder);
        await Screenshot(page, "panel-editor-picked.png");
    }

    // ---- helpers

    private static Task Tool(IPage page, string name) =>
        page.GetByRole(AriaRole.Toolbar, new() { Name = "Tools" }).GetByRole(AriaRole.Button, new() { Name = name, Exact = true }).ClickAsync();

    /// <summary>A press at the first cell's middle, a drag through the others (in small steps) and a lift at the last.</summary>
    private static async Task DragAsync(IPage page, params (int Col, int Row)[] cells) {
        var layer = page.Locator(".dcc-editor-pointer");
        await layer.ScrollIntoViewIfNeededAsync();
        var box = (await layer.BoundingBoxAsync())!;
        (float X, float Y) At((int Col, int Row) c) => (box.X + c.Col * Px + Px / 2f, box.Y + c.Row * Px + Px / 2f);
        var (x, y) = At(cells[0]);
        await page.Mouse.MoveAsync(x, y);
        await page.Mouse.DownAsync();
        foreach (var cell in cells.Skip(1)) {
            (x, y) = At(cell);
            await page.Mouse.MoveAsync(x, y, new() { Steps = 8 });
        }
        await page.Mouse.UpAsync();
    }

    private async Task<IPage> NewPageAsync(ViewportSize? viewport = null) {
        var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = viewport ?? new ViewportSize { Width = 1280, Height = 800 } });
        _contexts.Add(context);
        return await context.NewPageAsync();
    }
}
