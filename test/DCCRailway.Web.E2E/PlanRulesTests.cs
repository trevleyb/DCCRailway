using System.Text.Json.Nodes;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace DCCRailway.Web.E2E;

/// <summary>The track plan as agreed (R2 of the 2026-12-23 refresh), in a real browser on the demo layout, wide and on a phone.</summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class PlanRulesTests {
    private static readonly (int Width, int Height)[] Sizes = [(1300, 900), (390, 844)];

    [Test]
    public async Task The_plan_card_header_and_legend_are_each_one_line() {
        await using var server = await ServerProcess.StartAsync();
        var broken = new List<string>();
        foreach (var (width, height) in Sizes) {
            await using var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new() { Width = width, Height = height } });
            var page = await context.NewPageAsync();
            await page.GotoAsync($"{server.Url}/run");
            await Expect(page.Locator(".dcc-plan-legend")).ToBeVisibleAsync();
            await page.WaitForTimeoutAsync(300);
            foreach (var row in new[] { ".dcc-plan-head", ".dcc-plan-legend" }) {
                var spread = await page.EvaluateAsync<double>($$"""
                    () => {
                        const kids = [...document.querySelector('{{row}}').children].filter(k => k.getBoundingClientRect().height > 0);
                        const mid = k => { const r = k.getBoundingClientRect(); return r.top + r.height / 2; };
                        return Math.max(...kids.map(k => Math.abs(mid(k) - mid(kids[0]))));
                    }
                    """);
                if (spread > 2) broken.Add($"{width} px: {row} is not one line ({spread:0} px apart)");
                var overlap = await page.EvaluateAsync<string>($$"""
                    () => {
                        // what shows of each part: its box cut by the boxes around it that scroll or hide what is past their edge
                        const seen = el => {
                            let r = el.getBoundingClientRect(), left = r.left, right = r.right;
                            for (let p = el.parentElement; p; p = p.parentElement)
                                if (getComputedStyle(p).overflowX !== 'visible') { const c = p.getBoundingClientRect(); left = Math.max(left, c.left); right = Math.min(right, c.right); }
                            return { left, right, top: r.top, bottom: r.bottom };
                        };
                        const parts = [...document.querySelectorAll('{{row}} .dcc-b, {{row}} .dcc-pill, {{row}} .dcc-toggle, {{row}} .dcc-plan-key')]
                            .filter(k => { const v = seen(k); return v.right - v.left > 1; });
                        for (const a of parts) for (const b of parts) {
                            if (a === b || a.contains(b) || b.contains(a)) continue;
                            const r = seen(a), q = seen(b);
                            if (r.left < q.right - 1 && q.left < r.right - 1 && r.top < q.bottom - 1 && q.top < r.bottom - 1) return a.textContent.trim() + ' / ' + b.textContent.trim();
                        }
                        return '';
                    }
                    """);
                if (overlap != "") broken.Add($"{width} px: {row} parts overlap ({overlap})");
            }
            broken.AddRange((await LayoutRules.CheckAsync(page)).Select(b => $"{width} px: {b}"));
        }
        Assert.That(broken, Is.Empty);
    }

    [Test]
    public async Task The_legend_switches_are_always_in_view() {
        await using var server = await ServerProcess.StartAsync();
        var hidden = new List<string>();
        foreach (var (width, height) in Sizes) {
            await using var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new() { Width = width, Height = height } });
            var page = await context.NewPageAsync();
            await page.GotoAsync($"{server.Url}/run");
            await Expect(page.Locator(".dcc-plan-legend")).ToBeVisibleAsync();
            await page.WaitForTimeoutAsync(300);
            var cut = await page.EvaluateAsync<string[]>("""
                () => {
                    const legend = document.querySelector('.dcc-plan-legend').getBoundingClientRect();
                    return [...document.querySelectorAll('.dcc-plan-legend label.dcc-toggle')]
                        .filter(t => { const r = t.getBoundingClientRect(); return r.left < legend.left - 1 || r.right > legend.right + 1; })
                        .map(t => t.textContent.trim());
                }
                """);
            hidden.AddRange(cut.Select(c => $"{width} px: {c}"));
        }
        Assert.That(hidden, Is.Empty);
    }

    [Test]
    public async Task The_legend_keys_fade_at_the_edge_only_while_there_are_more() {
        await using var server = await ServerProcess.StartAsync();
        const string fade = "() => getComputedStyle(document.querySelector('.dcc-plan-keys')).getPropertyValue('--dcc-fade').trim()";
        await using (var narrow = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new() { Width = 1300, Height = 900 } })) {
            var page = await narrow.NewPageAsync();
            await page.GotoAsync($"{server.Url}/run");
            await Expect(page.Locator(".dcc-plan-keys")).ToBeVisibleAsync();
            await page.WaitForTimeoutAsync(300);
            Assert.That(await page.EvaluateAsync<string>(fade), Is.EqualTo("32px"), "more keys past the edge: faded");
            await page.EvaluateAsync("() => { const k = document.querySelector('.dcc-plan-keys'); k.scrollLeft = k.scrollWidth; }");
            await page.WaitForTimeoutAsync(300);
            Assert.That(await page.EvaluateAsync<string>(fade), Is.EqualTo("0px"), "scrolled to the end: nothing more");
        }
        await using var wide = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new() { Width = 1900, Height = 900 } });
        var all = await wide.NewPageAsync();
        await all.GotoAsync($"{server.Url}/run");
        await Expect(all.Locator(".dcc-plan-keys")).ToBeVisibleAsync();
        await all.WaitForTimeoutAsync(300);
        Assert.That(await all.EvaluateAsync<string>(fade), Is.EqualTo("0px"), "every key fits: no fade");
    }

    [Test]
    public async Task Every_track_leg_has_square_ends() {
        await using var server = await ServerProcess.StartAsync();
        await using var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new() { Width = 1300, Height = 900 } });
        var page = await context.NewPageAsync();
        await page.GotoAsync($"{server.Url}/run");
        await Expect(page.Locator(".dcc-panel-box .dcc-panel-leg")).Not.ToHaveCountAsync(0);
        var caps = await page.EvaluateAsync<string[]>("() => [...document.querySelectorAll('.dcc-panel-leg')].map(l => getComputedStyle(l).strokeLinecap)");
        Assert.That(caps, Is.Not.Empty.And.All.EqualTo("butt"));
    }

    [Test]
    public async Task The_yard_button_opens_the_yard_panel() {
        await using var server = await ServerProcess.StartAsync();
        await using var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new() { Width = 1300, Height = 900 } });
        var page = await context.NewPageAsync();
        await page.GotoAsync($"{server.Url}/run");
        var link = page.Locator(".dcc-panel-box [aria-label^='Go to panel']").First;
        await Expect(link.Locator(".dcc-panel-link-button")).ToContainTextAsync("›");

        await link.ClickAsync();

        await Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("panel=yard"));
        await Expect(page.Locator(".dcc-panel-box svg.dcc-panel")).ToHaveAttributeAsync("aria-label", new System.Text.RegularExpressions.Regex("^Panel Yard"));
    }

    [Test]
    public async Task Tapping_a_three_ways_second_marker_throws_its_second_turnout() {
        await using var server = await ServerProcess.StartAsync(layoutFrom: WriteThreeWay());
        await using var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new() { Width = 1300, Height = 900 } });
        var page = await context.NewPageAsync();
        await page.GotoAsync($"{server.Url}/run");
        var threeWay = page.Locator(".dcc-panel-box [data-piece='6']");
        await Expect(threeWay).ToHaveAttributeAsync("aria-label", "Turnout t2, closed; turnout t1, closed");
        var box = (await threeWay.Locator(".dcc-turnout-number[data-slot='second'] rect").BoundingBoxAsync())!;

        await page.Mouse.ClickAsync(box.X + box.Width / 2, box.Y + box.Height / 2);

        await Expect(threeWay).ToHaveAttributeAsync("aria-label", "Turnout t2, closed; turnout t1, thrown");
    }

    [Test]
    public async Task A_three_ways_second_turnout_is_thrown_from_the_keyboard() {
        await using var server = await ServerProcess.StartAsync(layoutFrom: WriteThreeWay());
        await using var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new() { Width = 1300, Height = 900 } });
        var page = await context.NewPageAsync();
        await page.GotoAsync($"{server.Url}/run");
        var second = page.Locator(".dcc-panel-box [data-piece='6']").GetByRole(AriaRole.Button, new() { Name = "Turnout t1, closed", Exact = true });

        await second.FocusAsync();
        await page.Keyboard.PressAsync("Enter");

        await Expect(page.Locator(".dcc-panel-box [data-piece='6']")).ToHaveAttributeAsync("aria-label", "Turnout t2, closed; turnout t1, thrown");
    }

    /// <summary>The demo with t2's piece made a 3-way whose second turnout is t1.</summary>
    private static string WriteThreeWay() {
        var folder = Path.Combine(E2ERun.Output.Folder, "layouts", "three-way-" + Guid.NewGuid().ToString("N")[..6]);
        CopyFolder(Path.Combine(E2ERun.RepositoryRoot, "samples", "layout-demo"), folder);
        var file = Path.Combine(folder, "panels", "main-line.json");
        var panel = JsonNode.Parse(File.ReadAllText(file))!;
        var piece = panel["pieces"]![6]!;
        piece["type"] = "three-way";
        piece["turnout2"] = "t1";
        File.WriteAllText(file, panel.ToJsonString());
        return folder;
    }

    private static void CopyFolder(string from, string to) {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (var d in Directory.GetDirectories(from)) CopyFolder(d, Path.Combine(to, Path.GetFileName(d)));
    }

    [Test]
    public async Task Legend_is_remembered_after_a_reload() {
        await using var server = await ServerProcess.StartAsync();
        await using var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new() { Width = 1300, Height = 900 } });
        var page = await context.NewPageAsync();
        await page.GotoAsync($"{server.Url}/run");
        await Expect(page.Locator(".dcc-plan-legend")).ToBeVisibleAsync();

        await page.Locator(".dcc-plan-head button", new() { HasText = "Legend" }).ClickAsync();
        await Expect(page.Locator(".dcc-plan-legend")).ToHaveCountAsync(0);
        await page.ReloadAsync();

        await Expect(page.Locator(".dcc-plan-head button", new() { HasText = "Legend" })).ToHaveAttributeAsync("aria-pressed", "false");
        await Expect(page.Locator(".dcc-plan-legend")).ToHaveCountAsync(0);
    }
}
