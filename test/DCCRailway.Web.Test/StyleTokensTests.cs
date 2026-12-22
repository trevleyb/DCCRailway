using DCCRailway.Service.Config;
using DCCRailway.Web.State;

namespace DCCRailway.Web.Test;

/// <summary>A style as CSS custom properties: the values the look design pins.</summary>
[TestFixture]
public class StyleTokensTests {
    private static Dictionary<string, string> Of(string id) => StyleTokens.Of(Styles.Find(null, id)).ToDictionary(kv => kv.Key, kv => kv.Value);

    [Test]
    public void Cobalt_tokens() {
        var t = Of("cobalt");
        Assert.Multiple(() => {
            Assert.That(t["--dcc-accent"], Is.EqualTo("#2952E3"));
            Assert.That(t["--dcc-accent-ink"], Is.EqualTo("#FFFFFF"));
            Assert.That(t["--dcc-accent-text"], Is.EqualTo("#2952E3"));
            Assert.That(t["--dcc-soft"], Is.EqualTo("#E5EAFC"));
            Assert.That(t["--dcc-map-bg"], Is.EqualTo("#FBFCFD"));
            Assert.That(t["--dcc-panel-2"], Is.EqualTo("#F6F8FB"));
            Assert.That(t["--dcc-line"], Is.EqualTo("#D3D8DF"));
            Assert.That(t["--dcc-radius"], Is.EqualTo("12px"));
            Assert.That(t["--dcc-radius-big"], Is.EqualTo("16px"));
            Assert.That(t["--dcc-glow"], Is.EqualTo("drop-shadow(0 0 7px rgba(41, 82, 227, 0.45))"));
            Assert.That(t["--dcc-heading-case"], Is.EqualTo("none"));
        });
    }

    [Test]
    public void Orange_ink_is_slate() => Assert.That(Of("orange")["--dcc-accent-ink"], Is.EqualTo("#15202E"));

    [Test]
    public void Transit_is_flat_and_metro() {
        var t = Of("transit");
        Assert.Multiple(() => {
            Assert.That(t["--dcc-shadow"], Is.EqualTo("none"));
            Assert.That(t["--dcc-glow"], Is.EqualTo("none"));
            Assert.That(t["--dcc-track-west"], Is.EqualTo("#C2255C"));
            Assert.That(t["--dcc-track-east"], Is.EqualTo("#0B7480"));
            Assert.That(t["--dcc-radius"], Is.EqualTo("6px"));
        });
    }

    [Test]
    public void Lines_tracks_are_slate_grey() {
        var t = Of("cobalt");
        Assert.That((t["--dcc-track-west"], t["--dcc-track-east"]), Is.EqualTo(("#3F4E63", "#3F4E63")));
    }

    [Test]
    public void Heritage_has_capital_headings() {
        var t = Of("heritage");
        Assert.That((t["--dcc-heading-case"], t["--dcc-heading-spacing"]), Is.EqualTo(("uppercase", "1px")));
    }

    [Test]
    public void Css_lists_every_token_once() {
        var css = StyleTokens.Css(Styles.Default with { Mode = null });
        Assert.Multiple(() => {
            Assert.That(css, Does.StartWith(":root{--dcc-accent:#2952E3;"));
            Assert.That(css.Split(';', StringSplitOptions.RemoveEmptyEntries).Count(d => d.Contains(':')), Is.EqualTo(27));
            Assert.That(StyleTokens.Inline(Styles.Default), Does.StartWith("--dcc-accent:#2952E3;"));
        });
    }

    // ---- the metro map

    private static Dictionary<string, string> Of(StyleConfig style, bool dark) => StyleTokens.Of(style, dark).ToDictionary(kv => kv.Key, kv => kv.Value);

    [Test] // RF3, RF4
    public void Transit_draws_its_mains_in_its_metro_colours() {
        var transit = Styles.Find(null, "transit");
        var light = Of(transit, false);
        var dark = Of(transit, true);
        var own = Of(new StyleConfig("club", "Club", "#7A3EC8", "#F4F1FA") { Map = Styles.Metro }, false);
        Assert.Multiple(() => {
            Assert.That((light["--dcc-plan-main-1"], light["--dcc-plan-main-2"], light["--dcc-plan-other"]), Is.EqualTo(("#C2255C", "#0B7480", "#A9B4C4")));
            Assert.That((dark["--dcc-plan-main-1"], dark["--dcc-plan-main-2"], dark["--dcc-plan-other"]), Is.EqualTo(("#C2255C", "#0B7480", "#6B7A8C"))); // other: 3.4 to 1 on the dark map (the soft track was 2.1)
            Assert.That((own["--dcc-plan-main-1"], own["--dcc-plan-main-2"]), Is.EqualTo(("#C2255C", "#7A3EC8")));
            foreach (var dark2 in new[] { false, true })
                Assert.That(Of(Styles.Default, dark2).Keys, Has.None.StartsWith("--dcc-plan-"), "a lines style keeps the layout's colours");
        });
    }

    // ---- dark

    private static readonly StyleConfig Plain = new("plain", "Plain", "#2952E3", "#EDF1F7");

