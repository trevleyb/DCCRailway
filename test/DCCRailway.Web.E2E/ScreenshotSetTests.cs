using System.Net;
using Microsoft.Playwright;

namespace DCCRailway.Web.E2E;

/// <summary>
/// R10: the screenshot set of the finished refresh, for people to look through: every page (<see cref="EveryPageTests.Pages"/>)
/// on a computer (1300 wide, the whole page) and on a phone (390 wide, the whole page), with an index.html that shows each pair
/// side by side. Runs only when DCC_SCREENSHOT_SET=1, as it writes into docs/.
/// </summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class ScreenshotSetTests {
    private static string Folder => Path.Combine(E2ERun.RepositoryRoot, "docs", "superpowers", "screenshots", "2026-12-24-refresh");

    private static string FileName(string path) => (path.Length == 0 ? "home" : path.Replace('/', '-'));

    [Test]
    public async Task Every_page_on_a_computer_and_a_phone() {
        if (Environment.GetEnvironmentVariable("DCC_SCREENSHOT_SET") != "1") Assert.Ignore("set DCC_SCREENSHOT_SET=1 to write the screenshot set");
        Directory.CreateDirectory(Folder);
        await using var server = await ServerProcess.StartAsync();
        var sizes = new (string Name, BrowserNewContextOptions Options)[] {
            ("computer", new() { ViewportSize = new() { Width = 1300, Height = 900 } }),
            ("phone", new() { ViewportSize = new() { Width = 390, Height = 844 }, HasTouch = true, IsMobile = true, DeviceScaleFactor = 2 }),
        };
        foreach (var (name, options) in sizes) {
            await using var context = await E2ERun.Browser.NewContextAsync(options);
            var page = await context.NewPageAsync();
            foreach (var path in EveryPageTests.Pages) {
                await page.GotoAsync($"{server.Url}/{path}");
                await page.Locator(".dcc-frame > main :is(h1, h2)").First.WaitForAsync();
                await page.WaitForTimeoutAsync(800);
                await page.ScreenshotAsync(new() {
                    Path = Path.Combine(Folder, $"{FileName(path)}-{name}.jpg"), FullPage = true, Type = ScreenshotType.Jpeg, Quality = 82,
                });
            }
        }
        var rows = string.Join("\n", EveryPageTests.Pages.Select(p => $"""
            <section><h2>/{WebUtility.HtmlEncode(p)}</h2><div class="pair">
              <img src="{FileName(p)}-computer.jpg" alt="/{WebUtility.HtmlEncode(p)} on a computer" loading="lazy">
              <img class="phone" src="{FileName(p)}-phone.jpg" alt="/{WebUtility.HtmlEncode(p)} on a phone" loading="lazy">
            </div></section>
            """));
        await File.WriteAllTextAsync(Path.Combine(Folder, "index.html"), $$"""
            <!DOCTYPE html>
            <html lang="en"><head><meta charset="utf-8"><title>DCCRailway: every page after the refresh</title>
            <style>
              body { font: 15px system-ui, sans-serif; margin: 24px; background: #F2F4F8; color: #15202E; }
              section { margin: 0 0 40px; } h2 { font-size: 16px; margin: 0 0 8px; }
              .pair { display: flex; gap: 20px; align-items: flex-start; }
              img { width: 900px; max-width: 70%; border: 1px solid #D5DBE5; background: #fff; }
              img.phone { width: 260px; max-width: 25%; }
            </style></head><body>
            <h1>DCCRailway: every page after the refresh</h1>
            <p>Each page on a computer (1300 wide) and on a phone (390 wide), with the demo layout. Made by ScreenshotSetTests.</p>
            {{rows}}
            </body></html>
            """);
        Assert.That(Directory.GetFiles(Folder, "*.jpg"), Has.Length.EqualTo(EveryPageTests.Pages.Length * 2));
    }
}
