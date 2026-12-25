using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace DCCRailway.Web.E2E;

/// <summary>Run trains as a grid, in a real browser: the throttles beside the plan, tops lined up, stacked with dots (R12); one column below 1100 px.</summary>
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
        var t = (await throttle.Locator(".dcc-throttle").BoundingBoxAsync())!;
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

    [Test]
    public async Task The_trains_moving_sit_just_under_the_plan_however_tall_the_throttle() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync(1400, 900);
        await page.GotoAsync(server.Url + "/run");
        await Expect(page.Locator(".dcc-run-throttle .dcc-throttle").First).ToBeVisibleAsync();

        var p = (await page.Locator(".dcc-run-plan").BoundingBoxAsync())!;
        var m = (await page.Locator(".dcc-run-moving").BoundingBoxAsync())!;
        Assert.That(m.Y - (p.Y + p.Height), Is.EqualTo(18).Within(1), "R12: the grid's gap, and no more");
    }

    [Test]
    public async Task Added_throttles_stack_with_dots_a_swipe_moves_between_them_and_the_throttle_page_shows_them_all() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync(1400, 900);
        await page.GotoAsync(server.Url + "/run");
        var column = page.Locator(".dcc-run-throttle");
        await Expect(column.Locator(".dcc-throttle")).ToHaveCountAsync(1);
        await Expect(column.Locator("button.dcc-throttle-dot")).ToHaveCountAsync(0);

        await column.Locator("button.dcc-throttle-add").ClickAsync();
        await column.Locator("button.dcc-throttle-add").ClickAsync();

        var dots = column.Locator("button.dcc-throttle-dot");
        await Expect(dots).ToHaveCountAsync(3);
        await Expect(dots.Nth(2)).ToHaveAttributeAsync("aria-current", "true");
        await RestsOnAsync(page, 2);

        // A swipe: the track scrolled back to the first throttle; the dots follow when it comes to rest.
        await page.Locator(".dcc-run-throttle .dcc-throttles-track").EvaluateAsync("t => t.scrollTo({ left: 0 })");
        await Expect(dots.Nth(0)).ToHaveAttributeAsync("aria-current", "true");
        var c = (await column.BoundingBoxAsync())!;
        var first = (await column.Locator(".dcc-throttles-item").Nth(0).BoundingBoxAsync())!;
        Assert.That(first.X, Is.EqualTo(c.X).Within(1), "the first throttle fills the column");

        await dots.Nth(1).ClickAsync();
        await Expect(dots.Nth(1)).ToHaveAttributeAsync("aria-current", "true");
        await RestsOnAsync(page, 1);

        await page.GotoAsync(server.Url + "/throttle");
        await Expect(page.Locator(".dcc-throttles--grid .dcc-throttle")).ToHaveCountAsync(3);
        var tops = new List<float>();
        foreach (var card in await page.Locator(".dcc-throttles--grid .dcc-throttles-track > *").AllAsync()) tops.Add((await card.BoundingBoxAsync())!.Y);
        Assert.That(tops.Count(y => Math.Abs(y - tops[0]) < 1), Is.GreaterThanOrEqualTo(3), "three or more a row on a computer");

        await page.Locator("button.dcc-throttle-remove").Nth(2).ClickAsync();
        await Expect(page.Locator(".dcc-throttles--grid .dcc-throttle")).ToHaveCountAsync(2);
    }

    [Test]
    public async Task The_stack_is_as_tall_as_the_throttle_shown_not_the_tallest() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync(1400, 900);
        await page.GotoAsync(server.Url + "/run");
        var column = page.Locator(".dcc-run-throttle");
        await column.Locator(".dcc-throttles-item").Nth(0).Locator("button.dcc-pick-loco").First.ClickAsync(); // the first drives: a cab
        await Expect(column.Locator(".dcc-throttle-loco").First).Not.ToHaveTextAsync("No loco");
        await column.Locator("button.dcc-throttle-add").ClickAsync(); // the second shows its loco picker
        await RestsOnAsync(page, 1); // the picker shows; the cab, taller, is out of view
        await Expect(column.Locator("button.dcc-throttle-dot").Nth(1)).ToHaveAttributeAsync("aria-current", "true");

        var track = (await column.Locator(".dcc-throttles-track").BoundingBoxAsync())!;
        var shown = column.Locator(".dcc-throttles-item").Nth(1);
        var card = (await shown.Locator(".dcc-throttle").BoundingBoxAsync())!;
        var remove = (await shown.Locator("button.dcc-throttle-remove").BoundingBoxAsync())!;
        var cab = await column.Locator(".dcc-throttles-item").Nth(0).Locator(".dcc-throttle").EvaluateAsync<double>("e => e.scrollHeight");
        Assert.Multiple(() => {
            Assert.That(cab, Is.GreaterThan(card.Height + 40), "the one out of view is the taller (the test means something)");
            Assert.That(track.Y + track.Height, Is.EqualTo(remove.Y + remove.Height).Within(2), "R13: no blank space under the throttle shown and its Remove");
        });
    }

    [Test]
    public async Task Stacked_throttles_on_a_phone_add_no_sideways_scroll_to_the_page() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync(390, 844);
        await page.GotoAsync(server.Url + "/run");
        await page.Locator(".dcc-run-throttle button.dcc-throttle-add").ClickAsync();
        await Expect(page.Locator(".dcc-run-throttle button.dcc-throttle-dot")).ToHaveCountAsync(2);
        var scroll = await page.EvaluateAsync<int>("document.documentElement.scrollWidth");
        Assert.That(scroll, Is.LessThanOrEqualTo(390));
    }

    /// <summary>Waits for the stacked track to come to rest on throttle <paramref name="index"/>.</summary>
    private static Task RestsOnAsync(IPage page, int index) =>
        page.WaitForFunctionAsync("i => { const t = document.querySelector('.dcc-run-throttle .dcc-throttles-track'); return Math.abs(t.scrollLeft - i * t.clientWidth) < 1; }", index);

    private async Task<IPage> NewPageAsync(int width, int height) {
        var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = width, Height = height } });
        _contexts.Add(context);
        return await context.NewPageAsync();
    }
}
