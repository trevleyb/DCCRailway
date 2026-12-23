using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;
using static DCCRailway.Web.E2E.SmokeTests;

namespace DCCRailway.Web.E2E;

/// <summary>
/// The Status board in a real browser against a real dcc-server on the simulator: the demo layout's areas ("Main line" and
/// "Yard"), search, a route set from the board, a block occupied and a connection faulted through the simulator, the attention
/// switch, reset all turnouts, and a phone-wide board of 300 turnouts. Every wait is one of Playwright's auto-waiting assertions.
/// </summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class StatusBoardTests {
    private static readonly ViewportSize Phone = new() { Width = 390, Height = 844 };

    /// <summary>The demo layout's items, by area: what the board must group under each area's heading.</summary>
    private static readonly (string Section, AriaRole Role, string Kind, string Area, string[] Ids)[] DemoAreas = [
        ("Turnouts", AriaRole.Button, "Turnout", "Main line", ["t1"]),
        ("Turnouts", AriaRole.Button, "Turnout", "Yard", ["t2"]),
        ("Routes", AriaRole.Button, "Route", "Main line", ["A-to-B"]),
        ("Routes", AriaRole.Button, "Route", "Yard", ["A-to-C"]),
        ("Blocks", AriaRole.Group, "Block", "Main line", ["A", "B", "D"]),
        ("Blocks", AriaRole.Group, "Block", "Yard", ["C", "E", "stall-1", "stall-2", "stall-3", "stall-4", "stall-5", "stall-6", "stall-7", "stall-8", "stall-9", "coal-road"]),
        ("Signals", AriaRole.Group, "Signal", "Main line", ["before-A", "A-end", "B-end", "D-end"]),
        ("Signals", AriaRole.Group, "Signal", "Yard", ["C-end", "E-end"])
    ];

    private readonly List<IBrowserContext> _contexts = [];

    [TearDown]
    public async Task CloseContextsAsync() {
        foreach (var context in _contexts) await context.DisposeAsync();
        _contexts.Clear();
    }

    [Test]
    public async Task The_demo_board_groups_by_area_and_a_search_narrows_it_and_stays_in_the_address() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/status");
        await Expect(Chip(page, "t2")).ToContainTextAsync("closed");

        var areas = page.GetByRole(AriaRole.Group, new() { Name = "Area", Exact = true }).GetByRole(AriaRole.Button);
        await Expect(areas).ToHaveTextAsync(["All", "Main line", "Yard"]);
        await Expect(areas.First).ToHaveAttributeAsync("aria-pressed", "true");
        foreach (var (section, role, kind, area, ids) in DemoAreas) {
            var group = AreaGroup(page, section, area);
            await Expect(Items(group, role, kind)).ToHaveCountAsync(ids.Length);
            foreach (var id in ids) await Expect(Item(group, role, kind, id)).ToBeVisibleAsync();
        }
        var connections = Section(page, "Connections");
        await Expect(Item(connections, AriaRole.Group, "Connection", "sim")).ToBeVisibleAsync();
        await Expect(Item(connections, AriaRole.Group, "Connection", "simB")).ToBeVisibleAsync();
        await Expect(Section(page, "Lights")).ToHaveCountAsync(0); // the demo has no lights

        await page.GetByRole(AriaRole.Searchbox, new() { Name = "Search" }).FillAsync("t2");

        await Expect(Chip(page, "t1")).ToHaveCountAsync(0);
        await Expect(Chip(page, "t2")).ToBeVisibleAsync();
        await Expect(page.Locator(".dcc-chip")).ToHaveCountAsync(1); // turnout t2, and nothing else on the board
        await Expect(Section(page, "Turnouts").Locator(".dcc-section-count")).ToHaveTextAsync("1 of 2");
        await Expect(Section(page, "Blocks")).ToContainTextAsync("Nothing here matches");
        await Expect(page).ToHaveURLAsync(new Regex(@"/status\?q=t2$"));

        await page.ReloadAsync();

        await Expect(Chip(page, "t2")).ToContainTextAsync("closed");
        await Expect(page.GetByRole(AriaRole.Searchbox, new() { Name = "Search" })).ToHaveValueAsync("t2");
        await Expect(page.Locator(".dcc-chip")).ToHaveCountAsync(1);
        await Expect(page).ToHaveURLAsync(new Regex(@"/status\?q=t2$"));
    }

    [Test]
    public async Task A_route_set_on_the_board_shows_set_and_its_turnouts_move_in_a_second_browser() {
        await using var server = await ServerProcess.StartAsync();
        var a = await NewPageAsync();
        await RecordNotificationsAsync(a);
        await a.GotoAsync(server.Url + "/status");
        var b = await NewPageAsync();
        await b.GotoAsync(server.Url + "/status");
        await Expect(Chip(b, "t2")).ToContainTextAsync("closed"); // B's event stream is connected (see SmokeTests' first test)
        var routeA = Item(a, AriaRole.Button, "Route", "A-to-B");
        await Expect(routeA.Locator(".dcc-chip-state")).ToHaveTextAsync("not set");

        await routeA.ClickAsync(); // A to B: t1 normal (closed, as it is), t2 thrown

        await Expect(routeA.Locator(".dcc-chip-state")).ToHaveTextAsync("set");
        await Expect(Chip(b, "t2")).ToContainTextAsync("thrown");
        await Expect(Chip(b, "t1")).ToContainTextAsync("closed");
        await Expect(Item(b, AriaRole.Button, "Route", "A-to-B").Locator(".dcc-chip-state")).ToHaveTextAsync("set");
        await Expect(Item(b, AriaRole.Button, "Route", "A-to-C").Locator(".dcc-chip-state")).ToHaveTextAsync("not set");
        Assert.That(await NotificationsAsync(a), Is.Empty, "notifications shown during the test");
    }

    [Test]
    public async Task A_block_occupied_through_the_simulator_says_occupied_within_two_seconds_in_two_browsers() {
        await using var server = await ServerProcess.StartAsync();
        var a = await NewPageAsync();
        await a.GotoAsync(server.Url + "/status");
        var b = await NewPageAsync();
        await b.GotoAsync(server.Url + "/status");
        var blockA = Item(a, AriaRole.Group, "Block", "C");
        var blockB = Item(b, AriaRole.Group, "Block", "C");
        await Expect(blockA).ToBeVisibleAsync();
        await Expect(blockB).ToBeVisibleAsync();
        await Expect(blockA).Not.ToContainTextAsync("occupied");

        await PostAsync(server, "/api/sim/blocks/C", """{"occupied":true}""");

        var withinTwoSeconds = new LocatorAssertionsToContainTextOptions { Timeout = 2_000 };
        await Expect(blockA).ToContainTextAsync("occupied", withinTwoSeconds);
        await Expect(blockB).ToContainTextAsync("occupied", withinTwoSeconds);
        await Expect(blockA).ToHaveAccessibleNameAsync("Block C Block C, occupied");
    }

    [Test]
    public async Task Only_what_needs_attention_shows_a_connection_only_when_it_needs_it() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/status");
        var connections = Section(page, "Connections");
        // The state word exactly (ToHaveText matches the whole text): "connected", never "disconnected".
        await Expect(Item(connections, AriaRole.Group, "Connection", "simB").Locator(".dcc-chip-state").First).ToHaveTextAsync("connected");

        await page.GetByRole(AriaRole.Switch, new() { Name = "Only what needs attention" }).CheckAsync();

        // On a fresh simulator the power is not known until it is set: both connections need attention.
        await Expect(page).ToHaveURLAsync(new Regex(@"/status\?attention=1$"));
        await Expect(Item(connections, AriaRole.Group, "Connection", "sim")).ToContainTextAsync("power not known");
        await Expect(Item(connections, AriaRole.Group, "Connection", "simB")).ToContainTextAsync("power not known");

        await PostAsync(server, "/api/power", """{"on":true}""");

        await Expect(connections).ToContainTextAsync("Nothing here matches");
        await Expect(Items(connections, AriaRole.Group, "Connection")).ToHaveCountAsync(0);
        await Expect(connections.Locator(".dcc-section-count")).ToHaveTextAsync("0 of 2");

        await PostAsync(server, "/api/sim/connections/simB/fault", "{}");

        var simB = Item(connections, AriaRole.Group, "Connection", "simB");
        await Expect(simB).ToContainTextAsync("faulted");
        await Expect(Item(connections, AriaRole.Group, "Connection", "sim")).ToHaveCountAsync(0);
        await Expect(connections.Locator(".dcc-section-count")).ToHaveTextAsync("1 of 2");
    }

    [Test]
    public async Task Reset_all_turnouts_asks_first_then_both_demo_turnouts_read_closed() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync();
        await RecordNotificationsAsync(page);
        await page.GotoAsync(server.Url + "/status");
        foreach (var id in new[] { "t1", "t2" }) {
            await Expect(Chip(page, id)).ToContainTextAsync("closed");
            await Chip(page, id).ClickAsync();
            await Expect(Chip(page, id)).ToContainTextAsync("thrown");
        }

        await page.GetByRole(AriaRole.Button, new() { Name = "Reset all turnouts" }).ClickAsync();
        var bar = page.GetByRole(AriaRole.Group, new() { Name = "Move all 2 turnouts to their start-up positions?" });
        await Expect(bar).ToBeVisibleAsync();
        await Expect(Chip(page, "t1")).ToContainTextAsync("thrown"); // nothing moves before the answer
        await bar.GetByRole(AriaRole.Button, new() { Name = "Reset turnouts" }).ClickAsync();

        await Expect(bar).ToHaveCountAsync(0);
        await Expect(Chip(page, "t1")).ToContainTextAsync("closed");
        await Expect(Chip(page, "t2")).ToContainTextAsync("closed");
        Assert.That(await NotificationsAsync(page), Is.Empty, "notifications shown during the test");
    }

    /// <summary>On a desktop each chip is as wide as its words: no id or name on the demo board is cut short.</summary>
    [Test]
    public async Task On_a_desktop_every_name_on_the_demo_board_shows_in_full() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/status");
        await Expect(Chip(page, "t2")).ToContainTextAsync("closed");
        await Expect(Item(page, AriaRole.Group, "Signal", "E-end")).ToBeVisibleAsync();

        var cut = await page.EvaluateAsync<string[]>("""
            () => [...document.querySelectorAll(".dcc-chip-title")]
                .filter(t => t.scrollWidth > t.clientWidth)
                .map(t => `${t.textContent}: ${t.scrollWidth} px of words in ${t.clientWidth} px`)
            """);
        var titles = await page.Locator(".dcc-chip-title").CountAsync();

        Assert.That(titles, Is.GreaterThan(0), "chip titles on the board");
        Assert.That(cut, Is.Empty, "names cut short on a 1280 px screen");
    }

    /// <summary>
    /// The chips with the longest words a static chip shows: a faulted connection with its power not known, and a signal held at
    /// its longest aspect whose connection then faults ("Medium to Approach", "held", "out of step").
    /// </summary>
    [Test]
    public async Task On_a_phone_the_longest_chip_words_fit_and_every_chip_is_finger_sized() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync(Phone);
        await page.GotoAsync(server.Url + "/status");
        await Expect(Chip(page, "t2")).ToContainTextAsync("closed");

        // Held while its connection works; then the connection faults, and what the mast shows is no longer known to be what it
        // wants: held, and out of step.
        await PostAsync(server, "/api/signals/before-A/hold", """{"aspect":"Medium to Approach"}""");
        await Expect(Item(page, AriaRole.Group, "Signal", "before-A")).ToContainTextAsync("held");
        await PostAsync(server, "/api/sim/connections/sim/fault", "{}");

        await Expect(Item(page, AriaRole.Group, "Connection", "sim")).ToContainTextAsync("faulted");
        await Expect(Item(page, AriaRole.Group, "Connection", "sim")).ToContainTextAsync("power not known");
        var signal = Item(page, AriaRole.Group, "Signal", "before-A");
        await Expect(signal).ToHaveAccessibleNameAsync("Signal before-A, Medium to Approach, held, out of step");
        Directory.CreateDirectory(E2ERun.ScreenshotFolder);
        await Screenshot(page, "status-phone-longest-words.png");

        await AssertFitsAPhoneAsync(page);
    }

    [Test]
    public async Task On_a_phone_a_board_of_300_turnouts_in_10_areas_does_not_scroll_sideways_and_every_chip_is_finger_sized() {
        await using var server = await ServerProcess.StartAsync(layoutFrom: WriteLayoutOf300Turnouts());
        var page = await NewPageAsync(Phone);
        await page.GotoAsync(server.Url + "/status");
        await Expect(Chip(page, "t300")).ToContainTextAsync("closed");
        await Expect(Section(page, "Turnouts").Locator(".dcc-area-group h3")).ToHaveCountAsync(10);
        await Expect(page.Locator(".dcc-chip")).ToHaveCountAsync(301); // 300 turnouts and the connection
        Directory.CreateDirectory(E2ERun.ScreenshotFolder);
        // The phone's screen at the top and at the end, not the whole page: Chrome's full-page capture of a page this tall comes
        // back with its tiles out of order.
        await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(E2ERun.ScreenshotFolder, "status-phone-300-turnouts.png") });
        await Chip(page, "t300").ScrollIntoViewIfNeededAsync();
        await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(E2ERun.ScreenshotFolder, "status-phone-300-turnouts-end.png") });

        await AssertFitsAPhoneAsync(page);
    }

    /// <summary>The document does not scroll sideways, every chip is at least 44 px tall, and none is wider than its words allow.</summary>
    private static async Task AssertFitsAPhoneAsync(IPage page) {
        var scrollWidth = await page.EvaluateAsync<int>("document.documentElement.scrollWidth");
        var chips = await page.EvaluateAsync<JsonElement>("""
            () => [...document.querySelectorAll(".dcc-chip")].map(c => {
                const r = c.getBoundingClientRect();
                return { name: c.getAttribute("aria-label"), height: r.height, right: r.right, overflow: c.scrollWidth - c.clientWidth };
            })
            """);
        var all = chips.EnumerateArray().Select(c => (Name: c.GetProperty("name").GetString(), Height: c.GetProperty("height").GetDouble(),
                                                         Right: c.GetProperty("right").GetDouble(), Overflow: c.GetProperty("overflow").GetDouble())).ToList();
        Assert.Multiple(() => {
            Assert.That(scrollWidth, Is.EqualTo(Phone.Width), "the page is wider than the phone's screen");
            Assert.That(all, Is.Not.Empty, "chips on the board");
            Assert.That(all.Where(c => c.Height < 44).Select(c => $"{c.Name}: {c.Height} px"), Is.Empty, "chips under 44 px tall");
            Assert.That(all.Where(c => c.Right > Phone.Width).Select(c => $"{c.Name}: right edge at {c.Right} px"), Is.Empty, "chips past the screen's edge");
            Assert.That(all.Where(c => c.Overflow > 0).Select(c => $"{c.Name}: {c.Overflow} px"), Is.Empty, "chips whose words overflow them");
        });
    }

    /// <summary>
    /// Writes a config folder of one simulated connection and 300 turnouts (t1 to t300, closed at start-up), 30 in each of 10
    /// areas, each named; returns the folder.
    /// </summary>
    private static string WriteLayoutOf300Turnouts() {
        var folder = Path.Combine(E2ERun.Output.Folder, "layouts", "turnouts-300-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "railway.json"), "{\n  \"version\": 1,\n  \"routeStepMs\": 400\n}\n");
        File.WriteAllText(Path.Combine(folder, "connections.json"), """
            { "version": 1, "items": [ { "id": "sim", "plugin": "Simulator", "pollers": [], "stopOnDisconnect": false, "options": {} } ] }
            """);
        string[] areas = ["North yard", "South yard", "Engine terminal", "Main line east", "Main line west",
                          "Harbour branch", "Quarry branch", "Passenger station", "Freight sidings", "Staging"];
        var turnouts = Enumerable.Range(1, 300).Select(n => new {
            id = "t" + n.ToString(CultureInfo.InvariantCulture),
            connection = "sim",
            address = n,
            startup = "normal",
            name = $"{areas[(n - 1) / 30]} ladder {(n - 1) % 30 + 1}",
            area = areas[(n - 1) / 30]
        });
        File.WriteAllText(Path.Combine(folder, "turnouts.json"), JsonSerializer.Serialize(new { version = 1, items = turnouts }));
        return folder;
    }

    private async Task<IPage> NewPageAsync(ViewportSize? viewport = null) {
        var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = viewport ?? new ViewportSize { Width = 1280, Height = 800 } });
        _contexts.Add(context);
        return await context.NewPageAsync();
    }

    private static ILocator Section(IPage page, string title) => page.GetByRole(AriaRole.Region, new() { Name = title, Exact = true });

    /// <summary>The group under a section's area heading (an h3).</summary>
    private static ILocator AreaGroup(IPage page, string section, string area) =>
        Section(page, section).Locator(".dcc-area-group").Filter(new() { Has = page.GetByRole(AriaRole.Heading, new() { NameRegex = new System.Text.RegularExpressions.Regex("^" + System.Text.RegularExpressions.Regex.Escape(area) + @"(, \d+)?$"), Level = 3 }) });

    /// <summary>An item's chip, by its accessible name: the kind, the id, then its name or its state.</summary>
    private static ILocator Item(IPage page, AriaRole role, string kind, string id) => page.GetByRole(role, new() { NameRegex = ItemName(kind, Regex.Escape(id)) });

    private static ILocator Item(ILocator scope, AriaRole role, string kind, string id) => scope.GetByRole(role, new() { NameRegex = ItemName(kind, Regex.Escape(id)) });

    /// <summary>Every chip of a kind in <paramref name="scope"/>.</summary>
    private static ILocator Items(ILocator scope, AriaRole role, string kind) => scope.GetByRole(role, new() { NameRegex = ItemName(kind, @"\S+") });

    private static Regex ItemName(string kind, string idPattern) => new("^" + kind + " " + idPattern + "[ ,]");

    private static async Task PostAsync(ServerProcess server, string path, string json) {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        using var reply = await http.PostAsync(server.Url + path, new StringContent(json, Encoding.UTF8, "application/json"));
        Assert.That(reply.IsSuccessStatusCode, Is.True, $"POST {path} answered {(int)reply.StatusCode}: {await reply.Content.ReadAsStringAsync()}");
    }
}
