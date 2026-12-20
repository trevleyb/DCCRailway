using System.Text.Json.Nodes;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;
using static DCCRailway.Web.E2E.Forms;
using static DCCRailway.Web.E2E.SmokeTests;

namespace DCCRailway.Web.E2E;

/// <summary>
/// What a signal protects, from the plan, in a real browser against a real dcc-server: on a copy of the demo with A-end drawn on
/// the track before t2 and B-end and D-end at the ends of B and D, A-end's page proposes its rules, and "Use these" and Save keep them.
/// </summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class SignalPlanTests {
    private static readonly ViewportSize Phone = new() { Width = 390, Height = 844 };
    private readonly List<IBrowserContext> _contexts = [];

    [TearDown]
    public async Task CloseContextsAsync() {
        foreach (var context in _contexts) await context.DisposeAsync();
        _contexts.Clear();
    }

    [Test]
    public async Task A_signals_rules_come_from_where_it_is_drawn() {
        await using var server = await ServerProcess.StartAsync(layoutFrom: WriteLayout());
        var page = await NewPageAsync();
        page.SetDefaultTimeout(20_000);
        await page.GotoAsync(server.Url + "/accessories/signals/A-end");

        var plan = page.Locator(".dcc-signal-plan");
        await Expect(plan.Locator(".dcc-signal-where")).ToHaveTextAsync("Stands on panel Main line at 5,1, facing east, on the track at 5,1.");
        await Expect(plan.Locator(".dcc-signal-protects li")).ToHaveTextAsync([
            "At turnout t2: normal into block D, thrown into block B", "Next signal when normal: D-end", "Next signal when thrown: B-end"]);
        Directory.CreateDirectory(E2ERun.ScreenshotFolder);
        await Screenshot(page, "signal-plan.png");

        await plan.GetByRole(AriaRole.Button, new() { Name = "Use these" }).ClickAsync();
        await Expect(plan.Locator(".dcc-form-reason")).ToHaveTextAsync("Its rules already match the plan.");
        await SaveAsync(page, "/accessories/signals");

        var rules = (await GetAsync(server, "/api/signals/A-end")).GetProperty("rules");
        Assert.That(new[] { "pattern", "next", "turnout", "diverging", "nextSignal", "divSignal" }.Select(k => rules.GetProperty(k).GetString()),
            Is.EqualTo(new[] { "turnout-signal", "D", "t2", "B", "D-end", "B-end" }));
    }

    [Test]
    public async Task On_a_phone_the_signal_page_fits() {
        await using var server = await ServerProcess.StartAsync(layoutFrom: WriteLayout());
        var page = await NewPageAsync(Phone);
        page.SetDefaultTimeout(20_000);
        await page.GotoAsync(server.Url + "/accessories/signals/A-end");
        await Expect(page.Locator(".dcc-signal-plan .dcc-signal-protects li").First).ToBeVisibleAsync();

        await AssertFitsAPhoneAsync(page, Phone.Width, "a signal's page");
        await page.Locator(".dcc-signal-plan").ScrollIntoViewIfNeededAsync();
        await Screenshot(page, "signal-plan-phone.png");
    }

    /// <summary>A copy of the demo whose main line draws A-end on the track between t1 and t2, B-end at the end of B and D-end at the end of D, all facing east.</summary>
    private static string WriteLayout() {
        var folder = Path.Combine(E2ERun.Output.Folder, "layouts", "signals-" + Guid.NewGuid().ToString("N")[..6]);
        CopyFolder(Path.Combine(E2ERun.RepositoryRoot, "samples", "layout-demo"), folder);
        var file = Path.Combine(folder, "panels", "main-line.json");
        var panel = JsonNode.Parse(File.ReadAllText(file))!;
        var pieces = panel["pieces"]!.AsArray();
        var aEnd = pieces.Single(p => (string?)p!["signal"] == "A-end")!;
        aEnd["col"] = 5;
        aEnd["row"] = 1;
        aEnd["rotation"] = 90;
        pieces.Add(new JsonObject { ["type"] = "signal", ["col"] = 10, ["row"] = 0, ["rotation"] = 90, ["signal"] = "B-end" });
        pieces.Add(new JsonObject { ["type"] = "signal", ["col"] = 10, ["row"] = 1, ["rotation"] = 90, ["signal"] = "D-end" });
        File.WriteAllText(file, panel.ToJsonString());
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
