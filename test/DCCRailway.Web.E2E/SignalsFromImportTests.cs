using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace DCCRailway.Web.E2E;

/// <summary>
/// Phase 6C in a real browser against a real dcc-server: the import makes ChelseaAndBalmain's Yard Signal turnouts into signals;
/// a guided Block signal pattern is added to the demo rule book and its table shows; one signal's heads are joined into another.
/// </summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class SignalsFromImportTests {
    private static readonly string Fixture = Path.Combine(TestContext.CurrentContext.TestDirectory, "fixtures", "ChelseaAndBalmain.json");
    private readonly List<IBrowserContext> _contexts = [];

    [TearDown]
    public async Task CloseContextsAsync() {
        foreach (var context in _contexts) await context.DisposeAsync();
        _contexts.Clear();
    }

    [Test]
    public async Task The_import_makes_the_yard_signal_turnouts_signals() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/settings/import");
        await page.GetByLabel("Connection for what it adds", new() { Exact = true }).SelectOptionAsync("sim");
        await page.GetByLabel("Choose a file", new() { Exact = true }).SetInputFilesAsync(Fixture);
        await page.Locator(".dcc-import-notes button").ClickAsync(); // the notes start folded away
        var lamps = page.Locator(".dcc-import-notices li").Filter(new() { HasText = "24 turnouts named Yard Signal look like signal lamps" });
        await Expect(lamps).ToHaveCountAsync(1, new() { Timeout = 30_000 });

        await lamps.GetByRole(AriaRole.Button, new() { Name = "Make them signals", Exact = true }).ClickAsync();
        await Expect(lamps).ToContainTextAsync("Made 12 signals from 24 turnouts.");
        Directory.CreateDirectory(E2ERun.ScreenshotFolder);
        await page.ScreenshotAsync(new() { Path = Path.Combine(E2ERun.ScreenshotFolder, "import-yard-signals.png") });
        await page.GetByRole(AriaRole.Button, new() { Name = "Import 197 items", Exact = true }).ClickAsync();
        await Expect(page).ToHaveURLAsync(new Regex("/status$"), new() { Timeout = 30_000 });

        await page.GotoAsync(server.Url + "/signal-systems");
        await Expect(page.Locator(".dcc-systems tbody tr").Filter(new() { HasText = "yard-red-green" })).ToHaveTextAsync(new Regex(@"yard-red-green\s*2 aspects\s*12 signals"));
        await page.GotoAsync(server.Url + "/accessories/signals/yard-track-2-exit-east");
        await Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToContainTextAsync("yard-track-2-exit-east");
    }

    [Test]
    public async Task A_guided_block_signal_pattern_is_added_to_a_rule_book() {
        await using var server = await ServerProcess.StartAsync(layoutFrom: WriteLayout());
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/signal-systems");
        await page.GetByRole(AriaRole.Link, new() { Name = "demo", Exact = true }).ClickAsync();
        var guide = page.Locator(".dcc-rule-guide");
        await guide.GetByLabel("Pattern name", new() { Exact = true }).FillAsync("yard-exit");
        await Expect(guide.Locator("pre.dcc-rule-preview")).ToContainTextAsync("when nextSignal is Stop -> Approach");

        await guide.GetByRole(AriaRole.Button, new() { Name = "Add to the text" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
        await Expect(page).ToHaveURLAsync(new Regex("/signal-systems$"));
        await Expect(page.Locator(".dcc-rule-books tbody tr").Filter(new() { HasText = "demo" })).ToContainTextAsync("3 patterns");

        await page.GetByRole(AriaRole.Link, new() { Name = "demo", Exact = true }).ClickAsync();
        var table = page.Locator("table.dcc-rule-table").Filter(new() { Has = page.Locator("caption", new() { HasText = "yard-exit" }) });
        await Expect(table.Locator("tbody tr")).ToHaveCountAsync(3);
        await page.ScreenshotAsync(new() { Path = Path.Combine(E2ERun.ScreenshotFolder, "rule-book-guided.png"), FullPage = true });
    }

    [Test]
    public async Task One_signals_heads_are_joined_into_another() {
        await using var server = await ServerProcess.StartAsync(layoutFrom: WriteLayout());
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/accessories/signals/X1");
        var join = page.Locator(".dcc-signal-join");
        await join.GetByLabel("Signal to join", new() { Exact = true }).SelectOptionAsync("X2");

        await join.GetByRole(AriaRole.Button, new() { Name = "Join X2 into X1" }).ClickAsync();

        await Expect(page.Locator(".rz-notification-message").Filter(new() { HasText = "Signal X2 joined into X1" })).ToHaveCountAsync(1);
        await page.GotoAsync(server.Url + "/accessories/signals");
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = "X2", Exact = true })).ToHaveCountAsync(0);
        await page.GotoAsync(server.Url + "/accessories/signals/X1");
        await Expect(page.Locator(".dcc-form").GetByLabel("Head name", new() { Exact = true })).ToHaveCountAsync(4);
    }

    /// <summary>A copy of the demo with two more signals, X1 and X2 (D-end's heads on outputs 161 on, no rules), that nothing reads.</summary>
    private static string WriteLayout() {
        var folder = Path.Combine(E2ERun.Output.Folder, "layouts", "join-" + Guid.NewGuid().ToString("N")[..6]);
        CopyFolder(Path.Combine(E2ERun.RepositoryRoot, "samples", "layout-demo"), folder);
        var signalsFile = Path.Combine(folder, "signals.json");
        var signals = JsonNode.Parse(File.ReadAllText(signalsFile))!;
        var items = signals["items"]!.AsArray();
        var output = 161;
        foreach (var id in new[] { "X1", "X2" }) {
            var mast = items.Single(m => (string?)m!["id"] == "D-end")!.DeepClone().AsObject();
            mast["id"] = id;
            mast.Remove("rules");
            mast.Remove("name");
            foreach (var head in mast["heads"]!.AsArray())
                foreach (var lamp in head!["lamps"]!.AsObject().Select(l => l.Key).ToList()) head["lamps"]![lamp] = output++;
            items.Add(mast);
        }
        File.WriteAllText(signalsFile, signals.ToJsonString());
        return folder;
    }

    private static void CopyFolder(string from, string to) {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (var d in Directory.GetDirectories(from)) CopyFolder(d, Path.Combine(to, Path.GetFileName(d)));
    }

    private async Task<IPage> NewPageAsync() {
        var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 1280, Height = 900 } });
        _contexts.Add(context);
        var page = await context.NewPageAsync();
        page.SetDefaultTimeout(20_000);
        return page;
    }
}
