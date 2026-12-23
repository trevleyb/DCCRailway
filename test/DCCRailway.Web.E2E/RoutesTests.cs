using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;
using static DCCRailway.Web.E2E.Forms;

namespace DCCRailway.Web.E2E;

/// <summary>
/// The Routes page's ladder grid on a real dcc-server, and the new pages on a phone: the Accessories list, the turnout and
/// signal forms and the Routes page with a grid fit 390 px without scrolling sideways, every control at least 44 px tall.
/// </summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class RoutesTests {
    private const int PhoneWidth = 390;
    private static readonly string[] Froms = ["Main 1", "Main 2", "Main 3"];
    private static readonly string[] Tos = ["Road 1", "Road 2", "Road 3", "Road 4"];

    private readonly List<IBrowserContext> _contexts = [];

    [TearDown]
    public async Task CloseContextsAsync() {
        foreach (var context in _contexts) await context.DisposeAsync();
        _contexts.Clear();
    }

    [Test]
    public async Task A_group_of_twelve_routes_shows_as_a_three_by_four_grid_and_a_tap_sets_one() {
        await using var server = await ServerProcess.StartAsync(layoutFrom: WriteLadderLayout());
        var page = await NewPageAsync(new ViewportSize { Width = 1280, Height = 900 });
        await page.GotoAsync(server.Url + "/routes");

        var grid = page.Locator("table.dcc-ladder").Filter(new() { Has = page.Locator("caption", new() { HasText = "Yard ladder" }) });
        await Expect(grid.Locator("thead th[scope=col]")).ToHaveTextAsync(["From", .. Tos]);
        await Expect(grid.Locator("tbody th[scope=row]")).ToHaveTextAsync(Froms);
        await Expect(grid.Locator("tbody td .dcc-chip")).ToHaveCountAsync(12);

        var cell = grid.Locator("tbody tr").Nth(1).Locator("td").Nth(2); // Main 2 to Road 3
        var chip = cell.GetByRole(AriaRole.Button, new() { NameRegex = new Regex("^Route r2-3[ ,]") });
        await Expect(chip.Locator(".dcc-chip-state")).ToHaveTextAsync("not set");

        await chip.ClickAsync();

        await Expect(chip.Locator(".dcc-chip-state")).ToHaveTextAsync("set");
        Assert.That((await GetAsync(server, "/api/turnouts")).EnumerateArray().Count(), Is.EqualTo(12));
    }

    [Test]
    public async Task On_a_phone_the_accessories_list_every_form_and_add_a_range_fit_and_every_control_is_44_px_tall() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync(new ViewportSize { Width = PhoneWidth, Height = 844 });
        await page.GotoAsync(server.Url + "/accessories");
        await Expect(page.Locator("table.dcc-list tbody tr").First).ToBeVisibleAsync();
        await AssertFitsAPhoneAsync(page, PhoneWidth, "the Accessories list");

        await GoAsync(page, "/accessories/turnouts/t1");
        await Expect(page.GetByLabel("Id", new() { Exact = true })).ToHaveValueAsync("t1");
        await AssertFitsAPhoneAsync(page, PhoneWidth, "the turnout form");

        await GoAsync(page, "/accessories/signals/A-end");
        await Expect(page.Locator(".dcc-why-rule")).ToBeVisibleAsync();
        await Expect(page.Locator(".dcc-slot-row")).ToHaveCountAsync(5);
        await AssertFitsAPhoneAsync(page, PhoneWidth, "the signal form");

        await GoAsync(page, "/accessories/sensors/A-occ");
        await Expect(page.GetByLabel("Id", new() { Exact = true })).ToHaveValueAsync("A-occ");
        await AssertFitsAPhoneAsync(page, PhoneWidth, "the sensor form");

        await GoAsync(page, "/accessories/blocks/A");
        await Expect(page.GetByLabel("Id", new() { Exact = true })).ToHaveValueAsync("A");
        await AssertFitsAPhoneAsync(page, PhoneWidth, "the block form");

        await GoAsync(page, "/add/lights");
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Add a light", Level = 1 })).ToBeVisibleAsync();
        await AssertFitsAPhoneAsync(page, PhoneWidth, "the light form");

        await GoAsync(page, "/routes/A-to-B");
        await Expect(page.Locator("li.dcc-step")).ToHaveCountAsync(2);
        await AssertFitsAPhoneAsync(page, PhoneWidth, "the route form and its steps");

        await GoAsync(page, "/add/turnouts/range");
        await TextAsync(page.Locator(".dcc-form"), "Id pattern", "yard-#");
        await NumberAsync(page.Locator(".dcc-form"), "How many", 4);
        await Expect(page.Locator("tr.dcc-range-row")).ToHaveCountAsync(4);
        await AssertFitsAPhoneAsync(page, PhoneWidth, "Add a range");
    }

    [Test]
    public async Task On_a_phone_the_routes_page_with_a_grid_fits_and_every_control_is_44_px_tall() {
        await using var server = await ServerProcess.StartAsync(layoutFrom: WriteLadderLayout());
        var page = await NewPageAsync(new ViewportSize { Width = PhoneWidth, Height = 844 });
        await page.GotoAsync(server.Url + "/routes");
        await Expect(page.Locator("table.dcc-ladder tbody td .dcc-chip")).ToHaveCountAsync(12);

        await AssertFitsAPhoneAsync(page, PhoneWidth, "the Routes page");
    }

    /// <summary>
    /// A config folder of one simulated connection, twelve turnouts and twelve routes in one group (Yard ladder), from each of
    /// three main lines to each of four roads: route r{from}-{to} throws turnout t{n}.
    /// </summary>
    private static string WriteLadderLayout() {
        var folder = Path.Combine(E2ERun.Output.Folder, "layouts", "ladder-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "railway.json"), "{\n  \"version\": 1,\n  \"routeStepMs\": 50\n}\n");
        File.WriteAllText(Path.Combine(folder, "connections.json"), """
            { "version": 1, "items": [ { "id": "sim", "plugin": "Simulator", "pollers": [], "stopOnDisconnect": false, "options": {} } ] }
            """);
        var turnouts = Enumerable.Range(1, 12).Select(n => new { id = "t" + n.ToString(CultureInfo.InvariantCulture), connection = "sim", address = n, startup = "normal", area = "Yard" });
        var routes = Froms.SelectMany((from, f) => Tos.Select((to, t) => new {
            id = $"r{f + 1}-{t + 1}",
            turnouts = new[] { new { turnout = "t" + (f * Tos.Length + t + 1).ToString(CultureInfo.InvariantCulture), position = "thrown" } },
            area = "Yard",
            group = "Yard ladder",
            from,
            to
        }));
        File.WriteAllText(Path.Combine(folder, "turnouts.json"), JsonSerializer.Serialize(new { version = 1, items = turnouts }));
        File.WriteAllText(Path.Combine(folder, "routes.json"), JsonSerializer.Serialize(new { version = 1, items = routes }));
        return folder;
    }

    private async Task<IPage> NewPageAsync(ViewportSize viewport) {
        var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = viewport });
        _contexts.Add(context);
        return await context.NewPageAsync();
    }
}
