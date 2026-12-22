using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace DCCRailway.Web.E2E;

/// <summary>Phase 8's end against a real dcc-server and the simulator's programming track, with the test decoder files.</summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class DecoderTests {
    private readonly List<IBrowserContext> _contexts = [];

    [TearDown]
    public async Task CloseContextsAsync() {
        foreach (var context in _contexts) await context.DisposeAsync();
        _contexts.Clear();
    }

    private static ILocator Value(IPage page, string item) => page.Locator($"tr[data-item='{item}'] .dcc-decoder-value-text");

    private static Task ReadAllAsync(IPage page) => page.GetByRole(AriaRole.Button, new() { Name = "Read all", Exact = true }).ClickAsync();

    [Test]
    public async Task The_spec_s_end_of_phase_8() {
        await using var server = await ServerProcess.StartAsync(decoders: Path.Combine(E2ERun.RepositoryRoot, "test", "fixtures", "jmri", "xml", "decoders"));
        var page = await NewPageAsync();
        await page.GotoAsync(server.Url + "/roster/gp9/decoder");

        await page.GetByRole(AriaRole.Button, new() { Name = "Identify", Exact = true }).ClickAsync();
        await Expect(page.Locator(".dcc-decoder-identify")).ToHaveTextAsync("No decoder file in your folder matches manufacturer 13, version 1");

        await page.Locator("select#dcc-decoder-choice").SelectOptionAsync(new SelectOptionValue { Label = "Test Works Sounder S1" });
        await ReadAllAsync(page);
        await Expect(Value(page, "Short Address")).ToHaveTextAsync("3");
        await Expect(Value(page, "Accel")).ToHaveTextAsync("0");

        await page.Locator("input.dcc-decoder-note").FillAsync("as bought");
        await page.Locator("input.dcc-decoder-note").DispatchEventAsync("change");
        await page.GetByRole(AriaRole.Button, new() { Name = "Save a copy", Exact = true }).ClickAsync();
        await Expect(page.Locator(".dcc-decoder-copies li")).ToHaveCountAsync(1);

        await SetAsync(page, "Short Address", "5");
        await SetAsync(page, "Accel", "12");
        await Expect(page.Locator(".dcc-decoder-changes li .dcc-decoder-change")).ToHaveTextAsync(["Short address: 3 → 5", "Momentum when speeding up: 0 → 12"]);

        await page.GetByRole(AriaRole.Button, new() { Name = "Write 2 changes", Exact = true }).ClickAsync();
        await Expect(page.Locator(".dcc-decoder-written")).ToHaveTextAsync("Written: CV 1, CV 3");
        await ReadAllAsync(page);
        await Expect(Value(page, "Short Address")).ToHaveTextAsync("5");
        await Expect(Value(page, "Accel")).ToHaveTextAsync("12");

        await page.Locator(".dcc-decoder-copies li").GetByRole(AriaRole.Button, new() { Name = "Restore", Exact = true }).ClickAsync();
        await Expect(page.Locator(".dcc-decoder-changes li .dcc-decoder-change")).ToHaveTextAsync(["Short address: 5 → 3", "Momentum when speeding up: 12 → 0"]);
        await page.GetByRole(AriaRole.Button, new() { Name = "Write 2 changes", Exact = true }).ClickAsync();
        await Expect(page.Locator(".dcc-decoder-written")).ToHaveTextAsync("Written: CV 1, CV 3");

        await ReadAllAsync(page);
        await Expect(Value(page, "Short Address")).ToHaveTextAsync("3");
        await Expect(Value(page, "Accel")).ToHaveTextAsync("0");
    }

    private static async Task SetAsync(IPage page, string item, string value) {
        var box = page.Locator($"tr[data-item='{item}'] input.dcc-decoder-edit");
        await box.FillAsync(value);
        await box.DispatchEventAsync("change");
    }

    private async Task<IPage> NewPageAsync() {
        var context = await E2ERun.Browser.NewContextAsync();
        _contexts.Add(context);
        return await context.NewPageAsync();
    }
}
