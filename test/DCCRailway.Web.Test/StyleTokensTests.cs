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
            Assert.That(t["--dcc-soft"], Is.EqualTo("#EAF0FF"), "the prototype's");
            Assert.That(t["--dcc-map-bg"], Is.EqualTo("#FCFCFD"));
            Assert.That(t["--dcc-panel-2"], Is.EqualTo("#F9FAFC"));
            Assert.That(t["--dcc-line"], Is.EqualTo("#D7DBE0"));
            Assert.That(t["--dcc-radius"], Is.EqualTo("8px"));
            Assert.That(t["--dcc-radius-big"], Is.EqualTo("12px"));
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
        Assert.That((t["--dcc-heading-case"], t["--dcc-heading-spacing"]), Is.EqualTo(("uppercase", "0.04em")), "the prototype's letter-spacing");
    }

    [Test]
    public void Css_lists_every_token_once() {
        var css = StyleTokens.Css(Styles.Default with { Mode = null });
        Assert.Multiple(() => {
            Assert.That(css, Does.StartWith(":root{--dcc-accent:#2952E3;"));
            Assert.That(css.Split(';', StringSplitOptions.RemoveEmptyEntries).Count(d => d.Contains(':')), Is.EqualTo(47));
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
            Assert.That((light["--dcc-plan-main-1"], light["--dcc-plan-main-2"], light["--dcc-plan-other"]), Is.EqualTo(("#C2255C", "#0B7480", "#E39AB4")));
            Assert.That((dark["--dcc-plan-main-1"], dark["--dcc-plan-main-2"], dark["--dcc-plan-other"]), Is.EqualTo(("#C2255C", "#0B7480", "#6B7A8C"))); // other: 3.4 to 1 on the dark map (the soft track was 2.1)
            Assert.That((own["--dcc-plan-main-1"], own["--dcc-plan-main-2"]), Is.EqualTo(("#C2255C", "#7A3EC8")));
            Assert.That((light["--dcc-plan-accent"], dark["--dcc-plan-accent"]), Is.EqualTo(("transparent", "transparent")),
                "R11: a metro map's line is its colour already, so no stripe on it");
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
    public void The_light_tokens_keep_their_values() { // the backgrounds moved to the 2026-12-23 prototype's
        var t = Of("cobalt");
        var before = new Dictionary<string, string> {
            ["--dcc-accent"] = "#2952E3", ["--dcc-accent-ink"] = "#FFFFFF", ["--dcc-accent-text"] = "#2952E3", ["--dcc-soft"] = "#EAF0FF",
            ["--dcc-bg"] = "#F2F4F8", ["--dcc-map-bg"] = "#FCFCFD", ["--dcc-panel"] = "#FFFFFF", ["--dcc-panel-2"] = "#F9FAFC",
            ["--dcc-line"] = "#D7DBE0", ["--dcc-text"] = "#15202E", ["--dcc-muted"] = "#526072", ["--dcc-track-west"] = "#3F4E63",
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

    // ---- the 2026-12-23 prototype's values (docs/superpowers/mockups/2026-12-23-refresh/prototype.html, const PG)

    private static string Token(StyleConfig style, string name, bool dark = false) =>
        StyleTokens.Of(style, dark).First(kv => kv.Key == name).Value;

    /// <summary>The largest of the three channel differences between two hex colours.</summary>
    private static int ChannelDistance(string a, string b) {
        var (ar, ag, ab) = StyleColours.Rgb(a);
        var (br, bg, bb) = StyleColours.Rgb(b);
        return new[] { Math.Abs(ar - br), Math.Abs(ag - bg), Math.Abs(ab - bb) }.Max();
    }

    [TestCase("cobalt", "#17202B", "#1B3BB0", "#EAF0FF", "#DCE6FF", "#142C85", "#B7C6F5", "#FFFFFF", "#3F4E63", "#A9B4C4")]
    [TestCase("orange", "#2A2420", "#B4460A", "#FFF0E6", "#FFE1CC", "#8A3406", "#F7C29F", "#FFFFFF", "#4A4440", "#BDB4AD")]
    [TestCase("heritage", "#16352A", "#134A33", "#E7F1EB", "#D3E7DB", "#0F3D2A", "#A8CBB7", "#FFFDF8", "#3B4A3F", "#B5B9A8")]
    [TestCase("transit", "#0E2A33", "#075159", "#E3F3F4", "#CBE9EB", "#06454C", "#9FD1D5", "#FFFFFF", "#0B7480", "#E39AB4")]
    public void The_built_ins_light_tokens_are_the_prototypes(string id, string topbar, string edge, string soft, string onBg, string onInk,
                                                               string softEdge, string card, string track, string trackSoft) {
        var t = Of(id);
        var metro = id == "transit";
        Assert.Multiple(() => {
            Assert.That(t["--dcc-topbar"], Is.EqualTo(topbar));
            Assert.That(t["--dcc-accent-edge"], Is.EqualTo(edge));
            Assert.That(t["--dcc-soft"], Is.EqualTo(soft));
            Assert.That(t["--dcc-on-bg"], Is.EqualTo(onBg));
            Assert.That(t["--dcc-on-ink"], Is.EqualTo(onInk));
            Assert.That(t["--dcc-soft-edge"], Is.EqualTo(softEdge));
            Assert.That(t["--dcc-card"], Is.EqualTo(card));
            Assert.That(t["--dcc-track"], Is.EqualTo(track));
            Assert.That(t["--dcc-track-soft"], Is.EqualTo(trackSoft));
            if (metro) Assert.That((t["--dcc-track-west"], t["--dcc-track-east"]), Is.EqualTo(("#C2255C", "#0B7480")), "the metro map keeps its mains");
            else Assert.That((t["--dcc-track-west"], t["--dcc-track-east"]), Is.EqualTo((track, track)), "lines: both mains the track colour");
        });
    }

    [Test]
    public void A_style_with_no_shades_works_its_colours_out_as_before() {
        var mine = Styles.Default with { Id = "mine", Shades = null };
        var t = StyleTokens.Of(mine).ToDictionary(kv => kv.Key, kv => kv.Value);
        Assert.Multiple(() => {
            Assert.That(t["--dcc-topbar"], Is.EqualTo(StyleColours.Mix("#1C201C", "#2952E3", 0.12)));
            Assert.That(t["--dcc-soft"], Is.EqualTo(StyleColours.Mix("#2952E3", StyleColours.White, 0.88)));
            Assert.That(t["--dcc-track"], Is.EqualTo("#3F4E63"));
        });
    }

    [Test]
    public void The_dark_set_ignores_the_shades() {
        var withShades = StyleTokens.Of(Styles.Default, dark: true);
        var without = StyleTokens.Of(Styles.Default with { Shades = null }, dark: true);
        Assert.That(withShades, Is.EqualTo(without));
    }

    [Test]
    public void Lamps_and_amber_are_fixed_whatever_the_style() {
        foreach (var style in Styles.BuiltIn)
        foreach (var dark in new[] { false, true })
            Assert.Multiple(() => {
                Assert.That(Token(style, "--dcc-lamp-on", dark), Is.EqualTo("#1F9D55"));
                Assert.That(Token(style, "--dcc-lamp-off", dark), Is.EqualTo("#D42F1E"));
                Assert.That(Token(style, "--dcc-lamp-unknown", dark), Is.EqualTo("#A3ADBB"));
                Assert.That(Token(style, "--dcc-amber", dark), Is.EqualTo("#F2B230"));
                Assert.That(Token(style, "--dcc-amber-tint", dark), Is.EqualTo(dark ? "#3B2F12" : "#FDF3DC"));
            });
    }

    [Test]
    public void Text_on_the_new_fills_stays_readable_light_and_dark() {
        foreach (var style in Styles.BuiltIn)
        foreach (var dark in new[] { false, true })
            Assert.Multiple(() => {
                Assert.That(StyleColours.Contrast(Token(style, "--dcc-on-ink", dark), Token(style, "--dcc-on-bg", dark)),
                    Is.GreaterThanOrEqualTo(4.5), $"{style.Id} dark={dark}: on-ink on on-bg");
                Assert.That(StyleColours.Contrast(Token(style, "--dcc-accent-edge", dark), Token(style, "--dcc-soft", dark)),
                    Is.GreaterThanOrEqualTo(4.5), $"{style.Id} dark={dark}: accent-edge on soft");
            });
    }

    [Test] // final review of R1: buttons, segments, fields, pills and lamps kept light colours in dark mode
    public void The_shared_parts_have_readable_colours_light_and_dark() {
        foreach (var style in Styles.BuiltIn)
        foreach (var dark in new[] { false, true })
            Assert.Multiple(() => {
                foreach (var (ink, fill) in new[] {
                    ("--dcc-btn-ink", "--dcc-btn"), ("--dcc-text", "--dcc-input-bg"), ("--dcc-good-ink", "--dcc-good-tint"),
                    ("--dcc-bad-ink", "--dcc-bad-tint"), ("--dcc-text", "--dcc-btn"), ("--dcc-muted", "--dcc-btn") })
                    Assert.That(StyleColours.Contrast(Token(style, ink, dark), Token(style, fill, dark)), Is.GreaterThanOrEqualTo(4.5),
                        $"{style.Id} dark={dark}: {ink} on {fill}");
            });
    }

    [TestCase("cobalt", "#F2F4F8")]
    [TestCase("orange", "#F5F3F1")]
    [TestCase("heritage", "#F4EFE4")]
    [TestCase("transit", "#F1F5F6")]
    public void Built_in_backgrounds_are_the_prototypes(string id, string bg) =>
        Assert.That(Styles.Find(null, id).Background, Is.EqualTo(bg));
}
