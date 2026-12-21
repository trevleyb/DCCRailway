using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;
using static DCCRailway.Web.E2E.Forms;

namespace DCCRailway.Web.E2E;

/// <summary>Rolling stock and trains against a real dcc-server: a car added, a train built by dragging and with buttons,
/// a block tagged with a train, and a train's page on a phone.</summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class RollingStockTests {
    private readonly List<IBrowserContext> _contexts = [];

    [TearDown]
    public async Task CloseContextsAsync() {
        foreach (var context in _contexts) await context.DisposeAsync();
        _contexts.Clear();
    }

    [Test]
    public async Task A_car_added_on_its_page_is_in_the_rolling_stock() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/stock");
        await page.GetByRole(AriaRole.Link, new() { Name = "Add a car", Exact = true }).ClickAsync();
        var form = page.Locator(".dcc-form");

        await TextAsync(form, "Id", "gon-5");
        await TextAsync(form, "Type", "gondola");
        await TextAsync(form, "Road", "CN");
        await TextAsync(form, "Number", "135");
        await TextAsync(form, "Length (mm)", "110");
        await SaveAsync(page, "/stock");

        await Expect(page.Locator(".dcc-stock-row", new() { HasText = "gon-5" })).ToContainTextAsync("CN 135");
        var car = await GetAsync(server, "/api/stock/gon-5");
        Assert.That((car.GetProperty("type").GetString(), car.GetProperty("length").GetDouble()), Is.EqualTo(("gondola", 110.0)));
    }

    [Test]
    public async Task A_train_built_by_dragging_and_with_buttons_is_saved_in_order() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/trains");
        await Expect(page.Locator(".dcc-train-row", new() { HasText = "local" })).ToContainTextAsync("gp9 + 4 cars");
        await page.GetByRole(AriaRole.Link, new() { Name = "Add a train", Exact = true }).ClickAsync();
        await TextAsync(page.Locator(".dcc-form"), "Id", "yard-job");
        var available = page.Locator("ul.dcc-train-available");
        var locos = page.Locator("ol.dcc-train-locos");
        var cars = page.Locator("ol.dcc-train-cars");

        await available.Locator("li[data-id='switcher']").DragToAsync(locos);
        await Expect(locos.Locator("li")).ToHaveCountAsync(1);
        await available.Locator("li[data-id='bx-40517']").DragToAsync(cars);
        await Expect(cars.Locator("li")).ToHaveCountAsync(1);
        await page.GetByRole(AriaRole.Button, new() { Name = "Add fl-77", Exact = true }).ClickAsync();
        await cars.Locator("li[data-id='fl-77']").DragToAsync(cars.Locator("li[data-id='bx-40517']"));
        await Expect(cars.Locator("li")).ToHaveCountAsync(2);
        await Expect(cars.Locator("li").First).ToHaveAttributeAsync("data-id", "fl-77");
        await SaveAsync(page, "/trains");

        var train = await GetAsync(server, "/api/trains/yard-job");
        Assert.That(train.GetProperty("locos").EnumerateArray().Select(e => e.GetString()), Is.EqualTo(new[] { "switcher" }));
        Assert.That(train.GetProperty("stock").EnumerateArray().Select(e => e.GetString()), Is.EqualTo(new[] { "fl-77", "bx-40517" }));
    }

    [Test]
    public async Task Focus_stays_on_the_moved_car() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/trains/local");
        var cars = page.Locator("ol.dcc-train-cars");
        await Expect(cars.Locator("li")).ToHaveCountAsync(4);

        await page.GetByRole(AriaRole.Button, new() { Name = "Move tk-9011 up", Exact = true }).FocusAsync();
        await page.Keyboard.PressAsync("Enter");

        await Expect(cars.Locator("li").Nth(1)).ToHaveAttributeAsync("data-id", "tk-9011");
        Assert.That(await page.EvaluateAsync<string>("document.activeElement.getAttribute('aria-label')"), Is.EqualTo("Move tk-9011 up"));
    }

    [Test]
    public async Task A_block_tagged_with_a_train_shows_its_name() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/run");
        var block = page.GetByRole(AriaRole.Button, new() { Name = "Block B, clear", Exact = true }).First;
        await Expect(block).ToBeVisibleAsync();

        await block.ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Tag a train in block B" }).ClickAsync(); // a tap shows the path first
        var form = page.GetByRole(AriaRole.Dialog, new() { Name = "Block B" });
        await form.GetByLabel("Train", new() { Exact = true }).SelectOptionAsync("local");
        await Expect(form.GetByLabel("Train tag")).ToHaveValueAsync("Local");
        await form.GetByRole(AriaRole.Button, new() { Name = "Set tag" }).ClickAsync();

        await Expect(page.Locator(".dcc-panel-tag")).ToHaveTextAsync("Local");
    }

    [Test]
    public async Task A_trains_page_fits_a_phone() {
        await using var server = await ServerProcess.StartAsync();
        var page = await NewPageAsync(new ViewportSize { Width = 390, Height = 844 });
        await page.GotoAsync(server.Url + "/trains/local");
        await Expect(page.Locator("ol.dcc-train-cars li")).ToHaveCountAsync(4);

        await AssertFitsAPhoneAsync(page, 390, "a train's page");
        await page.GotoAsync(server.Url + "/stock");
        await Expect(page.Locator(".dcc-stock-row")).ToHaveCountAsync(6);
        await AssertFitsAPhoneAsync(page, 390, "the rolling stock");
    }

    private async Task<IPage> NewPageAsync(ViewportSize? viewport = null) {
        var context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = viewport ?? new ViewportSize { Width = 1280, Height = 900 } });
        _contexts.Add(context);
        return await context.NewPageAsync();
    }
}
