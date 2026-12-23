using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace DCCRailway.Web.E2E;

/// <summary>Setting up the demo's turntable "tt" (§10c): 18 steps, tracks at 1–6, 10–12 and 15–18, both ends lining up.</summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class TurntableStepsTests {
    private readonly List<IBrowserContext> _contexts = [];

    [TearDown]
    public async Task CloseContextsAsync() {
        foreach (var context in _contexts) await context.DisposeAsync();
        _contexts.Clear();
    }

    private async Task<IPage> EditAsync(ServerProcess server, int width = 1300, int height = 900) {
        var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = width, Height = height } });
        _contexts.Add(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync(server.Url + "/accessories/turntables/tt");
        await Expect(page.Locator("input.dcc-tt-ranges")).ToHaveValueAsync("1–6, 10–12, 15–18", new() { Timeout = 15_000 });
        return page;
    }

    private static async Task<int[]> SavedStepsAsync(ServerProcess server) {
        var tt = await Forms.GetAsync(server, "/api/turntables/tt");
        return tt.GetProperty("bays").EnumerateArray().Select(b => b.GetProperty("number").GetInt32()).ToArray();
    }

    [Test]
    public async Task Ranges_typed_on_the_page_are_saved() {
        await using var server = await ServerProcess.StartAsync();
        var page = await EditAsync(server);

        await page.Locator("input.dcc-tt-ranges").FillAsync("1-4, 6");
        await page.Locator("input.dcc-tt-ranges").PressAsync("Tab");
        await Expect(page.Locator("tr.dcc-bay")).ToHaveCountAsync(5);
        await Forms.SaveAsync(page, "/accessories/turntables");

        Assert.That(await SavedStepsAsync(server), Is.EqualTo(new[] { 1, 2, 3, 4, 6 }));
        Assert.That((await Forms.GetAsync(server, "/api/turntables/tt")).GetProperty("steps").GetInt32(), Is.EqualTo(18));
    }

    [Test]
    public async Task Clicking_a_step_on_the_circle_adds_its_track() {
        await using var server = await ServerProcess.StartAsync();
        var page = await EditAsync(server);
        var eight = page.Locator(".dcc-wheel-preview .dcc-wheel-bay[data-step='8']");
        await Expect(eight).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("dcc-wheel-bay--none"));

        await eight.ClickAsync();

        await Expect(page.Locator("input.dcc-tt-ranges")).ToHaveValueAsync("1–6, 8, 10–12, 15–18");
        await Forms.SaveAsync(page, "/accessories/turntables");
        Assert.That(await SavedStepsAsync(server), Does.Contain(8));
    }

    [Test]
    public async Task The_check_names_the_step_left_unjoined() {
        await using var server = await ServerProcess.StartAsync();
        var page = await EditAsync(server);

        await Expect(page.Locator(".dcc-tt-check h3")).ToHaveTextAsync("Check · 1 thing to fix");
        await Expect(page.Locator(".dcc-tt-check li")).ToHaveTextAsync("Step 11, Ash pit has a track but nothing is joined to it.");
        await SmokeTests.Screenshot(page, "turntable-steps.png");
    }

    [Test]
    public async Task The_turntable_page_fits_a_phone() {
        await using var server = await ServerProcess.StartAsync();
        var page = await EditAsync(server, 390, 844);

        await Forms.AssertFitsAPhoneAsync(page, 390, "the turntable page");
    }

    [Test]
    public async Task The_yard_panel_draws_the_turntable_with_its_stubs() {
        await using var server = await ServerProcess.StartAsync();
        await using var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new() { Width = 1300, Height = 900 } });
        var page = await context.NewPageAsync();
        await page.GotoAsync($"{server.Url}/run?panel=yard");

        var tt = page.Locator(".dcc-panel-box g.dcc-piece-turntable");
        await Expect(tt).ToHaveCountAsync(1, new() { Timeout = 15_000 });
        await Expect(tt.Locator("line.dcc-tt-stub")).ToHaveCountAsync(13);
        await Expect(tt.Locator("line.dcc-tt-stub--loose")).ToHaveCountAsync(1);
        await SmokeTests.Screenshot(page, "turntable-panel.png");
    }
}
