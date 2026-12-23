using Microsoft.Playwright;

namespace DCCRailway.Web.E2E;

/// <summary>What one comparison found: both sizes, and how many pixels differ by more than the tolerance.</summary>
internal sealed record Comparison(int Width, int Height, int ActualWidth, int ActualHeight, long Differing) {
    public bool SameSize => Width == ActualWidth && Height == ActualHeight;
    public double Share => !SameSize ? 1 : Width == 0 || Height == 0 ? 0 : (double)Differing / ((long)Width * Height);
}

/// <summary>
/// Screenshot checks: a steady full-page screenshot (fonts loaded, animations off, caret hidden, the random layout name and
/// any other changing part masked) compared with a baseline PNG in <c>baselines/&lt;system&gt;/</c>. Fonts render
/// differently on each system, so each keeps its own baselines; a system with none skips. The PNGs are decoded and compared
/// in the browser, so no image library is needed. A difference fails and writes <c>{name}-actual.png</c> and
/// <c>{name}-diff.png</c> to the screenshots folder; <c>DCC_UPDATE_SCREENSHOTS=1</c> writes the baseline instead, when it would fail.
/// </summary>
internal static class ScreenshotCheck {
    public const string UpdateVariable = "DCC_UPDATE_SCREENSHOTS";

    /// <summary>Two pixels match when no channel differs by more than this (out of 255): room for anti-aliasing.</summary>
    public const int Tolerance = 16;

    /// <summary>A check passes when at most this share of the pixels differ: 126 pixels at 1400×900, 33 on a phone. Unchanged
    /// runs differ by at most 5; squaring the buttons' corners changes about 750.</summary>
    public const double MaxShare = 0.0001;

    /// <summary>"mac", "linux" or "windows".</summary>
    public static string System { get; } =
        OperatingSystem.IsMacOS() ? "mac" : OperatingSystem.IsWindows() ? "windows" : "linux";

    public static async Task MatchAsync(IPage page, string name, IEnumerable<ILocator>? mask = null, string? baselines = null, string? screenshots = null) {
        baselines ??= E2ERun.BaselineFolder;
        screenshots ??= E2ERun.ScreenshotFolder;
        var updating = Environment.GetEnvironmentVariable(UpdateVariable) == "1";
        if (!updating && !Directory.Exists(baselines))
            Assert.Ignore($"{name}: no screenshot baselines for this system ({baselines}); run with {UpdateVariable}=1 to make them.");

        await page.EvaluateAsync("() => document.fonts.ready");
        var options = new PageScreenshotOptions {
            FullPage = true,
            Animations = ScreenshotAnimations.Disabled,
            Caret = ScreenshotCaret.Hide,
            Mask = [page.Locator(".dcc-switcher-name"), page.Locator(".dcc-clock"), .. mask ?? []],
            MaskColor = "#FF00FF",
            // The layout's name is random in the tests: a fixed width, so its mask is the same box every run.
            Style = ".dcc-switcher-name { display: inline-block !important; width: 10rem !important; overflow: hidden !important; white-space: nowrap !important; }"
        };
        var actual = await SteadyAsync(page, name, options);

        var baseline = Path.Combine(baselines, name + ".png");
        if (updating) {
            // Only a baseline that would fail is written: an unchanged page's few pixels of noise are not churn for git.
            if (File.Exists(baseline) && await PassesAsync(await File.ReadAllBytesAsync(baseline), actual)) return;
            Directory.CreateDirectory(baselines);
            await File.WriteAllBytesAsync(baseline, actual);
            return;
        }

        Directory.CreateDirectory(screenshots);
        var actualPath = Path.Combine(screenshots, name + "-actual.png");
        if (!File.Exists(baseline)) {
            await File.WriteAllBytesAsync(actualPath, actual);
            throw new AssertionException($"{name}: there is no baseline {baseline}; the screenshot is {actualPath}. " +
                        $"If it looks right, run with {UpdateVariable}=1 (scripts/test.sh --update-screenshots) and commit it.");
        }

        var diffPath = Path.Combine(screenshots, name + "-diff.png");
        File.Delete(diffPath); // an older run's: a size change writes none, and must not leave one that no longer fits
        Comparison comparison;
        try {
            comparison = await CompareAsync(await File.ReadAllBytesAsync(baseline), actual, diffPath);
        } catch (PlaywrightException ex) {
            await File.WriteAllBytesAsync(actualPath, actual);
            throw new AssertionException($"{name}: the baseline {baseline} cannot be read as a picture (empty, half-merged, or a Git LFS " +
                                         $"pointer?): {ex.Message.Split('\n')[0]} The screenshot is {actualPath}; run with {UpdateVariable}=1 to remake it.");
        }
        if (comparison.SameSize && comparison.Share <= MaxShare) {
            File.Delete(actualPath);
            File.Delete(diffPath);
            return;
        }

        await File.WriteAllBytesAsync(actualPath, actual);
        var what = comparison.SameSize
            ? $"{comparison.Share:P2} of pixels differ (allowed {MaxShare:P2}); see {actualPath} and {diffPath}."
            : $"the page is {comparison.ActualWidth}×{comparison.ActualHeight}, the baseline {comparison.Width}×{comparison.Height}; see {actualPath}.";
        throw new AssertionException($"{name}: {what} Taken in {E2ERun.Browser.BrowserType.Name} {E2ERun.Browser.Version} (a browser update " +
                                     $"changes many pictures at once). If the change is meant, run with {UpdateVariable}=1 " +
                                     "(scripts/test.sh --update-screenshots) and commit the new baseline.");
    }

