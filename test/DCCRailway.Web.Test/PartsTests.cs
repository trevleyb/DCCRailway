using Bunit;
using DCCRailway.Web.Components.Parts;
using DCCRailway.Web.Shell;

namespace DCCRailway.Web.Test;

/// <summary>The shared parts of the 2026-12-23 refresh: lamps, tiles, toggles, segments, the no-wrap strip, page headers, the logo.</summary>
[TestFixture]
public class PartsTests {
    private const string StripJs = "./_content/DCCRailway.Web/js/strip.js";
    private BunitContext _ctx = null!;

    [SetUp]
    public void SetUp() => _ctx = new BunitContext();

    [TearDown]
    public async Task TearDown() => await _ctx.DisposeAsync();

    [TestCase(LampState.On, "dcc-lampdot--on", "on")]
    [TestCase(LampState.Off, "dcc-lampdot--off", "off")]
    [TestCase(LampState.Unknown, "dcc-lampdot--unknown", "not known")]
    public void A_lamp_shows_its_state(LampState state, string cls, string words) {
        var cut = _ctx.Render<Lamp>(p => p.Add(l => l.State, state).Add(l => l.Text, "Link"));
        Assert.Multiple(() => {
            Assert.That(cut.Find(".dcc-lampdot").ClassList, Does.Contain(cls));
            Assert.That(cut.Find(".dcc-sr").TextContent, Is.EqualTo(words));
            Assert.That(cut.Markup, Does.Contain("Link"));
        });
    }

    [Test]
    public void A_pill_lamp_is_drawn_as_a_pill() =>
        Assert.That(_ctx.Render<Lamp>(p => p.Add(l => l.State, LampState.On).Add(l => l.Text, "Power").Add(l => l.Pill, true))
            .Find(".dcc-lamp .dcc-lampdot--on"), Is.Not.Null);

    [Test]
    public void Segments_pick_one_and_report_it() {
        string? picked = null;
        var cut = _ctx.Render<Segments<string>>(p => p
            .Add(s => s.Options, new List<(string, string)> { ("soft", "Soft band"), ("dark", "Dark line"), ("none", "Not shown") })
            .Add(s => s.Value, "soft")
            .Add(s => s.Label, "A set route")
            .Add(s => s.ValueChanged, v => picked = v));
        var radios = cut.FindAll("input[type=radio]");
        Assert.That(radios, Has.Count.EqualTo(3));
        Assert.That(radios[0].HasAttribute("checked"), Is.True);
        radios[1].Change(true);
        Assert.That(picked, Is.EqualTo("dark"));
        Assert.That(cut.Find(".dcc-seg").GetAttribute("aria-label"), Is.EqualTo("A set route"));
    }

    [Test]
    public void A_toggle_is_a_checkbox_with_its_label() {
        bool? set = null;
        var cut = _ctx.Render<Toggle>(p => p.Add(t => t.Label, "Turnout numbers").Add(t => t.Value, false).Add(t => t.ValueChanged, v => set = v));
        var box = cut.Find("label.dcc-toggle input[type=checkbox]");
        Assert.That(cut.Find("label.dcc-toggle").TextContent, Does.Contain("Turnout numbers"));
        box.Change(true);
        Assert.That(set, Is.True);
    }

    private static List<(string, string)> Panels(int n) => Enumerable.Range(1, n).Select(i => ($"p{i}", $"Panel {i}")).ToList();

    [Test]
    public void A_strip_that_fits_has_no_arrows_or_menu() {
        var module = _ctx.JSInterop.SetupModule(StripJs);
        module.Setup<bool>("fits", _ => true).SetResult(true);
        var cut = _ctx.Render<Strip>(p => p.Add(s => s.Items, Panels(2)).Add(s => s.Current, "p1").Add(s => s.AllLabel, "All"));
        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-strip").ClassList, Does.Contain("dcc-strip--fits")));
        Assert.Multiple(() => {
            Assert.That(cut.FindAll("button[aria-label='Earlier']"), Is.Empty);
            Assert.That(cut.FindAll("button[aria-label='Later']"), Is.Empty);
            Assert.That(cut.Markup, Does.Not.Contain("All 2"));
        });
    }

