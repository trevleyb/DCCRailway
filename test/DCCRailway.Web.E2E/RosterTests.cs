using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;
using static DCCRailway.Web.E2E.Forms;

namespace DCCRailway.Web.E2E;

/// <summary>The roster against a real dcc-server: a loco's picture kept by the server, and the list narrowed by search and tag.</summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class RosterTests {
    /// <summary>A 1 × 1 PNG.</summary>
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    private readonly List<IBrowserContext> _contexts = [];

    [TearDown]
    public async Task CloseContextsAsync() {
        foreach (var context in _contexts) await context.DisposeAsync();
        _contexts.Clear();
    }

    [Test]
    public async Task A_picture_uploaded_on_the_loco_page_shows_after_a_reload() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/roster/gp9");
        await Expect(page.GetByText("No picture")).ToBeVisibleAsync();

        await page.Locator("input[type=file]").SetInputFilesAsync(new FilePayload { Name = "gp9.png", MimeType = "image/png", Buffer = Png });

        await Expect(page.Locator("img.dcc-loco-picture")).ToBeVisibleAsync();
        await page.ReloadAsync();
        await Expect(page.Locator("img.dcc-loco-picture")).ToBeVisibleAsync();
        Assert.That(await page.Locator("img.dcc-loco-picture").GetAttributeAsync("src"), Does.StartWith("data:image/png;base64,"));
        var loco = await GetAsync(server, "/api/locos/gp9");
        Assert.That(loco.GetProperty("image").GetString(), Does.StartWith("images/locos/"));
    }

    [Test]
    public async Task Search_and_tag_narrow_the_roster() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/roster/gp9");
        var form = page.Locator(".dcc-form");
        await Expect(form.GetByLabel("Id", new() { Exact = true })).ToHaveValueAsync("gp9");
        await form.GetByLabel("Add a tag", new() { Exact = true }).FillAsync("diesel");
        await form.GetByLabel("Add a tag", new() { Exact = true }).PressAsync("Enter");
        await Expect(form.GetByRole(AriaRole.Button, new() { Name = "Remove tag diesel" })).ToBeVisibleAsync();
        await SaveAsync(page, "/roster");
        var rows = page.Locator("table.dcc-list[data-kind=roster] tbody tr[data-id]");
        await Expect(rows).ToHaveCountAsync(2);
        Assert.That(await rows.EvaluateAllAsync<string[]>("rs => rs.map(r => r.dataset.id)"), Is.EqualTo(new[] { "gp9", "switcher" }));

        await page.Locator(".dcc-list-filter > a").Filter(new() { HasTextString = "diesel" }).First.ClickAsync();

        await Expect(rows).ToHaveCountAsync(1);
        await Expect(rows.First).ToHaveAttributeAsync("data-id", "gp9");
        await Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("tag=diesel"));

        await page.Locator(".dcc-list-filter > a").Filter(new() { HasTextString = "All" }).First.ClickAsync();
        await page.GetByLabel("Name, number or address", new() { Exact = true }).FillAsync("switch");

        await Expect(rows).ToHaveCountAsync(1);
        await Expect(rows.First).ToHaveAttributeAsync("data-id", "switcher");
    }

    private async Task<IPage> NewPageAsync() {
        var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 1280, Height = 900 } });
        _contexts.Add(context);
        return await context.NewPageAsync();
    }
}
