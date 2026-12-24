using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace DCCRailway.Web.E2E;

/// <summary>Run trains as a grid, in a real browser: the first throttle beside the plan, bottoms lined up; one column below 1100 px.</summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class RunTrainsTests {
    private readonly List<IBrowserContext> _contexts = [];

    [TearDown]
    public async Task CloseContextsAsync() {
        foreach (var context in _contexts) await context.DisposeAsync();
        _contexts.Clear();
    }

    [Test]
    public async Task The_throttle_lines_up_with_the_plan() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync(1400, 900);
        await page.GotoAsync(server.Url + "/run");
        var plan = page.Locator(".dcc-run-plan");
        var throttle = page.Locator(".dcc-run-throttle").First;
        await Expect(throttle.Locator(".dcc-throttle")).ToBeVisibleAsync();

        var p = (await plan.BoundingBoxAsync())!;
        var t = (await throttle.BoundingBoxAsync())!;
        Assert.Multiple(() => {
            Assert.That(t.X, Is.GreaterThan(p.X + p.Width - 1), "the throttle is beside the plan");
            Assert.That(Math.Abs(t.Y - p.Y), Is.LessThanOrEqualTo(1), "R11: their tops line up; each card is as tall as what it holds");
        });
    }

    [Test]
    public async Task Below_1100_px_it_is_one_column() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync(1099, 900);
        await page.GotoAsync(server.Url + "/run");
        var throttle = page.Locator(".dcc-run-throttle").First;
        await Expect(throttle.Locator(".dcc-throttle")).ToBeVisibleAsync();

        var p = (await page.Locator(".dcc-run-plan").BoundingBoxAsync())!;
        var t = (await throttle.BoundingBoxAsync())!;
        var scroll = await page.EvaluateAsync<int>("document.documentElement.scrollWidth");
        Assert.Multiple(() => {
            Assert.That(t.X, Is.EqualTo(p.X).Within(1), "the throttle is under the plan");
            Assert.That(t.Y, Is.GreaterThan(p.Y + p.Height - 1));
            Assert.That(scroll, Is.LessThanOrEqualTo(1099), "no sideways scroll");
        });
    }

    private async Task<IPage> NewPageAsync(int width, int height) {
        var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = width, Height = height } });
        _contexts.Add(context);
        return await context.NewPageAsync();
    }
}