    private static IEnumerable<TestCaseData> AllStylesAndAccents() {
        foreach (var s in Styles.BuiltIn) yield return new TestCaseData(s).SetArgDisplayNames(s.Id);
        // RF1: the darkest and the palest accents someone might pick
        yield return new TestCaseData(Plain with { Accent = "#101820" }).SetArgDisplayNames("very dark accent");
        yield return new TestCaseData(Plain with { Accent = "#F5F0C8" }).SetArgDisplayNames("very pale accent");
    }

    [TestCaseSource(nameof(AllStylesAndAccents))]
    public void Dark_text_reads_on_every_dark_surface(StyleConfig style) {
        var t = StyleTokens.Of(style, dark: true).ToDictionary(kv => kv.Key, kv => kv.Value);
        Assert.Multiple(() => {
            foreach (var surface in new[] { "--dcc-bg", "--dcc-panel", "--dcc-panel-2" }) {
                Assert.That(StyleColours.Contrast(t["--dcc-text"], t[surface]), Is.GreaterThanOrEqualTo(4.5), $"text on {surface}");
                Assert.That(StyleColours.Contrast(t["--dcc-muted"], t[surface]), Is.GreaterThanOrEqualTo(4.5), $"muted on {surface}");
                Assert.That(StyleColours.Contrast(t["--dcc-error"], t[surface]), Is.GreaterThanOrEqualTo(4.5), $"error on {surface}");
            }
            Assert.That(StyleColours.Contrast(t["--dcc-accent-text"], t["--dcc-panel"]), Is.GreaterThanOrEqualTo(4.5), "accent text");
            // the soft fill is lighter than the panel in dark: the direction chip, a dropdown's selected item
            Assert.That(StyleColours.Contrast(t["--dcc-accent-text"], t["--dcc-soft"]), Is.GreaterThanOrEqualTo(4.5), "accent text on the soft fill");
            // ink on the accent is chosen as in light: a pale accent whose best ink is under 4.5 is warned about on the style page
            Assert.That(t["--dcc-accent-ink"], Is.EqualTo(StyleColours.InkOn(style.Accent)), "ink on the accent");
            Assert.That(t["--dcc-stop"], Is.EqualTo("#D42F1E"));
            Assert.That(t["--dcc-occupied-border"], Is.EqualTo("#F2B230"));
            Assert.That(t["color-scheme"], Is.EqualTo("dark"));
            Assert.That(StyleColours.Contrast(t["--dcc-bg"], "#000000"), Is.GreaterThan(1.1), "no black");
        });
    }

    [Test] // the light reference images depend on these
    public void The_light_tokens_are_unchanged() {
        var t = Of("cobalt");
        var before = new Dictionary<string, string> {
            ["--dcc-accent"] = "#2952E3", ["--dcc-accent-ink"] = "#FFFFFF", ["--dcc-accent-text"] = "#2952E3", ["--dcc-soft"] = "#E5EAFC",
            ["--dcc-bg"] = "#EDF1F7", ["--dcc-map-bg"] = "#FBFCFD", ["--dcc-panel"] = "#FFFFFF", ["--dcc-panel-2"] = "#F6F8FB",
            ["--dcc-line"] = "#D3D8DF", ["--dcc-text"] = "#15202E", ["--dcc-muted"] = "#526072", ["--dcc-track-west"] = "#3F4E63",
            ["--dcc-track-east"] = "#3F4E63", ["--dcc-track-soft"] = "#A9B4C4",
            ["--dcc-shadow"] = "0 1px 2px rgba(21, 32, 46, 0.06), 0 8px 24px rgba(21, 32, 46, 0.06)",
            ["--dcc-occupied-tint"] = "#FCF0D6", ["--dcc-occupied-border"] = "#F2B230", ["--dcc-stop"] = "#D42F1E",
            ["--dcc-error"] = "#C2291F", ["--dcc-stop-tint"] = "#FBE3E1", ["color-scheme"] = "light",
        };
        Assert.Multiple(() => {
            foreach (var (key, value) in before) Assert.That(t[key], Is.EqualTo(value), key);
        });
    }

    [Test]
    public void Css_follows_the_mode() {
        var darkBg = StyleTokens.Of(Plain, dark: true).Single(kv => kv.Key == "--dcc-bg").Value;
        var light = StyleTokens.Css(Plain);
        var dark = StyleTokens.Css(Plain with { Mode = Styles.Dark });
        var device = StyleTokens.Css(Plain with { Mode = Styles.Device });
        Assert.Multiple(() => {
            Assert.That(light, Does.Not.Contain("@media"));
            Assert.That(light, Does.Contain("color-scheme:light;"));
            Assert.That(dark, Does.Contain($"--dcc-bg:{darkBg};").And.Contain("color-scheme:dark;").And.Not.Contain("@media"));
            Assert.That(device, Does.StartWith(":root{").And.Contain("--dcc-bg:#EDF1F7;"));
            Assert.That(device.IndexOf("@media (prefers-color-scheme: dark){:root{", StringComparison.Ordinal),
                Is.GreaterThan(device.IndexOf("--dcc-bg:#EDF1F7;", StringComparison.Ordinal)));
            Assert.That(device, Does.Contain($"--dcc-bg:{darkBg};"));
        });
    }
}
