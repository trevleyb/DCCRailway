using System.Text.Json.Nodes;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace DCCRailway.Web.E2E;

/// <summary>
/// R7b: the throttle looks and acts as the prototype's (§1c, §5, §5b): a 290 px card with ⚙ and ⤢, function keys in pages of 8
/// that › turns, full screen filling the window with Stop all in its corner, and the card fitting a phone.
/// </summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class ThrottleLookTests {
    private static readonly ViewportSize Wide = new() { Width = 1300, Height = 900 };
    private static readonly ViewportSize Phone = new() { Width = 390, Height = 844 };
    private static readonly string Demo = Path.Combine(E2ERun.RepositoryRoot, "samples", "layout-demo");

    private readonly List<IBrowserContext> _contexts = [];

    [TearDown]
    public async Task CloseContextsAsync() {
        foreach (var context in _contexts) await context.DisposeAsync();
        _contexts.Clear();
    }

    [Test]
    public async Task The_card_is_290_wide_with_setup_and_full_screen() {
        await using var server = await ServerProcess.StartAsync();
        var page = await ThrottleAsync(server, Wide, "gp9");

        var card = await page.Locator("section.dcc-throttle").BoundingBoxAsync();
        Assert.That(card!.Width, Is.EqualTo(290).Within(0.5));
        await Expect(page.Locator(".dcc-throttle-head .dcc-badge")).ToHaveTextAsync("4204");
        await Expect(page.Locator("select.dcc-look")).ToBeHiddenAsync();

        await page.Locator("button.dcc-throttle-setup").ClickAsync();

        await Expect(page.Locator("select.dcc-look")).ToBeVisibleAsync();
        await Expect(page.Locator("button.dcc-throttle-full")).ToBeVisibleAsync();
        await SmokeTests.Screenshot(page, "throttle-card.png");
    }

    [Test]
    public async Task Next_turns_the_page_of_keys() {
        await using var server = await ServerProcess.StartAsync(layoutFrom: WriteManyKeys());
        var page = await ThrottleAsync(server, Wide, "gp9");
        var title = page.Locator(".dcc-fpage-title");
        await Expect(title).ToHaveTextAsync("F0–F7");
        await Expect(page.Locator(".dcc-fpage-keys .dcc-fn:not(.dcc-fn--empty)")).ToHaveCountAsync(8);

        await page.GetByRole(AriaRole.Button, new() { Name = "Next functions" }).ClickAsync();

        await Expect(title).ToHaveTextAsync("F8–F12");
        await Expect(page.Locator(".dcc-fpage-keys .dcc-fn[title^='F8 ']")).ToBeVisibleAsync();
        await Expect(page.Locator(".dcc-dots i.on")).ToHaveCountAsync(1);
    }

    [Test]
    public async Task Full_screen_fills_the_window_and_leaves() {
        await using var server = await ServerProcess.StartAsync();
        var page = await ThrottleAsync(server, Phone, "gp9");

        await page.Locator("button.dcc-throttle-full").ClickAsync();

        var card = page.Locator("section.dcc-throttle.dcc-throttle--full");
        await Expect(card).ToBeVisibleAsync();
        var box = await card.BoundingBoxAsync();
        Assert.Multiple(() => {
            Assert.That(box!.X, Is.EqualTo(0).Within(0.5));
            Assert.That(box.Y, Is.EqualTo(0).Within(0.5));
            Assert.That(box.Width, Is.EqualTo(Phone.Width).Within(0.5));
            Assert.That(box.Height, Is.EqualTo(Phone.Height).Within(0.5));
        });
        await Expect(card.Locator(".dcc-throttle-head button.dcc-stop-all")).ToBeVisibleAsync();
        await Expect(page.Locator("input.dcc-lever")).ToBeInViewportAsync();
        await SmokeTests.Screenshot(page, "throttle-full.png");

        await page.Keyboard.PressAsync("Escape");

        await Expect(page.Locator("section.dcc-throttle.dcc-throttle--full")).ToHaveCountAsync(0);
        await Expect(page.Locator("button.dcc-throttle-full")).ToHaveAttributeAsync("aria-label", "Full screen");
    }

    [Test]
    public async Task The_card_fits_a_phone() {
        await using var server = await ServerProcess.StartAsync();
        var page = await ThrottleAsync(server, Phone, "gp9");

        var card = await page.Locator("section.dcc-throttle").BoundingBoxAsync();
        Assert.That(card!.X + card.Width, Is.LessThanOrEqualTo(Phone.Width));
        Assert.That(await page.EvaluateAsync<int>("document.documentElement.scrollWidth"), Is.LessThanOrEqualTo(Phone.Width), "nothing sideways");
        Assert.That(await LayoutRules.CheckAsync(page), Is.Empty);
        await Forms.AssertFitsAPhoneAsync(page, Phone.Width, "/throttle");
        foreach (var target in new[] { "button.dcc-change-loco", "button.dcc-throttle-setup", "button.dcc-throttle-full", "input.dcc-lever" }) {
            var box = await page.Locator(target).BoundingBoxAsync();
            Assert.That(box!.Height, Is.GreaterThanOrEqualTo(44), target + " is a thumb's height on a phone (review I4)");
        }
    }

    [Test]
    public async Task The_driver_page_has_the_driver_bar() {
        await using var server = await ServerProcess.StartAsync(throttle: true);
        var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = Phone });
        _contexts.Add(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync(server.ThrottleUrl!);

        await Expect(page.Locator(".dcc-heading .dcc-stop-all")).ToBeVisibleAsync();
        await Expect(page.Locator(".dcc-heading .dcc-heading-layout")).Not.ToBeEmptyAsync();
        await Expect(page.Locator(".dcc-heading .dcc-switcher")).ToHaveCountAsync(0);
        await Expect(page.Locator(".dcc-side")).ToHaveCountAsync(0);
        await page.Locator("button.dcc-pick-loco").First.ClickAsync();
        await Expect(page.Locator("input.dcc-lever")).ToBeEnabledAsync();
        await Forms.AssertFitsAPhoneAsync(page, Phone.Width, "/drive");
    }

    [Test] // review I3: a token-guarded throttle port on a phone still offers Sign out in the driver bar
    public async Task A_phone_driver_can_sign_out() {
        await using var server = await ServerProcess.StartAsync(throttle: true, throttleToken: "drive-me");
        var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = Phone });
        _contexts.Add(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync(server.ThrottleUrl! + "#token=drive-me");

        await Expect(page.Locator(".dcc-heading button.dcc-sign-out")).ToBeVisibleAsync();
    }

    private async Task<IPage> ThrottleAsync(ServerProcess server, ViewportSize size, string loco) {
        var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = size });
        _contexts.Add(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync(server.Url + "/throttle");
        await page.Locator("button.dcc-pick-loco").Filter(new() { HasTextRegex = new System.Text.RegularExpressions.Regex("^" + loco + " ") }).ClickAsync();
        await Expect(page.Locator(".dcc-throttle-loco")).ToContainTextAsync(loco);
        await Expect(page.Locator("input.dcc-lever")).ToBeEnabledAsync();
        return page;
    }

    /// <summary>The demo with the GP9 given F0 to F12, so its keys take two pages.</summary>
    private static string WriteManyKeys() {
        var folder = Path.Combine(E2ERun.Output.Folder, "layouts", "many-keys-" + Guid.NewGuid().ToString("N")[..6]);
        Copy(Demo, folder);
        var path = Path.Combine(folder, "locos.json");
        var root = JsonNode.Parse(File.ReadAllText(path))!;
        var gp9 = root["items"]!.AsArray().First(l => (string?)l!["id"] == "gp9")!;
        var keys = new JsonArray();
        for (var n = 0; n <= 12; n++)
            keys.Add(new JsonObject { ["number"] = n, ["label"] = n switch { 0 => "Headlight", 1 => "Bell", 2 => "Horn", _ => $"Sound {n}" }, ["momentary"] = n == 2 });
        gp9["functions"] = keys;
        File.WriteAllText(path, root.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        return folder;

        static void Copy(string from, string to) {
            Directory.CreateDirectory(to);
            foreach (var file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
            foreach (var dir in Directory.GetDirectories(from)) Copy(dir, Path.Combine(to, Path.GetFileName(dir)));
        }
    }
}
