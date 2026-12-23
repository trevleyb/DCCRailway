using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace DCCRailway.Web.E2E;

/// <summary>The editing pages in the agreed look, in a real browser: the main action in the style's colour, Remove in words not
/// a red fill, the open tab outlined; the stop buttons still red; forms fit a phone; a field's label never covers its value.</summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class EditingLookTests {
    private const string Accent = "rgb(41, 82, 227)";
    private const string StopRed = "rgb(212, 47, 30)";
    private readonly List<IBrowserContext> _contexts = [];

    [TearDown]
    public async Task CloseContextsAsync() {
        foreach (var context in _contexts) await context.DisposeAsync();
        _contexts.Clear();
    }

    [Test]
    public async Task The_editing_pages_are_in_the_style() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync(1400, 900);

        await page.GotoAsync(server.Url + "/accessories/turnouts/t1");
        var save = page.Locator(".dcc-form-buttons button", new() { HasTextString = "Save" });
        await Expect(save).ToBeVisibleAsync();
        await Expect(save).ToHaveCSSAsync("border-top-color", Accent); // R5 (§2d): the primary button is the soft fill with the accent edge
        var remove = page.Locator(".dcc-form-buttons button.dcc-b--danger");
        await Expect(remove).ToHaveCSSAsync("color", "rgb(168, 33, 19)"); // R5: the danger button's ink (§2d)
        // R5: the prototype's danger button has the lamp-off edge (§2d); only its fill must not be the stop red
        Assert.That(await remove.EvaluateAsync<string>("e => getComputedStyle(e).backgroundColor"), Is.Not.EqualTo(StopRed));
        await SmokeTests.Screenshot(page, "edit-turnout.png");

        await page.GotoAsync(server.Url + "/accessories");
        var tab = page.Locator(".dcc-list-tabs a[aria-current=page]"); // R4a: the kinds are small buttons, the open one in the soft fill
        await Expect(tab).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("dcc-b--on"));
        await Expect(tab).ToHaveCSSAsync("border-top-color", "rgb(27, 59, 176)"); // the on-button edge: the accent's darker shade
        await SmokeTests.Screenshot(page, "edit-accessories.png");

        foreach (var (path, ready, name) in new[] {
                     ("/roster/gp9", ".dcc-form", "edit-loco.png"),
                     ("/settings", ".dcc-settings-tabs", "edit-settings.png"),
                     ("/panels/main-line", ".dcc-editor-tools", "edit-panel-editor.png")
                 }) {
            await page.GotoAsync(server.Url + path);
            await Expect(page.Locator(ready).First).ToBeVisibleAsync();
            await SmokeTests.Screenshot(page, name);
        }
    }

    [Test] // RF1
    public async Task The_stop_buttons_stay_red() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync(390, 844);
        await page.GotoAsync(server.Url + "/throttle");
        await page.Locator("button.dcc-pick-loco").Filter(new() { HasTextRegex = new System.Text.RegularExpressions.Regex("^gp9 ") }).ClickAsync();
        await Expect(page.Locator(".dcc-throttle-loco")).ToContainTextAsync("gp9");

        // R7b: Stop this train is the prototype's danger button (a pale fill, a red edge); Stop all stays solid red
        await Expect(page.Locator("button.dcc-throttle-stop").First).ToHaveCSSAsync("border-top-color", StopRed);
        await Expect(page.Locator(".dcc-heading button.dcc-stop-all")).ToHaveCSSAsync("background-color", StopRed);
    }

    [Test] // RF4
    public async Task Forms_fit_a_phone() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync(390, 844);
        foreach (var (path, ready, name) in new[] {
                     ("/accessories/turnouts/t1", ".dcc-form", "edit-turnout-phone.png"),
                     ("/roster/gp9", ".dcc-form", null),
                     ("/panels/main-line", ".dcc-editor-tools", "edit-panel-editor-phone.png")
                 }) {
            await page.GotoAsync(server.Url + path);
            await Expect(page.Locator(ready).First).ToBeVisibleAsync();
            Assert.That(await page.EvaluateAsync<int>("document.documentElement.scrollWidth"), Is.LessThanOrEqualTo(390), $"{path}: no sideways scroll");
            if (name is not null) await SmokeTests.Screenshot(page, name);
        }
    }

    [Test]
    public async Task The_feedback_label_does_not_cover_its_value() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync(1400, 900);
        await page.GotoAsync(server.Url + "/accessories/turnouts/t1");
        var field = page.Locator(".rz-form-field").Filter(new() { Has = page.Locator(".rz-form-field-label", new() { HasTextString = "Feedback" }) });
        await Expect(field).ToBeVisibleAsync();

        var label = (await field.Locator(".rz-form-field-label").BoundingBoxAsync())!;
        var value = (await field.Locator(".rz-dropdown-label").BoundingBoxAsync())!;
        var overlap = label.X < value.X + value.Width && value.X < label.X + label.Width
                      && label.Y < value.Y + value.Height && value.Y < label.Y + label.Height;
        Assert.That(overlap, Is.False, "the label sits above the value");
    }

    [Test] // look fixes: one field height and shape, smaller buttons, on a wide screen with a mouse; a phone keeps 44 px
    public async Task Fields_drop_downs_and_buttons_are_one_height() {
        await using var server = await ServerProcess.StartAsync();
        foreach (var (width, height, size, button) in new[] { (1400, 900, 36, 32), (390, 844, 44, 44) }) { // R5: buttons are the prototype's 32 px
            var page = await NewPageAsync(width, height);
            await page.GotoAsync(server.Url + "/roster/gp9");
            await Expect(page.Locator(".dcc-form").First).ToBeVisibleAsync();
            var text = page.Locator(".rz-form-field-content").Filter(new() { Has = page.Locator("input.rz-textbox") }).First;
            var number = page.Locator(".rz-form-field-content").Filter(new() { Has = page.Locator(".rz-numeric") }).First;
            var select = page.Locator("select.dcc-input").First;
            var save = page.Locator(".dcc-form-buttons button", new() { HasTextString = "Save" });
            foreach (var (name, control) in new[] { ("a text field", text), ("a number field", number), ("a drop-down", select), ("Save", save) }) {
                var box = (await control.BoundingBoxAsync())!;
                Assert.That(Math.Round(box.Height), Is.EqualTo(name == "Save" ? button : size), $"{width} px: {name} is {box.Height} px tall");
            }
            Assert.That(await text.EvaluateAsync<string>("e => getComputedStyle(e).borderBottomColor"),
                Is.EqualTo(await text.EvaluateAsync<string>("e => getComputedStyle(e).borderTopColor")), "a field's border is one colour all round");
            Assert.That(await select.EvaluateAsync<string>("e => getComputedStyle(e).borderTopLeftRadius"),
                Is.EqualTo(await text.EvaluateAsync<string>("e => getComputedStyle(e).borderTopLeftRadius")), "a drop-down has a field's corners");
        }
    }

    [Test] // look fixes: room under the tabs (R4a: the kind tabs, then the filter row)
    public async Task The_line_under_the_tabs_does_not_touch_what_follows() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync(1400, 900);
        await page.GotoAsync(server.Url + "/accessories");
        var nav = page.Locator(".dcc-list-tabs");
        await Expect(nav).ToBeVisibleAsync();
        var line = (await nav.BoundingBoxAsync())!;
        var next = (await page.Locator(".dcc-list-filter").First.BoundingBoxAsync())!;
        Assert.That(next.Y - (line.Y + line.Height), Is.GreaterThanOrEqualTo(8), "room under the tabs");
    }

    [Test] // look fixes: a connection going from connected to faulted and back never resizes the Status page
    public async Task Status_chips_are_tiles_of_one_width() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync(1400, 900);
        await page.GotoAsync(server.Url + "/status");
        await Expect(page.Locator(".dcc-chip-grid > li").First).ToBeVisibleAsync();
        var grids = await page.EvaluateAsync<double[][]>("() => [...document.querySelectorAll('.dcc-chip-grid')].map(g => [...g.children].map(e => Math.round(e.getBoundingClientRect().width)))");
        foreach (var widths in grids)
            Assert.That(widths.Distinct().Count(), Is.EqualTo(1), $"every tile in a grid one width: {string.Join(", ", widths)}");
    }

    private async Task<IPage> NewPageAsync(int width, int height) {
        var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = width, Height = height } });
        _contexts.Add(context);
        return await context.NewPageAsync();
    }
}
