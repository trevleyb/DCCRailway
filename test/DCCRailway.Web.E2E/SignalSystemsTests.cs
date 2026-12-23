using System.Text.RegularExpressions;
using System.Text.Json.Nodes;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;
using static DCCRailway.Web.E2E.Forms;
using static DCCRailway.Web.E2E.SmokeTests;

namespace DCCRailway.Web.E2E;

/// <summary>
/// The signal systems editor in a real browser against a real dcc-server: a three-lamp system with a flashing-yellow aspect is
/// defined in the browser, signal D-exit (which no rule-book signal reads) is put on it, its aspect is tried, and the panel shows it; the page fits a phone.
/// </summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class SignalSystemsTests {
    private static readonly ViewportSize Phone = new() { Width = 390, Height = 844 };
    private static readonly (string Name, string Lamp, string State)[] Aspects =
        [("Clear", "green", "on"), ("Approach", "yellow", "on"), ("Advance approach", "yellow", "flash"), ("Stop", "red", "on")];
    private readonly List<IBrowserContext> _contexts = [];

    [TearDown]
    public async Task CloseContextsAsync() {
        foreach (var context in _contexts) await context.DisposeAsync();
        _contexts.Clear();
    }

    [Test]
    public async Task A_three_lamp_system_with_a_flashing_yellow_is_defined_tried_and_shown_on_a_panel() {
        await using var server = await ServerProcess.StartAsync(layoutFrom: WriteLayout());
        var page = await NewPageAsync();
        page.SetDefaultTimeout(20_000);

        await page.GotoAsync(server.Url + "/accessories/signals");
        await page.GetByRole(AriaRole.Link, new() { Name = "Signal systems", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "+ Add a signal system" }).ClickAsync();
        await AddThreeLampAsync(page);
        Directory.CreateDirectory(E2ERun.ScreenshotFolder);
        await Screenshot(page, "signal-system.png");
        await SaveAsync(page, "/signal-systems");
        await Expect(page.Locator(".dcc-systems tbody tr")).ToHaveTextAsync([new Regex(@"three-lamp\s*4 aspects\s*No signal")]);

        await page.GotoAsync(server.Url + "/accessories/signals/D-exit");
        await ChooseAsync(page.Locator(".dcc-form"), "Signal system", "three-lamp (signal system)");
        await SaveAsync(page, "/accessories/signals");

        await page.GotoAsync(server.Url + "/signal-systems/three-lamp");
        var tryIt = page.Locator(".dcc-system-try");
        await tryIt.GetByLabel("Aspect", new() { Exact = true }).SelectOptionAsync("Advance approach");
        await tryIt.GetByRole(AriaRole.Button, new() { Name = "Try it" }).ClickAsync();
        await Expect(tryIt.Locator(".dcc-try-status")).ToHaveTextAsync("D-exit shows Advance approach, held");

        await page.GotoAsync(server.Url + "/run?panel=main-line");
        await Expect(page.Locator(".dcc-panel-box").GetByRole(AriaRole.Img, new() { Name = "Signal D-exit, Advance approach" })).ToHaveCountAsync(1);
        await Screenshot(page, "signal-system-on-panel.png");
    }

    [Test]
    public async Task On_a_phone_the_signal_system_page_fits() {
        await using var server = await ServerProcess.StartAsync(layoutFrom: WriteLayout());
        var page = await NewPageAsync(Phone);
        page.SetDefaultTimeout(20_000);
        await page.GotoAsync(server.Url + "/add/signal-systems");
        await AddThreeLampAsync(page);

        await AssertFitsAPhoneAsync(page, Phone.Width, "a signal system's page");
        await page.Locator("li.dcc-aspect").Nth(2).ScrollIntoViewIfNeededAsync();
        await Screenshot(page, "signal-system-phone.png");
    }

    private static async Task AddThreeLampAsync(IPage page) {
        var form = page.Locator(".dcc-form");
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Add a signal system", Level = 1 })).ToBeVisibleAsync();
        await TextAsync(form, "Id", "three-lamp");
        await TextAsync(form.Locator("fieldset.dcc-system-head"), "Head name", "top");
        var rows = form.Locator("li.dcc-aspect");
        for (var i = 0; i < Aspects.Length; i++) {
            await form.GetByRole(AriaRole.Button, new() { Name = "Add an aspect" }).ClickAsync();
            await Expect(rows).ToHaveCountAsync(i + 1);
            var row = rows.Nth(i);
            await TextAsync(row, "Aspect name", Aspects[i].Name);
            await row.GetByLabel($"top {Aspects[i].Lamp}", new() { Exact = true }).SelectOptionAsync(Aspects[i].State);
        }
        await Expect(rows.Nth(2).Locator(".dcc-aspect-words")).ToHaveTextAsync("top: yellow flashing");
    }

    /// <summary>
    /// A copy of the demo with one more signal, D-exit, on the demo rule book with no rules, that no other signal reads (a rule-book
    /// signal may only read signals on rule books), drawn at the end of block D.
    /// </summary>
    private static string WriteLayout() {
        var folder = Path.Combine(E2ERun.Output.Folder, "layouts", "systems-" + Guid.NewGuid().ToString("N")[..6]);
        CopyFolder(Path.Combine(E2ERun.RepositoryRoot, "samples", "layout-demo"), folder);
        var file = Path.Combine(folder, "panels", "main-line.json");
        var panel = JsonNode.Parse(File.ReadAllText(file))!;
        panel["pieces"]!.AsArray().Add(new JsonObject { ["type"] = "signal", ["col"] = 10, ["row"] = 1, ["rotation"] = 90, ["signal"] = "D-exit" });
        File.WriteAllText(file, panel.ToJsonString());
        var signalsFile = Path.Combine(folder, "signals.json");
        var signals = JsonNode.Parse(File.ReadAllText(signalsFile))!;
        var items = signals["items"]!.AsArray();
        var exit = items.Single(m => (string?)m!["id"] == "D-end")!.DeepClone();
        exit["id"] = "D-exit";
        var output = 151;
        foreach (var head in exit["heads"]!.AsArray())
            foreach (var lamp in head!["lamps"]!.AsObject().Select(l => l.Key).ToList()) head["lamps"]![lamp] = output++;
        items.Add(exit);
        File.WriteAllText(signalsFile, signals.ToJsonString());
        return folder;
    }

    private static void CopyFolder(string from, string to) {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (var d in Directory.GetDirectories(from)) CopyFolder(d, Path.Combine(to, Path.GetFileName(d)));
    }

    private async Task<IPage> NewPageAsync(ViewportSize? viewport = null) {
        var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = viewport ?? new ViewportSize { Width = 1280, Height = 900 } });
        _contexts.Add(context);
        return await context.NewPageAsync();
    }
}