    /// <summary>Whether <paramref name="actual"/> matches <paramref name="expected"/> as a check would pass it; false for a baseline that cannot be read.</summary>
    private static async Task<bool> PassesAsync(byte[] expected, byte[] actual) {
        try {
            var comparison = await CompareAsync(expected, actual);
            return comparison.SameSize && comparison.Share <= MaxShare;
        } catch (PlaywrightException) {
            return false;
        }
    }

    /// <summary>How long apart two screenshots must agree before the page counts as settled, and how many to take at most.</summary>
    private static readonly TimeSpan SettleGap = TimeSpan.FromSeconds(1);
    private const int MostShots = 10;

    /// <summary>A screenshot of the page once it has stopped changing: live data (connections, turnouts, signals) may still
    /// be arriving after the element a check waits for has appeared. Two shots a second apart that agree are steady.</summary>
    private static async Task<byte[]> SteadyAsync(IPage page, string name, PageScreenshotOptions options) {
        var last = await page.ScreenshotAsync(options);
        for (var shot = 1; shot < MostShots; shot++) {
            await Task.Delay(SettleGap);
            var next = await page.ScreenshotAsync(options);
            var comparison = await CompareAsync(last, next);
            if (comparison.SameSize && comparison.Share <= MaxShare) return next;
            last = next;
        }
        throw new AssertionException($"{name}: the page was still changing after {MostShots} screenshots {SettleGap.TotalSeconds:0} s apart.");
    }

    /// <summary>The comparison alone, in a blank browser page. Writes a diff PNG (differing pixels red, the rest faded) to
    /// <paramref name="diffPath"/> when the sizes match and it is given.</summary>
    public static async Task<Comparison> CompareAsync(byte[] expected, byte[] actual, string? diffPath = null) {
        await using var context = await E2ERun.Browser.NewContextAsync();
        var page = await context.NewPageAsync();
        var result = await page.EvaluateAsync<System.Text.Json.JsonElement>("""
            async ([a, b, tolerance, wantDiff]) => {
                const load = async url => { const i = new Image(); i.src = url; await i.decode(); return i; };
                const [x, y] = [await load(a), await load(b)];
                const out = { width: x.width, height: x.height, actualWidth: y.width, actualHeight: y.height, differing: 0, diff: null };
                if (x.width !== y.width || x.height !== y.height) return out;
                const pixels = img => {
                    const c = document.createElement('canvas'); c.width = img.width; c.height = img.height;
                    const g = c.getContext('2d'); g.drawImage(img, 0, 0);
                    return g.getImageData(0, 0, img.width, img.height);
                };
                const [p, q] = [pixels(x), pixels(y)];
                const d = new ImageData(x.width, x.height);
                for (let i = 0; i < p.data.length; i += 4) {
                    const differs = Math.abs(p.data[i] - q.data[i]) > tolerance || Math.abs(p.data[i + 1] - q.data[i + 1]) > tolerance
                        || Math.abs(p.data[i + 2] - q.data[i + 2]) > tolerance;
                    if (differs) { out.differing++; d.data.set([255, 0, 0, 255], i); }
                    else { const v = 255 - (255 - (p.data[i] + p.data[i + 1] + p.data[i + 2]) / 3) / 4; d.data.set([v, v, v, 255], i); }
                }
                if (wantDiff) {
                    const c = document.createElement('canvas'); c.width = x.width; c.height = x.height;
                    c.getContext('2d').putImageData(d, 0, 0);
                    out.diff = c.toDataURL('image/png');
                }
                return out;
            }
            """, new object[] { DataUrl(expected), DataUrl(actual), Tolerance, diffPath is not null });
        if (diffPath is not null && result.GetProperty("diff").GetString() is { } diff) {
            Directory.CreateDirectory(Path.GetDirectoryName(diffPath)!);
            await File.WriteAllBytesAsync(diffPath, Convert.FromBase64String(diff[(diff.IndexOf(',') + 1)..]));
        }
        int Int(string property) => result.GetProperty(property).GetInt32();
        return new Comparison(Int("width"), Int("height"), Int("actualWidth"), Int("actualHeight"), result.GetProperty("differing").GetInt64());
    }

    private static string DataUrl(byte[] png) => "data:image/png;base64," + Convert.ToBase64String(png);
}
