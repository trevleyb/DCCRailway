using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace DCCRailway.Web.E2E;

/// <summary>
/// R10, the final look: every page in the frame (each @page address, with the demo layout's own ids) measured on a computer
/// (1300 × 900: the frame's layout rules) and on a phone (390 × 844: nothing scrolls sideways, and every control in the page
/// is at least 44 px high, a finger's size).
/// </summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class EveryPageTests {
    /// <summary>Every page address in the frame; ids are the demo layout's (samples/layout-demo).</summary>
    public static readonly string[] Pages = [
        "", "run", "status", "throttle",
        "routes", "routes/A-to-B", "routes/suggest", "add/routes",
        "accessories", "accessories/turnouts", "accessories/turnouts/t1", "accessories/turntables/tt", "accessories/blocks/A",
        "accessories/sensors/A-occ", "accessories/signals/A-end", "add/turnouts", "add/turnouts/range", "add/lights",
        "signal-systems", "add/signal-systems", "rule-books/demo",
        "roster", "roster/gp9", "roster/gp9/decoder", "add/locos",
        "stock", "stock/bx-40123", "add/stock", "trains", "trains/local", "add/trains",
        "connections", "connections/sim", "add/connections",
        "layouts",
        "settings", "settings/appearance", "settings/plan", "settings/panels", "settings/throttles", "settings/words",
        "settings/backup", "settings/import", "settings/lines/main-1", "add/lines", "add/looks", "add/styles",
        "panels/main-line", "add/panels",
    ];

    private static async Task OpenAsync(IPage page, ServerProcess server, string path) {
        await page.GotoAsync($"{server.Url}/{path}");
        await Expect(page.Locator(".dcc-frame > main :is(h1, h2)").First).ToBeVisibleAsync(); // the throttle has no h1
        await page.WaitForTimeoutAsync(600); // let the page's first data arrive
    }

    [Test]
    public async Task Every_page_keeps_the_rules_at_1300() {
        await using var server = await ServerProcess.StartAsync();
        await using var wide = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new() { Width = 1300, Height = 900 } });
        var page = await wide.NewPageAsync();
        var broken = new List<string>();
        foreach (var path in Pages) {
            await OpenAsync(page, server, path);
            broken.AddRange((await LayoutRules.CheckAsync(page)).Select(b => $"/{path}: {b}"));
            var doc = await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth - document.documentElement.clientWidth");
            if (doc > 0) broken.Add($"/{path}: the page scrolls sideways by {doc} px");
        }
        Assert.That(broken, Is.Empty, string.Join("\n", broken));
    }

    /// <summary>The controls in the page smaller than a finger: buttons, fields, lists and button-like links. Links inside
    /// running text, the drawing's own handles and pieces (SVG) and a box's hidden parts are not controls of this kind.</summary>
    private const string SmallControls = """
        () => {
          const main = document.querySelector('.dcc-frame > main');
          const shown = el => { const r = el.getBoundingClientRect(); const s = getComputedStyle(el); return r.width > 0 && r.height > 0 && s.visibility !== 'hidden'; };
          const name = el => el.tagName.toLowerCase() + (el.className && typeof el.className === 'string' ? '.' + el.className.trim().split(/\s+/).join('.') : '') + (el.textContent.trim() ? ` "${el.textContent.trim().slice(0, 24)}"` : '');
          const small = [];
          for (const el of main.querySelectorAll('button, select, textarea, input:not([type=checkbox]):not([type=radio]):not([type=hidden]):not([type=range]), a.dcc-b, a.dcc-button, [role=tab], [role=combobox], .dcc-chip, .dcc-seg label, .dcc-choice, .dcc-field--check')) {
            if (!shown(el) || el.closest('svg')) continue;
            const h = el.getBoundingClientRect().height;
            if (h < 43.5) small.push(`${name(el)} is ${h.toFixed(0)} px high`);
          }
          return [...new Set(small)].slice(0, 6);
        }
        """;

    /// <summary>The outermost things that end past the screen's right edge, for the failure's words.</summary>
    private const string Past = """
        () => {
          const w = document.documentElement.clientWidth;
          const out = [...document.querySelectorAll('main *')].filter(el => el.getBoundingClientRect().right > w + 1 && !(el.parentElement && el.parentElement.getBoundingClientRect().right > w + 1));
          return out.slice(0, 4).map(el => el.tagName.toLowerCase() + '.' + String(el.className).trim().split(/\s+/).join('.') + ' ' + el.getBoundingClientRect().right.toFixed(0)).join('; ');
        }
        """;

    [Test]
    public async Task Every_page_fits_a_phone() {
        await using var server = await ServerProcess.StartAsync();
        await using var phone = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new() { Width = 390, Height = 844 }, HasTouch = true, IsMobile = true });
        var page = await phone.NewPageAsync();
        var broken = new List<string>();
        foreach (var path in Pages) {
            await OpenAsync(page, server, path);
            var scroll = await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth - document.documentElement.clientWidth");
            if (scroll > 0) broken.Add($"/{path} scrolls sideways by {scroll} px: " + await page.EvaluateAsync<string>(Past));
            broken.AddRange((await page.EvaluateAsync<string[]>(SmallControls)).Select(s => $"/{path}: {s}"));
        }
        Assert.That(broken, Is.Empty, string.Join("\n", broken));
    }
}
