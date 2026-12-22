using Microsoft.Playwright;

namespace DCCRailway.Web.E2E;

/// <summary>The screenshot check on fixed content (no server): it matches itself, catches a small change and marks it, fails
/// on a size change or a missing baseline with words that say what to do, and skips on a system with no baselines.</summary>
[TestFixture, Category("E2E"), NonParallelizable]
public sealed class ScreenshotCheckTests {
    private const string Blue = "#2952E3";
    private const string Orange = "#F26B1D";
    private IBrowserContext _context = null!;
    private IPage _page = null!;
    private string _baselines = null!;
    private string _shots = null!;
    private string? _update; // the variable as the run had it, put back after each test

    [SetUp]
    public async Task SetUpAsync() {
        _context = await E2ERun.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 400, Height = 100 } });
        _page = await _context.NewPageAsync();
        _baselines = Path.Combine(Path.GetTempPath(), "dcc-baselines-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_baselines);
        _shots = Path.Combine(_baselines, "shots"); // never the real screenshots folder
        _update = Environment.GetEnvironmentVariable(ScreenshotCheck.UpdateVariable);
        Environment.SetEnvironmentVariable(ScreenshotCheck.UpdateVariable, null);
    }

    [TearDown]
    public async Task TearDownAsync() {
        Environment.SetEnvironmentVariable(ScreenshotCheck.UpdateVariable, _update);
        await _context.DisposeAsync();
        if (Directory.Exists(_baselines)) Directory.Delete(_baselines, true);
    }

    private Task ShowAsync(int height, string? square = null) => _page.SetContentAsync(
        $"<body style='margin:0'><div style='position:relative;width:200px;height:{height}px;background:{Blue}'>" +
        (square is null ? "" : $"<div style='position:absolute;left:50px;top:40px;width:20px;height:20px;background:{square}'></div>") +
        "</div></body>");

    private async Task MakeBaselineAsync(string name) {
        Environment.SetEnvironmentVariable(ScreenshotCheck.UpdateVariable, "1");
        try { await MatchAsync(name); }
        finally { Environment.SetEnvironmentVariable(ScreenshotCheck.UpdateVariable, null); }
    }

    [Test]
    public async Task The_same_page_matches_itself() {
        await ShowAsync(100);
        await MakeBaselineAsync("same");
        Assert.That(File.Exists(Path.Combine(_baselines, "same.png")), Is.True, "the update writes the baseline");

        await MatchAsync("same");
    }

    [Test] // RF2
    public async Task A_small_colour_change_is_caught() {
        await _page.SetViewportSizeAsync(400, 300);
        await ShowAsync(300, Blue);
        var before = await _page.ScreenshotAsync();
        await ShowAsync(300, Orange);
        var after = await _page.ScreenshotAsync();
        var diff = Path.Combine(_baselines, "diff.png");

        var comparison = await ScreenshotCheck.CompareAsync(before, after, diff);

        Assert.Multiple(() => {
            Assert.That(comparison.SameSize, Is.True);
            Assert.That(comparison.Differing, Is.EqualTo(400).Within(40));
            Assert.That(comparison.Share, Is.GreaterThan(ScreenshotCheck.MaxShare));
        });
        Assert.That(await PixelAsync(diff, 60, 50), Is.EqualTo("255,0,0"), "the diff marks the square in red");
    }

    [Test] // the final review: a page still filling in (live data arriving) is not compared until it settles
    public async Task A_page_still_changing_is_compared_once_it_settles() {
        await ShowAsync(100, Orange);
        await MakeBaselineAsync("settles");
        await ShowAsync(100);
        await _page.EvaluateAsync("""
            () => setTimeout(() => {
                const s = document.createElement('div');
                s.style.cssText = 'position:absolute;left:50px;top:40px;width:20px;height:20px;background:#F26B1D';
                document.querySelector('div').appendChild(s);
            }, 600)
            """);

        await MatchAsync("settles");
    }

    [Test] // RF3
    public async Task A_different_size_fails_with_both_sizes() {
        await ShowAsync(100);
        await MakeBaselineAsync("size");
        await ShowAsync(150);

        var failure = Assert.ThrowsAsync<AssertionException>(() => MatchAsync("size"));
        Assert.That(failure!.Message, Does.Contain("400×100").And.Contain("400×150"));
        TestContext.Out.WriteLine(failure.Message);
    }

    [Test] // RF4
    public async Task A_missing_baseline_fails_and_says_how_to_make_it() {
        await ShowAsync(100);

        var failure = Assert.ThrowsAsync<AssertionException>(() => MatchAsync("missing"));
        Assert.That(failure!.Message, Does.Contain(ScreenshotCheck.UpdateVariable + "=1"));
        Assert.That(File.Exists(Path.Combine(_shots, "missing-actual.png")), Is.True);
    }

    [Test]
    public async Task No_folder_for_this_system_skips() {
        await ShowAsync(100);
        Assert.ThrowsAsync<IgnoreException>(() => ScreenshotCheck.MatchAsync(_page, "none", baselines: Path.Combine(_baselines, "absent")));
    }

    private Task MatchAsync(string name) => ScreenshotCheck.MatchAsync(_page, name, baselines: _baselines, screenshots: _shots);

    // ---- deferred minors of the styling step 5 review

    [Test]
    public async Task A_same_size_difference_fails_and_writes_the_actual_and_the_diff() {
        await ShowAsync(100, Blue);
        await MakeBaselineAsync("changed");
        await ShowAsync(100, Orange);

        var failure = Assert.ThrowsAsync<AssertionException>(() => MatchAsync("changed"));

        Assert.Multiple(() => {
            Assert.That(failure!.Message, Does.Contain("of pixels differ"));
            Assert.That(failure.Message, Does.Contain(E2ERun.Browser.Version), "a browser update changes many pictures at once: say which");
            Assert.That(File.Exists(Path.Combine(_shots, "changed-actual.png")), Is.True);
            Assert.That(File.Exists(Path.Combine(_shots, "changed-diff.png")), Is.True);
        });
    }

    [Test]
    public async Task A_size_change_leaves_no_older_diff_beside_its_actual() {
        await ShowAsync(100, Blue);
        await MakeBaselineAsync("grown");
        await ShowAsync(100, Orange);
        Assert.ThrowsAsync<AssertionException>(() => MatchAsync("grown")); // a diff written
        await ShowAsync(150);

        Assert.ThrowsAsync<AssertionException>(() => MatchAsync("grown"));

        Assert.That(File.Exists(Path.Combine(_shots, "grown-diff.png")), Is.False);
    }

    [Test]
    public async Task A_corrupt_baseline_says_which_file() {
        await ShowAsync(100);
        var baseline = Path.Combine(_baselines, "lfs.png");
        await File.WriteAllTextAsync(baseline, "version https://git-lfs.github.com/spec/v1\noid sha256:0\nsize 1\n");

        var failure = Assert.ThrowsAsync<AssertionException>(() => MatchAsync("lfs"));

        Assert.That(failure!.Message, Does.Contain(baseline).And.Contain("cannot be read as a picture"));
    }

    [Test]
    public async Task Updating_rewrites_only_the_baselines_that_would_fail() {
        await ShowAsync(100);
        await MakeBaselineAsync("kept");
        var baseline = Path.Combine(_baselines, "kept.png");
        var old = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(baseline, old);

        await MakeBaselineAsync("kept");
        Assert.That(File.GetLastWriteTimeUtc(baseline), Is.EqualTo(old), "an unchanged page leaves its baseline alone");

        await ShowAsync(100, Orange);
        await MakeBaselineAsync("kept");
        Assert.That(File.GetLastWriteTimeUtc(baseline), Is.Not.EqualTo(old), "a changed one is rewritten");
    }

    [Test]
    public void An_empty_picture_has_no_share_differing() => Assert.That(new Comparison(0, 0, 0, 0, 0).Share, Is.EqualTo(0));

    /// <summary>One pixel of a PNG, read back in the browser: "r,g,b".</summary>
    private async Task<string> PixelAsync(string png, int x, int y) {
        var page = await _context.NewPageAsync();
        var url = "data:image/png;base64," + Convert.ToBase64String(await File.ReadAllBytesAsync(png));
        return await page.EvaluateAsync<string>("""
            async ([url, x, y]) => {
                const img = new Image(); img.src = url; await img.decode();
                const c = document.createElement('canvas'); c.width = img.width; c.height = img.height;
                const g = c.getContext('2d'); g.drawImage(img, 0, 0);
                const d = g.getImageData(x, y, 1, 1).data; return `${d[0]},${d[1]},${d[2]}`;
            }
            """, new object[] { url, x, y });
    }
}
