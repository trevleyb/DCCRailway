using System.Text.Json;
using Microsoft.Playwright;

namespace DCCRailway.Web.E2E;

/// <summary>
/// R11: the type, measured in the browser against the concept's scale (docs/superpowers/mockups/2026-12-21-look/Main.dc.html):
/// the face, the weight and the size each element is actually drawn in, and whether the face really loaded rather than being faked.
/// </summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class TypeScaleTests {
    private const string Body = "Barlow", Condensed = "Barlow Semi Condensed";

    // page, the element, the face, the weight, the size in px, letter-spacing in px (null: not checked)
    private static readonly (string Page, string Selector, string Face, int Weight, double Size, double? Spacing)[] Scale = [
        ("status", "body", Body, 400, 15, null),
        ("status", ".dcc-frame > main h1", Condensed, 700, 30, null),
        ("status", ".dcc-frame > main .dcc-card h2", Condensed, 700, 20, null),
        ("status", ".dcc-group", Body, 600, 13, 1.2),
        ("status", ".dcc-frame > main .dcc-b.dcc-b--sm", Body, 600, 14, null),
        ("run", ".dcc-frame > main .dcc-b:not(.dcc-b--sm)", Body, 600, 15, null),
        ("run", ".dcc-run-moving h2", Condensed, 700, 20, null),
        ("run", ".dcc-throttle-loco", Condensed, 700, 24, null),
        ("run", ".dcc-throttle-sub", Body, 400, 13, null),
        ("run", ".dcc-dial-speed", Condensed, 700, 64, null),
        ("run", ".dcc-dir", Body, 700, 16, null),
        ("run", ".dcc-fn-label", Body, 600, 14, null),
        ("run", ".dcc-fn-hold", Body, 700, 11, null),
        ("run", ".dcc-panel text.dcc-route-name, .dcc-panel [data-piece] text", Condensed, 700, 13, null),
    ];

    [Test]
    public async Task Every_element_is_drawn_in_the_concepts_type() {
        await using var server = await ServerProcess.StartAsync();
        await using var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new() { Width = 1300, Height = 900 } });
        var page = await context.NewPageAsync();
        var wrong = new List<string>();
        foreach (var group in Scale.GroupBy(s => s.Page)) {
            await page.GotoAsync($"{server.Url}/{group.Key}");
            await page.Locator(".dcc-frame > main :is(h1, h2)").First.WaitForAsync();
            if (group.Key == "run") {
                await page.Locator("button.dcc-pick-loco").First.ClickAsync();
                await page.Locator(".dcc-dial-speed").First.WaitForAsync();
            }
            await page.EvaluateAsync("() => document.fonts.ready");
            foreach (var (_, selector, face, weight, size, spacing) in group) {
                var got = await page.EvaluateAsync<JsonElement>("""
                    s => { const e = document.querySelector(s); if (!e) return null; const c = getComputedStyle(e);
                           const fam = c.fontFamily.split(',')[0].replace(/["']/g, '').trim();
                           return { fam, weight: +c.fontWeight, size: parseFloat(c.fontSize), spacing: c.letterSpacing === 'normal' ? 0 : parseFloat(c.letterSpacing),
                                    loaded: document.fonts.check(`${c.fontWeight} ${c.fontSize} "${fam}"`) }; }
                    """, selector);
                if (got.ValueKind == JsonValueKind.Null) { wrong.Add($"{group.Key} {selector}: not on the page"); continue; }
                var (fam, w, px, ls) = (got.GetProperty("fam").GetString(), got.GetProperty("weight").GetInt32(), got.GetProperty("size").GetDouble(), got.GetProperty("spacing").GetDouble());
                if (fam != face || w != weight || Math.Abs(px - size) > 0.5 || (spacing is { } want && Math.Abs(ls - want) > 0.15))
                    wrong.Add($"{group.Key} {selector}: {fam} {w} {px}px ls {ls}, the concept's {face} {weight} {size}px{(spacing is { } s2 ? $" ls {s2}" : "")}");
                else if (!got.GetProperty("loaded").GetBoolean())
                    wrong.Add($"{group.Key} {selector}: {face} {weight} is not loaded, so the browser fakes it");
            }
        }
        Assert.That(wrong, Is.Empty, string.Join("\n", wrong));
    }
}
