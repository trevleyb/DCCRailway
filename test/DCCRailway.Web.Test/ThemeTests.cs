using System.Text.RegularExpressions;
using Bunit;
using Radzen;

namespace DCCRailway.Web.Test;

[TestFixture]
public class ThemeTests {
    [Test]
    public async Task Status_renders_inside_the_layout() {
        await using var ctx = new BunitContext();
        ctx.Services.AddRadzenComponents();
        await using var control = new Fakes.FakeControl();
        await using var session = await Fakes.Sessions.ReadyAsync(ctx, control);
        var cut = ctx.Render<DCCRailway.Web.Shell.MainLayout>(layout => layout.Add(l => l.Body, page => {
            page.OpenComponent<DCCRailway.Web.Pages.Status>(0);
            page.CloseComponent();
        }));
        Assert.That(cut.Find("main h1").TextContent, Is.EqualTo("Layout status"));
    }

    // Each palette colour, assigned to a custom property; the Radzen variables that matter resolve to it.
    [TestCase("--dcc-ground", "#E3E7DF")]
    [TestCase("--dcc-surface", "#F7F8F4")]
    [TestCase("--dcc-ink", "#17262B")]
    [TestCase("--dcc-thrown-tint", "#D6E6FA")]
    [TestCase("--dcc-thrown-border", "#1B57A0")]
    [TestCase("--dcc-unknown-ink", "#8A4B00")]
    [TestCase("--dcc-unknown-tint", "#FFF4D6")]
    [TestCase("--dcc-stop", "#C2291F")]
    [TestCase("--rz-body-background-color", "#E3E7DF")]
    [TestCase("--rz-base-background-color", "#F7F8F4")]
    [TestCase("--rz-text-color", "#17262B")]
    [TestCase("--rz-primary", "#17262B")]
    [TestCase("--rz-on-primary", "#F7F8F4")]
    [TestCase("--rz-danger", "#C2291F")]
    public void Theme_sets_the_palette(string property, string colour) {
        Assert.That(Resolve(Declarations(), property), Is.EqualTo(colour).IgnoreCase);
    }

    [Test]
    public void Theme_sets_Barlow() {
        var declared = Declarations();
        Assert.That(Resolve(declared, "--rz-text-font-family"), Does.StartWith("\"Barlow\","));
        Assert.That(declared["--dcc-font-condensed"], Does.StartWith("\"Barlow Semi Condensed\","));
    }

    // A Radzen variable that was renamed or never existed would be overridden to no effect: every one we set must be one the
    // pinned Radzen version's Material base theme declares.
    [Test]
    public void Every_Radzen_variable_set_exists_in_the_Material_base_theme() {
        var material = File.ReadAllText(Repo.PackageFile("DCCRailway.Web", "Radzen.Blazor", Path.Combine("staticwebassets", "css", "material-base.css")));
        var known = Regex.Matches(material, @"(--rz-[\w-]+)\s*:").Select(m => m.Groups[1].Value).ToHashSet();
        var ours = Declarations().Keys.Where(k => k.StartsWith("--rz-", StringComparison.Ordinal)).ToList();
        Assert.That(ours, Is.Not.Empty);
        Assert.That(ours.Where(v => !known.Contains(v)), Is.Empty);
    }

    // Every url(...) in the theme points at a file that ships with it; fonts are real woff2.
    [Test]
    public void Every_url_in_the_theme_is_a_file_that_exists() {
        var css = StripComments(File.ReadAllText(Repo.FasciaCss));
        var urls = Regex.Matches(css, @"url\(\s*[""']?([^""')]+)[""']?\s*\)").Select(m => m.Groups[1].Value).ToList();
        Assert.That(urls, Is.Not.Empty);
        foreach (var url in urls) {
            Assert.That(url, Does.Not.Match("^[a-z]+:"), "relative, not another server");
            var file = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Repo.FasciaCss)!, url));
            Assert.That(File.Exists(file), Is.True, url);
            if (file.EndsWith(".woff2", StringComparison.Ordinal))
                Assert.That(File.ReadAllBytes(file).Take(4).ToArray(), Is.EqualTo("wOF2"u8.ToArray()), url);
        }
    }

    // The page asks nothing of any server but the one it came from (the layout room may have no internet).
    [Test]
    public void Index_names_no_other_server() {
        Assert.That(File.ReadAllText(Repo.IndexHtml), Does.Not.Match(@"(?i)(https?:)?//[a-z0-9.-]+\.[a-z]"));
    }

    /// <summary>Every custom property declared in fascia.css, name to value (comments removed).</summary>
    private static Dictionary<string, string> Declarations() =>
        Regex.Matches(StripComments(File.ReadAllText(Repo.FasciaCss)), @"(--[\w-]+)\s*:\s*([^;]+);")
            .ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value.Trim());

    /// <summary>The value of <paramref name="property"/>, following <c>var(--x)</c> through the theme's own declarations.</summary>
    private static string Resolve(Dictionary<string, string> declared, string property) {
        var value = declared[property];
        for (var hops = 0; hops < 10 && Regex.Match(value, @"^var\((--[\w-]+)\)$") is { Success: true } m; hops++) value = declared[m.Groups[1].Value];
        return value;
    }

    private static string StripComments(string css) => Regex.Replace(css, @"/\*.*?\*/", "", RegexOptions.Singleline);
}
