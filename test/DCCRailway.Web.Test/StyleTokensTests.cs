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
        var css = StyleTokens.Css(Styles.Default);
        Assert.Multiple(() => {
            Assert.That(css, Does.StartWith(":root{--dcc-accent:#2952E3;"));
            Assert.That(css.Split(';', StringSplitOptions.RemoveEmptyEntries).Count(d => d.Contains(':')), Is.EqualTo(20));
            Assert.That(StyleTokens.Inline(Styles.Default), Does.StartWith("--dcc-accent:#2952E3;"));
        });
    }
}
