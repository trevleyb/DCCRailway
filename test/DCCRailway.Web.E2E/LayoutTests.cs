using System.Text.RegularExpressions;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Service.Config;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;
using static DCCRailway.Web.E2E.Forms;

namespace DCCRailway.Web.E2E;

/// <summary>
/// Several layouts on one server, from the browser: Phase 1's "ends with" (the demo rebuilt in an empty layout from its rule book
/// and signal system alone, through the forms, and read back through the API as equal to the sample files), a switch followed
/// by another open browser, and a layout that fails its check offered with its problem and no switch.
/// </summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class LayoutTests {
    private readonly List<IBrowserContext> _contexts = [];

    [TearDown]
    public async Task CloseContextsAsync() {
        foreach (var context in _contexts) await context.DisposeAsync();
        _contexts.Clear();
    }

    [Test]
    public async Task The_demo_is_rebuilt_in_the_browser_from_its_rule_book_and_signal_system() {
        var root = NewRoot();
        ServerProcess.CopyFolder(AccessoriesTests.Demo, Path.Combine(root, "demo"));
        Directory.CreateDirectory(Path.Combine(root, "rebuild", "rules"));
        File.Copy(Path.Combine(AccessoriesTests.Demo, "signal-systems.json"), Path.Combine(root, "rebuild", "signal-systems.json"));
        File.Copy(Path.Combine(AccessoriesTests.Demo, "rules", "demo.rules"), Path.Combine(root, "rebuild", "rules", "demo.rules"));
        await using var server = await ServerProcess.StartAsync(layoutsRoot: root, layout: "demo");
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/layouts");

        // 1. Switch to the empty layout.
        await SwitchToAsync(page, "rebuild");
        await Expect(page.Locator(".dcc-switcher-name")).ToHaveTextAsync("rebuild", new() { Timeout = 15_000 });

        // 2. Its settings: no name, as the demo has none; the demo's pause between turnouts.
        await GoAsync(page, "/settings");
        var settings = page.Locator(".dcc-form");
        await Expect(settings.GetByLabel("Layout name", new() { Exact = true })).ToHaveValueAsync("");
        await NumberAsync(settings, "Pause between turnouts when a route is set (ms)", 400);
        await page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
        await Expect(page.Locator(".dcc-form-saved")).ToHaveTextAsync("Saved.");

        // 3. The connections, each live once added.
        foreach (var c in AccessoriesTests.Read<ConnectionConfig>("connections")) {
            await GoAsync(page, "/add/connections");
            var form = page.Locator(".dcc-form");
            await TextAsync(form, "Id", c.Id);
            await Expect(form.GetByLabel("Kind of system", new() { Exact = true })).ToHaveValueAsync(c.Plugin);
            await SaveAsync(page, "/connections");
            await Expect(LinkLamp(page, c.Id)).ToHaveClassAsync(new Regex("dcc-lampdot--on"), new() { Timeout = 15_000 });
        }

        // 4. The locos, every field and function.
        foreach (var loco in AccessoriesTests.Read<LocoConfig>("locos")) await AddLocoAsync(page, loco);

        // 5. The accessories and routes, as defining them from the browser does.
        foreach (var s in AccessoriesTests.Read<SensorConfig>("sensors")) await AccessoriesTests.AddSensorAsync(page, s);
        foreach (var t in AccessoriesTests.Read<TurnoutConfig>("turnouts")) await AccessoriesTests.AddTurnoutAsync(page, t);
        foreach (var b in AccessoriesTests.Read<BlockConfig>("blocks")) await AccessoriesTests.AddBlockAsync(page, b);
        var signals = AccessoriesTests.Read<MastConfig>("signals");
        foreach (var m in signals) await AccessoriesTests.AddSignalAsync(page, m);
        foreach (var m in signals.Where(m => m.Rules is not null)) await AccessoriesTests.SetRulesAsync(page, m);
        foreach (var r in AccessoriesTests.Read<RouteConfig>("routes")) await AccessoriesTests.AddRouteAsync(page, r);

        await AccessoriesTests.AssertSameAsync<ConnectionConfig>(server, "connections");
        await AccessoriesTests.AssertSameAsync<LocoConfig>(server, "locos");
        await AccessoriesTests.AssertSameAsync<SensorConfig>(server, "sensors");
        await AccessoriesTests.AssertSameAsync<TurnoutConfig>(server, "turnouts");
        await AccessoriesTests.AssertSameAsync<BlockConfig>(server, "blocks");
        await AccessoriesTests.AssertSameAsync<MastConfig>(server, "signals");
        await AccessoriesTests.AssertSameAsync<RouteConfig>(server, "routes");
        await AccessoriesTests.AssertSameAsync<LightConfig>(server, "lights");
        var saved = await GetAsync(server, "/api/config/settings");
        Assert.Multiple(() => {
            Assert.That(saved.GetProperty("routeStepMs").GetInt32(), Is.EqualTo(400));
            Assert.That(saved.TryGetProperty("name", out var name) ? name.GetString() : null, Is.Null);
        });
    }

    [Test]
    public async Task A_switch_in_one_browser_is_followed_by_another() {
        var root = NewRoot();
        ServerProcess.CopyFolder(AccessoriesTests.Demo, Path.Combine(root, "demo"));
        CopyNamed(root, "other", "Other layout");
        await using var server = await ServerProcess.StartAsync(layoutsRoot: root, layout: "demo");
        var a = await NewPageAsync();
        var b = await NewPageAsync();
        await a.GotoAsync(server.Url + "/layouts");
        await b.GotoAsync(server.Url + "/status");
        await Expect(b.Locator(".dcc-switcher-name")).ToHaveTextAsync(server.LayoutName);

        await SwitchToAsync(a, "Other layout");

        await Expect(b.Locator(".dcc-switcher-name")).ToHaveTextAsync("Other layout", new() { Timeout = 5_000 });
        await Expect(a.Locator(".dcc-layout").Filter(new() { HasText = "Other layout" })).ToContainTextAsync("Loaded");
    }

    [Test]
    public async Task A_layout_that_fails_cannot_be_switched_to_and_says_why() {
        var root = NewRoot();
        ServerProcess.CopyFolder(AccessoriesTests.Demo, Path.Combine(root, "demo"));
        CopyNamed(root, "broken", "Broken layout");
        var turnouts = Path.Combine(root, "broken", "turnouts.json");
        File.WriteAllText(turnouts, File.ReadAllText(turnouts).Replace("\"connection\": \"sim\"", "\"connection\": \"nowhere\""));
        await using var server = await ServerProcess.StartAsync(layoutsRoot: root, layout: "demo");
        var page = await NewPageAsync();

        await page.GotoAsync(server.Url + "/layouts");

        var broken = page.Locator(".dcc-layout").Filter(new() { HasText = "Broken layout" });
        await Expect(broken).ToContainTextAsync(new Regex(@"\d+ problems?"));
        await Expect(broken.GetByRole(AriaRole.Button)).ToHaveTextAsync(["See problems"]); // no Switch
        await broken.GetByRole(AriaRole.Button, new() { Name = "See problems" }).ClickAsync();
        await Expect(page.Locator("tr.dcc-layout-problems")).ToContainTextAsync("nowhere");
    }

    // ---- steps

    private static async Task SwitchToAsync(IPage page, string name) {
        await page.GetByRole(AriaRole.Button, new() { Name = "Switch to " + name, Exact = true }).ClickAsync();
        var bar = page.Locator(".dcc-confirm-bar");
        await Expect(bar).ToContainTextAsync($"Switching stops every train and loads '{name}'.");
        await bar.GetByRole(AriaRole.Button, new() { Name = "Switch", Exact = true }).ClickAsync();
    }

    private static async Task AddLocoAsync(IPage page, LocoConfig loco) {
        await GoAsync(page, "/add/locos");
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Add a loco", Level = 1 })).ToBeVisibleAsync();
        var form = page.Locator(".dcc-form");
        await TextAsync(form, "Id", loco.Id);
        if (loco.Name is { } name) await TextAsync(form, "Name", name);
        if (loco.Road is { } road) await TextAsync(form, "Road", road);
        if (loco.RoadNumber is { } number) await form.GetByLabel("Number", new() { Exact = true }).First.FillAsync(number);
        await NumberAsync(form, "Address", loco.Address);
        Assert.That(loco.Long, Is.False, $"loco {loco.Id}: the test leaves 'Use a long address' as a new loco has it");
        await form.GetByLabel("Connection", new() { Exact = true }).SelectOptionAsync(loco.Connection ?? "");
        var rows = form.Locator(".dcc-function");
        var functions = loco.Functions ?? [];
        for (var i = 0; i < functions.Count; i++) {
            await form.GetByRole(AriaRole.Button, new() { Name = "Add a function", Exact = true }).ClickAsync();
            await Expect(rows).ToHaveCountAsync(i + 1);
            var row = rows.Nth(i);
            await Expect(row.GetByLabel("Number", new() { Exact = true })).ToHaveValueAsync(functions[i].Number.ToString(System.Globalization.CultureInfo.InvariantCulture));
            await row.GetByLabel("Label", new() { Exact = true }).FillAsync(functions[i].Label);
            if (functions[i].Momentary) await row.GetByLabel("Hold to use (momentary)", new() { Exact = true }).CheckAsync();
        }
        Assert.That((loco.Owner, loco.Era, loco.Status, loco.Tags, loco.Note), Is.EqualTo(((string?)null, (string?)null, (string?)null, (IReadOnlyList<string>?)null, (string?)null)),
            $"loco {loco.Id}: the test fills only what the demo sets");
        await SaveAsync(page, "/roster");
    }

    /// <summary>The connection's chip, saying <paramref name="state"/> first.</summary>
    /// <summary>The Link lamp on a connection's card (the Connections page, R4a): on while it is connected.</summary>
    internal static ILocator LinkLamp(IPage page, string id) =>
        page.Locator(".dcc-conn-card").Filter(new() { Has = page.Locator(".dcc-conn-name", new() { HasTextRegex = new Regex("^" + Regex.Escape(id) + "$") }) })
            .Locator(".dcc-ihead .dcc-lamp").First.Locator(".dcc-lampdot");

    internal static ILocator ConnectionChip(IPage page, string id, string state) =>
        page.GetByRole(AriaRole.Group, new() { NameRegex = new Regex("^Connection " + Regex.Escape(id) + ", " + Regex.Escape(state) + ",") });

    // ---- folders

    private static string NewRoot() {
        var root = Path.Combine(E2ERun.Output.Folder, "layouts", "root-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(root);
        return root;
    }

    /// <summary>A copy of the demo in <paramref name="root"/>/<paramref name="folder"/>, named <paramref name="name"/>.</summary>
    private static void CopyNamed(string root, string folder, string name) {
        var to = Path.Combine(root, folder);
        ServerProcess.CopyFolder(AccessoriesTests.Demo, to);
        var railway = Path.Combine(to, "railway.json");
        File.WriteAllText(railway, File.ReadAllText(railway).Replace("\"version\": 1,", $"\"version\": 1,\n  \"name\": \"{name}\","));
    }

    private async Task<IPage> NewPageAsync() {
        var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 1280, Height = 900 } });
        _contexts.Add(context);
        return await context.NewPageAsync();
    }
}