    [Test]
    public void A_strip_that_overflows_offers_arrows_and_all() {
        var module = _ctx.JSInterop.SetupModule(StripJs);
        module.Setup<bool>("fits", _ => true).SetResult(false);
        module.SetupVoid("scrollBy", _ => true).SetVoidResult();
        string? current = null;
        var cut = _ctx.Render<Strip>(p => p.Add(s => s.Items, Panels(9)).Add(s => s.Current, "p1").Add(s => s.AllLabel, "All")
            .Add(s => s.CurrentChanged, k => current = k));
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("button[aria-label='Later']"), Has.Count.EqualTo(1)));
        Assert.That(cut.FindAll("button[aria-label='Earlier']"), Has.Count.EqualTo(1));
        cut.Find("button[aria-label='Later']").Click();
        Assert.That(module.Invocations.Any(i => i.Identifier == "scrollBy"), Is.True);
        var all = cut.FindAll("button").Single(b => b.TextContent.Contains("All 9"));
        all.Click();
        var menu = cut.FindAll(".dcc-menu button");
        Assert.That(menu, Has.Count.EqualTo(9));
        menu[6].Click();
        Assert.That(current, Is.EqualTo("p7"));
    }

    [Test]
    public void The_current_strip_item_is_marked() {
        _ctx.JSInterop.SetupModule(StripJs).Setup<bool>("fits", _ => true).SetResult(true);
        var cut = _ctx.Render<Strip>(p => p.Add(s => s.Items, Panels(3)).Add(s => s.Current, "p2"));
        Assert.That(cut.FindAll(".dcc-strip-items button[aria-pressed=true]").Select(b => b.TextContent.Trim()), Is.EqualTo(new[] { "Panel 2" }));
    }

    [Test]
    public void A_page_header_shows_tile_title_and_actions() {
        var cut = _ctx.Render<PageHeader>(p => p.Add(h => h.Section, Section.Connections).Add(h => h.Title, "Connections")
            .AddChildContent("<button class=\"dcc-b\">Add a connection</button>"));
        Assert.Multiple(() => {
            Assert.That(cut.Find(".dcc-ptitle .dcc-tile.dcc-tile--connections"), Is.Not.Null);
            Assert.That(cut.Find(".dcc-ptitle h1").TextContent, Is.EqualTo("Connections"));
            Assert.That(cut.Find(".dcc-ptitle button").TextContent, Is.EqualTo("Add a connection"));
        });
    }

    [TestCase(Section.Run, "dcc-tile--run")]
    [TestCase(Section.Layouts, "dcc-tile--layouts")]
    public void A_section_tile_has_its_colour_and_an_icon(Section section, string cls) {
        var cut = _ctx.Render<SectionTile>(p => p.Add(t => t.Section, section));
        Assert.That(cut.Find(".dcc-tile").ClassList, Does.Contain(cls));
        Assert.That(cut.Find(".dcc-tile svg").GetAttribute("aria-hidden"), Is.EqualTo("true"));
    }

    [Test]
    public void The_logo_is_the_turnout_on_green() {
        var cut = _ctx.Render<Logo>(p => p.Add(l => l.Size, 26));
        Assert.Multiple(() => {
            Assert.That(cut.Find("svg").GetAttribute("width"), Is.EqualTo("26"));
            Assert.That(cut.Markup, Does.Contain("#1BB673").And.Contain("#0B7A8A"));
            Assert.That(cut.Find("circle").GetAttribute("fill"), Is.EqualTo("#121A26"));
        });
    }

    [Test]
    public void Two_logos_on_one_page_do_not_share_a_gradient_id() {
        var a = _ctx.Render<Logo>(p => p.Add(l => l.Size, 26)).Find("linearGradient").Id;
        var b = _ctx.Render<Logo>(p => p.Add(l => l.Size, 18)).Find("linearGradient").Id;
        Assert.That(a, Is.Not.EqualTo(b));
    }

    [Test] // final review of R1: text in a flex box is not cut with …, so the lamp's words sit in their own span
    public void A_lamps_words_are_in_their_own_span_to_end_in_an_ellipsis() {
        var cut = _ctx.Render<Lamp>(p => p.Add(x => x.State, LampState.On).Add(x => x.Text, "A very long connection name"));
        Assert.That(cut.Find(".dcc-lamp-text").TextContent, Is.EqualTo("A very long connection name"));
    }

    [Test]
    public void A_strip_menu_closes_on_escape_and_a_click_elsewhere() {
        _ctx.JSInterop.SetupModule(StripJs).Setup<bool>("fits", _ => true).SetResult(false);
        var items = Enumerable.Range(1, 9).Select(i => ($"p{i}", $"Panel {i}")).ToList();
        var cut = _ctx.Render<Strip>(p => p.Add(x => x.Items, items).Add(x => x.Current, "p1").Add(x => x.AllLabel, "All"));
        cut.WaitForAssertion(() => cut.FindAll("button").Single(b => b.TextContent.Contains("All 9")));
        cut.FindAll("button").Single(b => b.TextContent.Contains("All 9")).Click();
        cut.Find(".dcc-menu").KeyDown("Escape");
        Assert.That(cut.FindAll(".dcc-menu"), Is.Empty, "Escape");
        cut.FindAll("button").Single(b => b.TextContent.Contains("All 9")).Click();
        cut.Find(".dcc-backdrop").Click();
        Assert.That(cut.FindAll(".dcc-menu"), Is.Empty, "a click elsewhere");
    }
}
