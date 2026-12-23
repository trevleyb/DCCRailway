using System.Text;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;
using static DCCRailway.Web.E2E.SmokeTests;

namespace DCCRailway.Web.E2E;

/// <summary>
/// The demo layout's two panels on Run trains, in a real browser against a real dcc-server on the simulator: a turnout thrown
/// from the panel, a route set, a block occupied and tagged, a link and the all-panels grid, and a phone-wide panel.
/// </summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class PanelTests {
    private static readonly ViewportSize Phone = new() { Width = 390, Height = 844 };

    private readonly List<IBrowserContext> _contexts = [];

    [TearDown]
    public async Task CloseContextsAsync() {
        foreach (var context in _contexts) await context.DisposeAsync();
        _contexts.Clear();
    }

    [Test]
    public async Task The_demo_panels_draw_and_a_turnout_on_a_panel_throws() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/run");

        var tabs = page.GetByRole(AriaRole.Group, new() { Name = "Panels", Exact = true }).GetByRole(AriaRole.Button);
        await Expect(tabs).ToHaveTextAsync(["Main line", "Yard", "All panels"]);
        var t1 = Piece(page, "Turnout t1, closed");
        await Expect(t1).ToBeVisibleAsync();

        await t1.ClickAsync();

        await Expect(Piece(page, "Turnout t1, thrown")).ToBeVisibleAsync();
        Directory.CreateDirectory(E2ERun.ScreenshotFolder);
        await Screenshot(page, "panel-main-line.png");
    }

    [Test]
    public async Task A_route_button_sets_the_route_and_its_turnouts_follow() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/run");
        await Expect(Piece(page, "Turnout t2, closed")).ToBeVisibleAsync();

        await Piece(page, "Route A-to-B, not set").ClickAsync();

        await Expect(Piece(page, "Route A-to-B, set")).ToBeVisibleAsync();
        await Expect(Piece(page, "Turnout t2, thrown")).ToBeVisibleAsync();
        await Expect(Piece(page, "Turnout t1, closed")).ToBeVisibleAsync();
        await Expect(page.Locator("[data-piece] .dcc-panel-route")).ToHaveCountAsync(0); // the turnouts show the path; nothing is recoloured
    }

    [Test]
    public async Task An_occupied_block_and_a_train_tag_show_on_the_panel() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/run");
        await Expect(Piece(page, "Block B, free").First).ToBeVisibleAsync();

        await PostAsync(server, "/api/sim/blocks/B", """{"occupied":true}""");
        await Expect(Piece(page, "Block B, occupied").First).ToBeVisibleAsync();

        await Piece(page, "Block B, occupied").First.ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Tag a train in block B" }).ClickAsync(); // a tap shows the path first
        var form = page.GetByRole(AriaRole.Dialog, new() { Name = "Block B" });
        await Expect(form).ToContainTextAsync("occupied");
        await form.GetByLabel("Train tag").FillAsync("4472");
        await form.GetByRole(AriaRole.Button, new() { Name = "Set tag" }).ClickAsync();

        await Expect(form).ToHaveCountAsync(0);
        await Expect(Piece(page, "Block B, occupied, train 4472").First).ToBeVisibleAsync();
        await Expect(page.Locator(".dcc-panel-tag")).ToHaveTextAsync("4472");
    }

    [Test]
    public async Task The_link_and_all_panels_move_between_panels() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/run");

        await Piece(page, "Go to panel Yard").ClickAsync();
        await Expect(page.GetByRole(AriaRole.Group, new() { Name = "Panel Yard", Exact = true })).ToBeVisibleAsync();
        await Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex(@"/run\?panel=yard$"));
        await Expect(page.Locator(".dcc-panel-box [stroke-dasharray]:not(.dcc-tt-stub)")).ToHaveCountAsync(5); // block E is hidden track: five pieces, one dashed path each
        await Expect(page.Locator(".dcc-panel-box .dcc-tt-stub--loose")).ToHaveCountAsync(1); // the turntable's Ash pit joins nothing
        await Expect(Piece(page, "Button Yard lead, on")).ToBeVisibleAsync();  // t2 is closed: its whenOn

        await page.GetByRole(AriaRole.Button, new() { Name = "All panels", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Open panel Main line" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Group, new() { Name = "Panel Main line", Exact = true })).ToBeVisibleAsync();

        await page.GoBackAsync();
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Open panel Yard" })).ToBeVisibleAsync();
    }

    [Test]
    public async Task At_phone_width_the_panel_scrolls_in_its_box_and_targets_are_44px() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync(Phone);
        await page.GotoAsync(server.Url + "/run");
        await Expect(Piece(page, "Turnout t1, closed")).ToBeVisibleAsync();

        Assert.That(await page.EvaluateAsync<int>("document.documentElement.scrollWidth"), Is.LessThanOrEqualTo(390), "the page does not scroll sideways");
        var box = page.Locator(".dcc-panel-box");
        Assert.That(await box.EvaluateAsync<int>("b => b.scrollWidth"), Is.GreaterThan(await box.EvaluateAsync<int>("b => b.clientWidth")),
            "the 12-column panel scrolls inside its own box");
        foreach (var name in new[] { "Turnout t1, closed", "Turnout t2, closed", "Route A-to-B, not set" }) {
            var bounds = await Piece(page, name).Locator(".dcc-panel-hit").BoundingBoxAsync();
            Assert.That(bounds, Is.Not.Null, name);
            Assert.Multiple(() => {
                Assert.That(bounds!.Width, Is.GreaterThanOrEqualTo(44), name);
                Assert.That(bounds.Height, Is.GreaterThanOrEqualTo(44), name);
            });
        }
        foreach (var tab in await page.GetByRole(AriaRole.Group, new() { Name = "Panels", Exact = true }).GetByRole(AriaRole.Button).AllAsync()) {
            Assert.That((await tab.BoundingBoxAsync())!.Height, Is.GreaterThanOrEqualTo(44));
        }
        Directory.CreateDirectory(E2ERun.ScreenshotFolder);
        await Screenshot(page, "panel-phone.png");
    }

    [Test]
    public async Task Space_on_a_focused_turnout_throws_it_and_does_not_scroll_the_page() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync(Phone); // the page is taller than the screen, so Space could scroll it
        await page.GotoAsync(server.Url + "/run");
        var t1 = Piece(page, "Turnout t1, closed");
        await Expect(t1).ToBeVisibleAsync();

        await t1.FocusAsync();
        var before = await page.EvaluateAsync<double>("window.scrollY");
        await page.Keyboard.PressAsync(" ");

        await Expect(Piece(page, "Turnout t1, thrown")).ToBeVisibleAsync();
        Assert.That(await page.EvaluateAsync<double>("window.scrollY"), Is.EqualTo(before), "Space did not scroll the page");
    }

    [Test]
    public async Task In_full_screen_on_a_phone_tap_targets_stay_44px_and_a_wide_panel_scrolls() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync(Phone);
        await page.GotoAsync(server.Url + "/run");
        await Expect(Piece(page, "Turnout t1, closed")).ToBeVisibleAsync();

        await page.GetByRole(AriaRole.Button, new() { Name = "Full screen" }).ClickAsync();
        await Expect(page.Locator(".dcc-deck--full")).ToBeVisibleAsync();

        foreach (var name in new[] { "Turnout t1, closed", "Route A-to-B, not set" }) {
            var bounds = await Piece(page, name).Locator(".dcc-panel-hit").BoundingBoxAsync();
            Assert.That(bounds, Is.Not.Null, name);
            Assert.That(Math.Min(bounds!.Width, bounds.Height), Is.GreaterThanOrEqualTo(44), name);
        }
        var box = page.Locator(".dcc-panel-box");
        Assert.That(await box.EvaluateAsync<int>("b => b.scrollWidth"), Is.GreaterThan(await box.EvaluateAsync<int>("b => b.clientWidth")));
        Assert.That(await page.EvaluateAsync<int>("document.documentElement.scrollWidth"), Is.LessThanOrEqualTo(390));
        Directory.CreateDirectory(E2ERun.ScreenshotFolder);
        await Screenshot(page, "panel-phone-full-screen.png");
    }

    private static ILocator Piece(IPage page, string name) => page.GetByRole(AriaRole.Button, new() { Name = name, Exact = true });

    private async Task<IPage> NewPageAsync(ViewportSize? viewport = null) {
        var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = viewport ?? new ViewportSize { Width = 1280, Height = 800 } });
        _contexts.Add(context);
        return await context.NewPageAsync();
    }

    private static async Task PostAsync(ServerProcess server, string path, string json) {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        using var reply = await http.PostAsync(server.Url + path, new StringContent(json, Encoding.UTF8, "application/json"));
        Assert.That(reply.IsSuccessStatusCode, Is.True, $"POST {path} answered {(int)reply.StatusCode}: {await reply.Content.ReadAsStringAsync()}");
    }
}
