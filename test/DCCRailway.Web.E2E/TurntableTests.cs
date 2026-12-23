using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace DCCRailway.Web.E2E;

/// <summary>The demo layout's turntable "tt" (18 steps, 13 with a track, on the simulator), turned from the Status board.</summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class TurntableTests {
    private readonly List<IBrowserContext> _contexts = [];

    [TearDown]
    public async Task CloseContextsAsync() {
        foreach (var context in _contexts) await context.DisposeAsync();
        _contexts.Clear();
    }

    private async Task<IPage> OpenAsync(ServerProcess server, int width, int height) {
        var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = width, Height = height } });
        _contexts.Add(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync(server.Url + "/status");
        await Expect(page.Locator("#dcc-turntables .dcc-wheel-bay").First).ToBeEnabledAsync(new() { Timeout = 15_000 });
        return page;
    }

    [Test]
    public async Task The_wheel_turns_on_the_status_board() {
        await using var server = await ServerProcess.StartAsync();
        var page = await OpenAsync(server, 1280, 900);
        var wheel = page.Locator("#dcc-turntables .dcc-wheel").First;
        await Expect(wheel.Locator(".dcc-wheel-words")).ToHaveTextAsync("Position not known");

        await wheel.Locator(".dcc-wheel-bay[data-bay='4']").ClickAsync();

        await Expect(wheel.Locator(".dcc-wheel-words")).ToHaveTextAsync(new System.Text.RegularExpressions.Regex("^At step 4"), new() { Timeout = 10_000 });
        await Expect(wheel.Locator(".dcc-wheel-bay[data-bay='4']")).ToHaveAttributeAsync("aria-pressed", "true");
    }

    [Test]
    public async Task Bays_are_big_enough_to_tap_on_a_phone() {
        await using var server = await ServerProcess.StartAsync();
        var page = await OpenAsync(server, 390, 844);

        var bays = page.Locator("#dcc-turntables .dcc-wheel-bay");
        var count = await bays.CountAsync();
        Assert.That(count, Is.EqualTo(13));
        var boxes = new List<LocatorBoundingBoxResult>();
        for (var i = 0; i < count; i++) boxes.Add((await bays.Nth(i).BoundingBoxAsync())!);
        Assert.That(boxes.All(b => b.Width >= 44 && b.Height >= 44), Is.True, string.Join(", ", boxes.Select(b => $"{b.Width}×{b.Height}")));
        for (var i = 0; i < count; i++)
            for (var j = i + 1; j < count; j++) {
                // The bays are round: two overlap when their centres are closer than a bay is across.
                var (a, b) = (boxes[i], boxes[j]);
                var apart = Math.Sqrt(Math.Pow(a.X + a.Width / 2 - b.X - b.Width / 2, 2) + Math.Pow(a.Y + a.Height / 2 - b.Y - b.Height / 2, 2));
                Assert.That(apart, Is.GreaterThanOrEqualTo(Math.Max(a.Width, b.Width) - 0.5), $"bays {i + 1} and {j + 1} overlap");
            }
    }
}
