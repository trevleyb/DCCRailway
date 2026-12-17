using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;
using static DCCRailway.Web.E2E.Forms;

namespace DCCRailway.Web.E2E;

/// <summary>
/// Defining the layout from the browser, against a real dcc-server on the simulator: the demo's accessories and routes added
/// through the forms to a folder that has none and read back through the API as equal to the sample files; a rename that
/// carries through to the routes and signals that name it; a removal the checker refuses; and a signal's "why" panel, live.
/// </summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class AccessoriesTests {
    internal static string Demo => Path.Combine(E2ERun.RepositoryRoot, "samples", "layout-demo");

    private readonly List<IBrowserContext> _contexts = [];

    [TearDown]
    public async Task CloseContextsAsync() {
        foreach (var context in _contexts) await context.DisposeAsync();
        _contexts.Clear();
    }

    [Test]
    public async Task The_demo_s_accessories_and_routes_added_from_the_browser_equal_the_sample_files() {
        await using var server = await ServerProcess.StartAsync(layoutFrom: WriteDemoSettingsOnly());
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/accessories");
        await Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToBeVisibleAsync();

        var sensors = Read<SensorConfig>("sensors");
        var turnouts = Read<TurnoutConfig>("turnouts");
        var blocks = Read<BlockConfig>("blocks");
        var signals = Read<MastConfig>("signals");
        var routes = Read<RouteConfig>("routes");

        foreach (var s in sensors) await AddSensorAsync(page, s);
        foreach (var t in turnouts) await AddTurnoutAsync(page, t);
        foreach (var b in blocks) await AddBlockAsync(page, b);
        // Each signal first without its rules: a rule names other signals, which the slot's choices offer only once they exist.
        foreach (var m in signals) await AddSignalAsync(page, m);
        foreach (var m in signals.Where(m => m.Rules is not null)) await SetRulesAsync(page, m);
        foreach (var r in routes) await AddRouteAsync(page, r);

        await AssertSameAsync<SensorConfig>(server, "sensors");
        await AssertSameAsync<TurnoutConfig>(server, "turnouts");
        await AssertSameAsync<BlockConfig>(server, "blocks");
        await AssertSameAsync<MastConfig>(server, "signals");
        await AssertSameAsync<RouteConfig>(server, "routes");
        await AssertSameAsync<LightConfig>(server, "lights");
    }

    [Test]
    public async Task Renaming_a_turnout_renames_it_in_the_routes_and_signals_that_name_it() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/accessories/turnouts/t1");
        var form = page.Locator(".dcc-form");
        await Expect(form.GetByLabel("Id", new() { Exact = true })).ToHaveValueAsync("t1");

        await TextAsync(form, "Id", "t10");
        await SaveAsync(page, "/accessories/turnouts");

        var routes = await GetAsync(server, "/api/routes");
        var signal = await GetAsync(server, "/api/signals/A-end");
        foreach (var id in new[] { "A-to-B", "A-to-C" }) {
            var route = routes.EnumerateArray().Single(r => r.GetProperty("id").GetString() == id);
            Assert.That(route.GetProperty("turnouts")[0].GetProperty("turnout").GetString(), Is.EqualTo("t10"), $"route {id}");
        }
        Assert.Multiple(async () => {
            Assert.That(signal.GetProperty("rules").GetProperty("turnout").GetString(), Is.EqualTo("t10"), "signal A-end");
            Assert.That(await StatusOfAsync(server, "/api/turnouts/t1"), Is.EqualTo(404));
        });
    }

    [Test]
    public async Task Removing_a_block_a_signal_names_is_refused_with_the_checker_s_words_and_the_block_stays() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/accessories/blocks/B");
        await Expect(page.GetByLabel("Id", new() { Exact = true })).ToHaveValueAsync("B");

        await page.GetByRole(AriaRole.Button, new() { Name = "Remove block", Exact = true }).ClickAsync();
        await page.Locator(".dcc-confirm-bar").GetByRole(AriaRole.Button, new() { Name = "Remove block", Exact = true }).ClickAsync();

        var refusal = page.GetByRole(AriaRole.Alert).Filter(new() { Has = page.GetByRole(AriaRole.Heading, new() { Name = "Not saved" }) });
        await Expect(refusal).ToContainTextAsync("signal 'A-end'");
        await Expect(page).ToHaveURLAsync(new Regex("/accessories/blocks/B$"));
        Assert.That(await StatusOfAsync(server, "/api/blocks/B"), Is.EqualTo(200));
    }

    [Test]
    public async Task A_signal_s_page_says_why_it_shows_what_it_shows_and_follows_the_layout_within_two_seconds() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/accessories/signals/before-A");
        var why = page.GetByRole(AriaRole.Region, new() { Name = "Why it shows this" });
        await Expect(why.Locator(".dcc-why-rule")).ToHaveTextAsync(new Regex("^Rule book demo, pattern block-signal, line \\d+$"));
        await Expect(why.Locator(".dcc-why-aspect")).ToHaveTextAsync(new Regex("^Clear, set by its rules"));

        await PostAsync(server, "/api/sim/blocks/A", """{"occupied":true}""");

        await Expect(why.Locator(".dcc-why-aspect")).ToHaveTextAsync(new Regex("^Stop, set by its rules"), new() { Timeout = 2_000 });
    }

    // ---- the forms, filled from a sample item

    internal static async Task AddSensorAsync(IPage page, SensorConfig s) {
        var form = await OpenAddAsync(page, "sensors", "sensor");
        await TextAsync(form, "Id", s.Id);
        if (s.Name is { } name) await TextAsync(form, "Name", name);
        if (s.Area is { } area) await TextAsync(form, "Area", area);
        await ChooseAsync(form, "Connection", s.Connection);
        if (s.Number is { } number) await NumberAsync(form, "Number", number);
        if (s.Kind is { Length: > 0 } kind) await TextAsync(form, "Kind", kind);
        await SaveAsync(page, "/accessories/sensors");
    }

    internal static async Task AddTurnoutAsync(IPage page, TurnoutConfig t) {
        var form = await OpenAddAsync(page, "turnouts", "turnout");
        await TextAsync(form, "Id", t.Id);
        if (t.Name is { } name) await TextAsync(form, "Name", name);
        if (t.Area is { } area) await TextAsync(form, "Area", area);
        await ChooseAsync(form, "Connection", t.Connection);
        await NumberAsync(form, "Address", t.Address);
        if (t.Note is { } note) await TextAsync(form, "Note", note);
        Assert.That((t.Startup, t.Feedback, t.FeedbackInvert, t.FeedbackSettleMs), Is.EqualTo(("normal", (string?)null, false, 500)),
            $"turnout {t.Id}: the test fills only what the demo sets; a new turnout starts with the rest");
        await SaveAsync(page, "/accessories/turnouts");
    }

    internal static async Task AddBlockAsync(IPage page, BlockConfig b) {
        var form = await OpenAddAsync(page, "blocks", "block");
        await TextAsync(form, "Id", b.Id);
        if (b.Name is { } name) await TextAsync(form, "Name", name);
        if (b.Area is { } area) await TextAsync(form, "Area", area);
        foreach (var sensor in b.Sensors) {
            var box = form.Locator(".dcc-check-list").GetByRole(AriaRole.Checkbox, new() { NameRegex = Item(sensor) });
            await box.ClickAsync();
            await Expect(box).ToBeCheckedAsync();
        }
        await SaveAsync(page, "/accessories/blocks");
    }

    /// <summary>A signal with its heads filled from the signal system and its output numbers typed; no rules yet.</summary>
    internal static async Task AddSignalAsync(IPage page, MastConfig m) {
        var form = await OpenAddAsync(page, "signals", "signal");
        await TextAsync(form, "Id", m.Id);
        if (m.Name is { } name) await TextAsync(form, "Name", name);
        if (m.Area is { } area) await TextAsync(form, "Area", area);
        await ChooseAsync(form, "Signal system", new Regex("^\\s*" + Regex.Escape(m.System) + " \\("));
        await form.GetByRole(AriaRole.Button, new() { Name = "Fill heads from the signal system" }).ClickAsync();

        var heads = form.Locator("fieldset.dcc-head");
        await Expect(heads).ToHaveCountAsync(m.Heads.Count);
        for (var i = 0; i < m.Heads.Count; i++) {
            var want = m.Heads[i];
            var head = heads.Nth(i);
            await Expect(head.GetByLabel("Head name", new() { Exact = true })).ToHaveValueAsync(want.Name);
            Assert.That((want.Driver, want.FlashPeriodMs, want.Style), Is.EqualTo(("lamp-outputs", 1000, (string?)null)), $"signal {m.Id} head {want.Name}");
            await ChooseAsync(head, "Connection", want.Connection);
            var rows = head.Locator(".dcc-lamp-row");
            await Expect(rows).ToHaveCountAsync(want.Lamps!.Count);
            for (var r = 0; r < want.Lamps.Count; r++) {
                var row = rows.Nth(r);
                var colour = await row.GetByLabel("Lamp colour", new() { Exact = true }).InputValueAsync();
                Assert.That(want.Lamps.ContainsKey(colour), Is.True, $"signal {m.Id} head {want.Name}: the system's lamp {colour}");
                await NumberAsync(row, "Output number", want.Lamps[colour]);
            }
        }
        await SaveAsync(page, "/accessories/signals");
    }

    internal static async Task SetRulesAsync(IPage page, MastConfig m) {
        await GoAsync(page, "/accessories/signals/" + m.Id);
        var form = page.Locator(".dcc-form");
        await Expect(form.GetByLabel("Id", new() { Exact = true })).ToHaveValueAsync(m.Id);
        await ChooseAsync(form, "Pattern", m.Rules![MastConfig.PatternKey]);
        foreach (var (slot, value) in m.Rules.Where(kv => kv.Key != MastConfig.PatternKey)) {
            var label = await form.Locator(".dcc-slot-row label").Filter(new() { HasTextRegex = new Regex("^" + Regex.Escape(slot) + " \\(") }).TextContentAsync();
            await ChooseAsync(form, label!.Trim(), Item(value));
        }
        await SaveAsync(page, "/accessories/signals");
    }

    internal static async Task AddRouteAsync(IPage page, RouteConfig r) {
        await GoAsync(page, "/add/routes");
        var form = page.Locator(".dcc-form");
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Add a route", Level = 1 })).ToBeVisibleAsync();
        await TextAsync(form, "Id", r.Id);
        if (r.Name is { } name) await TextAsync(form, "Name", name);
        if (r.Area is { } area) await TextAsync(form, "Area", area);
        if (r.From is { } from) await TextAsync(form, "From", from);
        if (r.To is { } to) await TextAsync(form, "To", to);
        var steps = form.Locator("li.dcc-step");
        for (var i = 0; i < r.Turnouts.Count; i++) {
            await form.GetByRole(AriaRole.Button, new() { Name = "Add a step", Exact = true }).ClickAsync();
            await Expect(steps).ToHaveCountAsync(i + 1);
            var step = steps.Nth(i);
            await ChooseAsync(step, "Turnout", Item(r.Turnouts[i].Turnout));
            await ChooseAsync(step, "Position", r.Turnouts[i].Position == "thrown" ? "Thrown" : "Normal");
        }
        await SaveAsync(page, "/routes");
    }

    private static async Task<ILocator> OpenAddAsync(IPage page, string kind, string noun) {
        await GoAsync(page, "/add/" + kind);
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Add a " + noun, Level = 1 })).ToBeVisibleAsync();
        return page.Locator(".dcc-form");
    }

    // ---- the sample files, and the API

    /// <summary>A config folder holding the demo's settings, connections, locos, signal systems and rule book, and nothing else.</summary>
    private static string WriteDemoSettingsOnly() {
        var folder = Path.Combine(E2ERun.Output.Folder, "layouts", "demo-settings-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(Path.Combine(folder, "rules"));
        foreach (var file in new[] { "railway.json", "connections.json", "locos.json", "signal-systems.json", Path.Combine("rules", "demo.rules") })
            File.Copy(Path.Combine(Demo, file), Path.Combine(folder, file));
        return folder;
    }

    internal static List<T> Read<T>(string kind) {
        var items = JsonNode.Parse(File.ReadAllText(Path.Combine(Demo, kind + ".json")), documentOptions: new() { CommentHandling = JsonCommentHandling.Skip })!["items"]!;
        return items.Deserialize<List<T>>(ApiJson.Options)!;
    }

    /// <summary>The kind as the server now has it equals the sample file, item by item in config order (object keys in any order).</summary>
    internal static async Task AssertSameAsync<T>(ServerProcess server, string kind) {
        var want = Read<T>(kind).Select(Normal).ToList();
        var got = (await GetAsync(server, "/api/" + kind)).Deserialize<List<T>>(ApiJson.Options)!.Select(Normal).ToList();
        Assert.That(got, Is.EqualTo(want), kind);

        static string Normal(T item) => Sorted(JsonSerializer.SerializeToNode(item, ApiJson.Options));
    }

    private async Task<IPage> NewPageAsync() {
        var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 1280, Height = 900 } });
        _contexts.Add(context);
        return await context.NewPageAsync();
    }
}
